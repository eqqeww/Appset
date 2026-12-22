using System.Diagnostics;
using System.Text.Json;
using SoulOptimizer.Core.Interfaces;
using SoulOptimizer.Core.Models;

namespace SoulOptimizer.Core.NetworkEngine;

public static class NetworkParsers
{
    public const string SoulPolicyPrefix = "SOULOPT_FiveM_";
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    public static bool IsSoulOptimizerPolicyName(string? name)
        => !string.IsNullOrWhiteSpace(name) &&
           name.StartsWith(SoulPolicyPrefix, StringComparison.OrdinalIgnoreCase);

    public static TcpGlobalSnapshot? ParseTcpGlobalJson(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            return JsonSerializer.Deserialize<TcpGlobalSnapshot>(json.Trim(), JsonOptions);
        }
        catch
        {
            return null;
        }
    }

    public static IReadOnlyList<QosPolicyItem> ParseQosPoliciesJson(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        try
        {
            string trimmed = json.Trim();
            if (trimmed.StartsWith('{'))
                trimmed = "[" + trimmed + "]";

            using var doc = JsonDocument.Parse(trimmed);
            var list = new List<QosPolicyItem>();
            foreach (var el in doc.RootElement.EnumerateArray())
            {
                string name = GetStr(el, "Name");
                list.Add(new QosPolicyItem(
                    Name: name,
                    PolicyStore: GetStr(el, "PolicyStore", "LocalStore"),
                    AppPathName: GetStr(el, "AppPathNameMatchCondition"),
                    NetworkProfile: GetStr(el, "NetworkProfile", "All"),
                    Protocol: GetStr(el, "IPProtocolMatchCondition", "Both"),
                    DscpValue: GetInt(el, "DSCPAction"),
                    Precedence: GetInt(el, "Precedence", 127),
                    Source: GetStr(el, "Owner", "Local"),
                    IsManagedBySoul: IsSoulOptimizerPolicyName(name)));
            }
            return list;
        }
        catch
        {
            return [];
        }
    }

    public static IReadOnlyList<NetworkAdapterSummary> ParseAdaptersJson(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        try
        {
            string trimmed = json.Trim();
            if (trimmed.StartsWith('{'))
                trimmed = "[" + trimmed + "]";
            return JsonSerializer.Deserialize<List<NetworkAdapterSummary>>(trimmed, JsonOptions) ?? [];
        }
        catch
        {
            return [];
        }
    }

    private static string GetStr(JsonElement el, string prop, string fallback = "")
        => el.TryGetProperty(prop, out var v) && v.ValueKind != JsonValueKind.Null ? v.ToString() : fallback;

    private static int GetInt(JsonElement el, string prop, int fallback = 0)
    {
        if (!el.TryGetProperty(prop, out var v)) return fallback;
        if (v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out int n)) return n;
        return int.TryParse(v.ToString(), out int parsed) ? parsed : fallback;
    }
}

public static class NetworkDiagnosticMath
{
    public static bool ValidateDscpValue(int dscp) => dscp >= 0 && dscp <= 63;

    public static double ComputeJitterMs(IReadOnlyList<double> samplesMs)
    {
        if (samplesMs.Count < 2) return 0;
        double diffSum = 0;
        for (int i = 1; i < samplesMs.Count; i++)
            diffSum += Math.Abs(samplesMs[i] - samplesMs[i - 1]);
        return diffSum / (samplesMs.Count - 1);
    }
}

public sealed class PowerShellRunner : IPowerShellRunner
{
    public PowerShellResult RunScript(
        string script,
        IReadOnlyDictionary<string, string>? environmentVars = null,
        int timeoutMs = 15000)
    {
        var psi = new ProcessStartInfo
        {
            FileName = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), @"WindowsPowerShell\v1.0\powershell.exe"),
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        psi.ArgumentList.Add("-NoProfile");
        psi.ArgumentList.Add("-NonInteractive");
        psi.ArgumentList.Add("-ExecutionPolicy");
        psi.ArgumentList.Add("Bypass");
        psi.ArgumentList.Add("-Command");
        psi.ArgumentList.Add(script);

        if (environmentVars is not null)
        {
            foreach (var kv in environmentVars)
                psi.Environment[kv.Key] = kv.Value;
        }

        try
        {
            using var proc = Process.Start(psi) ?? throw new InvalidOperationException("Cannot launch powershell.exe");
            string stdout = proc.StandardOutput.ReadToEnd();
            string stderr = proc.StandardError.ReadToEnd();
            if (!proc.WaitForExit(timeoutMs))
            {
                try { proc.Kill(entireProcessTree: true); } catch { /* ignore */ }
                return new PowerShellResult(-1, stdout, "PowerShell execution timed out.");
            }
            return new PowerShellResult(proc.ExitCode, stdout, stderr);
        }
        catch (Exception ex)
        {
            return new PowerShellResult(-1, string.Empty, ex.Message);
        }
    }
}
