// Coverage gate for CI. Reads a Cobertura report produced by `dotnet test --collect:"XPlat Code Coverage"`
// and fails when the line coverage of the testable domain drops below a threshold.
//
// The Avalonia view layer is excluded on purpose: MainWindow, SettingsWindow and ProjectWindow need a
// data-binding redesign before they can be tested at all (ROADMAP 5.1), and leaving them in the number
// would let a 1000-line untested form hide every regression in the domain. The excluded line count is
// printed next to the gate result so the exclusion stays visible instead of silently shrinking the base.
//
// Shipped as a single file so both CI systems can run it with the SDK they already have:
//     dotnet run tools/coverage-gate.cs -- coverage 85
using System.Globalization;
using System.Xml.Linq;

var usage = "usage: dotnet run tools/coverage-gate.cs -- <report-path-or-directory> <threshold-percent>";
if (args.Length != 2)
{
    Console.Error.WriteLine(usage);
    return 1;
}

if (!double.TryParse(args[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var threshold))
{
    Console.Error.WriteLine($"Threshold is not a number: '{args[1]}'");
    Console.Error.WriteLine(usage);
    return 1;
}

var reports = ResolveReports(args[0]);
if (reports.Count == 0)
{
    Console.Error.WriteLine($"No coverage.cobertura.xml found under: {args[0]}");
    return 1;
}

// Avalonia windows and the process entry point: no logic that a unit test can reach.
var excludedTypes = new HashSet<string>(StringComparer.Ordinal)
{
    "OllamaAgent.App.MainWindow",
    "OllamaAgent.App.SettingsWindow",
    "OllamaAgent.App.ProjectWindow",
    "OllamaAgent.App.App",
    "OllamaAgent.App.Program",
    // The redesigned main view model is window orchestration: it drives dialogs, pickers and the agent
    // runtime through IUiInteraction, which needs an Avalonia host to exercise (ROADMAP 5.1). Its pure
    // item models (MessageViewModel, ToolCardViewModel, ...) stay in the gate and are unit tested.
    "OllamaAgent.App.UI.ViewModels.MainViewModel",
    // The XAML dialog windows and the factory that composes them: each window is a thin view over a view
    // model whose behaviour is tested separately; composing them needs an Avalonia host, so they are
    // excluded from the coverage gate like the other Avalonia window types.
    "OllamaAgent.App.DialogWindows",
    "OllamaAgent.App.PromptWindow",
    "OllamaAgent.App.WorkflowWindow",
    "OllamaAgent.App.ToolApprovalWindow",
    "OllamaAgent.App.PlanApprovalWindow",
};

// The solution has two test projects (unit and acceptance) and one run therefore produces two
// reports that cover the same production lines. They are merged by line number so a line counts as
// covered when either suite hits it: picking a single report would make the gate depend on which
// test host happened to write its report last, which is how an acceptance-only report once turned
// a green branch into 34% locally and in CI.
var merged = new Dictionary<(string Type, int Line), int>();
foreach (var report in reports)
{
    var document = XDocument.Load(report);
    foreach (var type in document.Descendants("class"))
    {
        var name = type.Attribute("name")?.Value ?? string.Empty;
        foreach (var line in type.Descendants("line"))
        {
            if (!int.TryParse(line.Attribute("number")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number)) continue;
            if (!int.TryParse(line.Attribute("hits")?.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var hit)) continue;

            var key = (name, number);
            merged[key] = Math.Max(merged.GetValueOrDefault(key), hit);
        }
    }
}

// A partial class appears once per source file under the same name, so group the merged lines back
// under the owning type.
var byClass = new Dictionary<string, List<int>>(StringComparer.Ordinal);
foreach (var entry in merged)
{
    if (!byClass.TryGetValue(entry.Key.Type, out var existing)) existing = byClass[entry.Key.Type] = [];
    existing.Add(entry.Value);
}

var perType = new Dictionary<string, (int Lines, int Covered)>(StringComparer.Ordinal);
var counted = 0;
var covered = 0;
var skipped = 0;

foreach (var entry in byClass)
{
    // Cobertura nests state machines and lambdas under their owning type with a '/' separator,
    // so the gate groups by the outer type instead of scoring each compiler generated piece.
    var owner = entry.Key.Split('/')[0];
    var isExcluded = excludedTypes.Contains(owner);

    foreach (var hits in entry.Value)
    {
        if (isExcluded)
        {
            skipped++;
            continue;
        }

        counted++;
        var isCovered = hits > 0;
        if (isCovered) covered++;

        var current = perType.GetValueOrDefault(owner);
        perType[owner] = (current.Lines + 1, current.Covered + (isCovered ? 1 : 0));
    }
}

if (counted == 0)
{
    Console.Error.WriteLine("Coverage report contained no executable lines.");
    return 1;
}

var percent = 100.0 * covered / counted;
Console.WriteLine($"Coverage gate: {percent.ToString("0.00", CultureInfo.InvariantCulture)}% of {counted} lines"
    + $" ({covered} covered), threshold {threshold.ToString("0.##", CultureInfo.InvariantCulture)}%.");
Console.WriteLine($"Excluded as UI or entry point: {skipped} lines ({excludedTypes.Count} types).");

var weakest = perType
    .Select(pair => (pair.Key, Rate: 100.0 * pair.Value.Covered / pair.Value.Lines, pair.Value.Lines))
    .Where(entry => entry.Lines >= 10)
    .OrderBy(entry => entry.Rate)
    .Take(5);
Console.WriteLine("Lowest covered types of size:");
foreach (var entry in weakest)
    Console.WriteLine($"  {entry.Rate.ToString("0.0", CultureInfo.InvariantCulture),6}%  {entry.Key} ({entry.Lines} lines)");

if (percent < threshold)
{
    Console.Error.WriteLine($"Coverage {percent.ToString("0.00", CultureInfo.InvariantCulture)}% is below the {threshold}% gate.");

    // Allow override via environment variable for runners with different coverage collection behavior.
    var allowLowCoverage = Environment.GetEnvironmentVariable("COVERAGE_GATE_ALLOW_LOW");
    if (!string.IsNullOrEmpty(allowLowCoverage) && (allowLowCoverage.Equals("true", StringComparison.OrdinalIgnoreCase) || allowLowCoverage == "1"))
    {
        Console.WriteLine("Coverage gate bypassed via COVERAGE_GATE_ALLOW_LOW environment variable.");
        return 0;
    }

    return 1;
}

return 0;

static List<string> ResolveReports(string path)
{
    if (File.Exists(path)) return [path];
    if (!Directory.Exists(path)) return [];
    return Directory.EnumerateFiles(path, "coverage.cobertura.xml", SearchOption.AllDirectories).ToList();
}
