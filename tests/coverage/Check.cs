// Fails when the tests cover less of the packages than they did. Usage: dotnet run Check.cs -- <cobertura file>
// A threshold only goes up: raise it when the coverage does.
using System.Globalization;
using System.Xml.Linq;

var thresholds = new Dictionary<string, (double Lines, double Branches)>
{
    ["SignalR.Proximity"] = (93, 88),
    ["SignalR.Proximity.Core"] = (94, 83),
    ["SignalR.Proximity.Hosting"] = (93, 81),
    ["SignalR.Proximity.AspNetCore.Extensions"] = (95, 80),
    ["SignalR.Proximity.TS.ContractGenerator"] = (94, 86),
};
var failed = false;
var packages = XDocument.Load(args[0]).Descendants("package").ToDictionary(p => Path.GetFileNameWithoutExtension(p.Attribute("name")!.Value + ".dll"), p => p);
foreach (var (name, (lines, branches)) in thresholds)
{
    if (!packages.TryGetValue(name, out var package))
    {
        Console.WriteLine($"{name}: not measured");
        failed = true;
        continue;
    }
    double Rate(string attribute) => 100 * double.Parse(package.Attribute(attribute)!.Value, CultureInfo.InvariantCulture);
    var (l, b) = (Rate("line-rate"), Rate("branch-rate"));
    var ok = l >= lines && b >= branches;
    failed |= !ok;
    Console.WriteLine(FormattableString.Invariant($"{(ok ? "ok    " : "FAILED")} {name}: lines {l:F1} % (at least {lines}), branches {b:F1} % (at least {branches})"));
}
return failed ? 1 : 0;
