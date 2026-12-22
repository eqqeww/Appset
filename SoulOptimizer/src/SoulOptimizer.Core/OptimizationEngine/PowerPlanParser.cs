using System.Text.RegularExpressions;
using SoulOptimizer.Core.Models;

namespace SoulOptimizer.Core.OptimizationEngine;

public static partial class PowerPlanParser
{
    [GeneratedRegex(@"([0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12})\s*\(([^)]+)\)\s*(\*)?")]
    private static partial Regex SchemeRegex();

    public static PowerPlanInfo? ParseActiveScheme(string powerCfgOutput)
    {
        if (string.IsNullOrWhiteSpace(powerCfgOutput)) return null;
        var m = SchemeRegex().Match(powerCfgOutput);
        if (!m.Success) return null;
        return new PowerPlanInfo(m.Groups[1].Value.Trim(), m.Groups[2].Value.Trim(), true);
    }

    public static IReadOnlyList<PowerPlanInfo> ParseList(string powerCfgOutput)
    {
        var list = new List<PowerPlanInfo>();
        if (string.IsNullOrWhiteSpace(powerCfgOutput)) return list;

        foreach (Match m in SchemeRegex().Matches(powerCfgOutput))
        {
            list.Add(new PowerPlanInfo(
                Guid: m.Groups[1].Value.Trim(),
                Name: m.Groups[2].Value.Trim(),
                IsActive: m.Groups[3].Success));
        }
        return list;
    }
}
