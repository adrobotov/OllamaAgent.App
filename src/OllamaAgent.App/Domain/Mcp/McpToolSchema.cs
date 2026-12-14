using System.Text.Json;

namespace OllamaAgent.App;

/// <summary>
/// Converts an MCP <c>inputSchema</c> into the <see cref="ToolParameters"/> shape Ollama accepts.
/// </summary>
/// <remarks>
/// The conversion is lossy in exactly one place: a <c>type</c> written as an array (a union) is reduced to its
/// first non-null member, because <see cref="ToolProperty.Type"/> is a string. Everything else — <c>enum</c>,
/// <c>items</c>, <c>oneOf</c>, <c>additionalProperties</c>, <c>$defs</c> — is carried through
/// <see cref="ToolParameters.Extra"/> and <see cref="ToolProperty.Extra"/> unchanged, so the model still sees
/// the constraints the server declared.
/// </remarks>
public static class McpToolSchema
{
    private static readonly string[] Reserved = ["type", "description", "properties", "required"];

    public static ToolParameters ToToolParameters(JsonElement inputSchema)
    {
        if (inputSchema.ValueKind != JsonValueKind.Object)
            return new ToolParameters("object", new Dictionary<string, ToolProperty>(), []);

        var properties = new Dictionary<string, ToolProperty>(StringComparer.Ordinal);
        if (inputSchema.TryGetProperty("properties", out var declared) && declared.ValueKind == JsonValueKind.Object)
            foreach (var property in declared.EnumerateObject())
                properties[property.Name] = ToToolProperty(property.Value);

        var required = new List<string>();
        if (inputSchema.TryGetProperty("required", out var requiredElement) && requiredElement.ValueKind == JsonValueKind.Array)
            foreach (var item in requiredElement.EnumerateArray())
                if (item.ValueKind == JsonValueKind.String && item.GetString() is { Length: > 0 } name)
                    required.Add(name);

        return new ToolParameters(ReadType(inputSchema), properties, required)
        {
            Extra = ReadExtra(inputSchema)
        };
    }

    private static ToolProperty ToToolProperty(JsonElement property)
    {
        if (property.ValueKind != JsonValueKind.Object)
            return new ToolProperty("string", "");

        var description = property.TryGetProperty("description", out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? ""
            : "";
        return new ToolProperty(ReadType(property), description) { Extra = ReadExtra(property) };
    }

    /// <summary>Copies every keyword the typed record does not model, so the schema keeps its constraints.</summary>
    private static Dictionary<string, JsonElement> ReadExtra(JsonElement schema)
    {
        var extra = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var property in schema.EnumerateObject())
            if (!Reserved.Contains(property.Name, StringComparer.Ordinal))
                extra[property.Name] = property.Value.Clone();
        return extra;
    }

    private static string ReadType(JsonElement schema)
    {
        if (!schema.TryGetProperty("type", out var type)) return "object";
        return type.ValueKind switch
        {
            JsonValueKind.String => type.GetString() is { Length: > 0 } single ? single : "object",
            JsonValueKind.Array => type.EnumerateArray()
                .Where(item => item.ValueKind == JsonValueKind.String)
                .Select(item => item.GetString())
                .FirstOrDefault(value => value is not null && value != "null") ?? "object",
            _ => "object"
        };
    }
}
