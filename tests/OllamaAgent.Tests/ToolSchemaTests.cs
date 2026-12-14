using System.Text.Json;
using OllamaAgent.App;

namespace OllamaAgent.Tests;

/// <summary>
/// The tool schema types must carry the flat shape the built-in tools use and, unchanged, the arbitrary
/// keywords an MCP <c>inputSchema</c> contains (nested objects, arrays, enums).
/// </summary>
public sealed class ToolSchemaTests
{
    [Fact]
    public void ToolParameters_WritesNestedSchemaKeywordsVerbatim()
    {
        using var itemSchema = JsonDocument.Parse("""{"type":"string"}""");
        using var nestedProperties = JsonDocument.Parse("""{"city":{"type":"string"}}""");
        using var enumSchema = JsonDocument.Parse("""["asc","desc"]""");
        using var closedObject = JsonDocument.Parse("false");

        var parameters = new ToolParameters(
            "object",
            new Dictionary<string, ToolProperty>
            {
                ["where"] = new ToolProperty("object", "Location")
                {
                    Extra =
                    {
                        ["properties"] = nestedProperties.RootElement.Clone(),
                        ["additionalProperties"] = closedObject.RootElement.Clone()
                    }
                },
                ["tags"] = new ToolProperty("array", "Tags")
                {
                    Extra = { ["items"] = itemSchema.RootElement.Clone() }
                },
                ["order"] = new ToolProperty("string", "Sort order")
                {
                    Extra = { ["enum"] = enumSchema.RootElement.Clone() }
                }
            },
            ["where"]);

        var json = JsonSerializer.Serialize(parameters);
        using var written = JsonDocument.Parse(json);
        var properties = written.RootElement.GetProperty("properties");

        Assert.Equal("object", properties.GetProperty("where").GetProperty("type").GetString());
        Assert.Equal("string", properties.GetProperty("where").GetProperty("properties").GetProperty("city").GetProperty("type").GetString());
        Assert.False(properties.GetProperty("where").GetProperty("additionalProperties").GetBoolean());
        Assert.Equal("string", properties.GetProperty("tags").GetProperty("items").GetProperty("type").GetString());
        Assert.Equal("asc", properties.GetProperty("order").GetProperty("enum")[0].GetString());
        Assert.Equal("where", written.RootElement.GetProperty("required")[0].GetString());
    }

    [Fact]
    public void ToolParameters_ReadsUnmodelledKeywordsIntoExtra()
    {
        const string json = """
            {"type":"object","properties":{"q":{"type":"string","description":"Query"}},"required":["q"],"additionalProperties":false}
            """;

        var parameters = JsonSerializer.Deserialize<ToolParameters>(json);

        Assert.NotNull(parameters);
        Assert.False(parameters!.Extra["additionalProperties"].GetBoolean());
        Assert.Equal("Query", parameters.Properties["q"].Description);
        Assert.Equal(["q"], parameters.Required);
    }

    [Fact]
    public void BuiltInSchemas_SerializeOnlyTheirTypedKeywords()
    {
        var tools = new AgentTools();

        var definition = Assert.Single(tools.GetDefinitions(["file_read"]));

        using var written = JsonDocument.Parse(JsonSerializer.Serialize(definition));
        var parameters = written.RootElement.GetProperty("function").GetProperty("parameters");
        Assert.Equal(["path"], parameters.GetProperty("properties").EnumerateObject().Select(property => property.Name));
        Assert.Equal(["path"], parameters.GetProperty("required").EnumerateArray().Select(item => item.GetString()));
    }
}
