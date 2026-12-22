using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using SoulOptimizer.Core.Interfaces;
using SoulOptimizer.Core.Models;

namespace SoulOptimizer.Core.SettingsManager;

public sealed partial class LogReaderService : ILogReaderService
{
    private const int MaxReadBytes = 8 * 1024 * 1024;

    [GeneratedRegex(@"^\[(?<ts>[^\]]+)\]\s+\[(?<lvl>[A-Za-z]+)\]\s+\[(?<src>[^\]]+)\]\s*(?<msg>.*)$")]
    private static partial Regex BracketWithSourceRegex();

    [GeneratedRegex(@"^\[(?<ts>[^\]]+)\]\s+\[(?<lvl>[A-Za-z]+)\]\s*(?<msg>.*)$")]
    private static partial Regex BracketSimpleRegex();

    [GeneratedRegex(@"^(?<ts>\d{4}-\d{2}-\d{2}[T ]\d{2}:\d{2}:\d{2}(?:\.\d+)?Z?)\s*\|\s*(?<lvl>[A-Za-z]+)\s*\|\s*(?<src>[^|]+?)\s*\|\s*(?<msg>.*)$")]
    private static partial Regex PipeFormatRegex();

    public IReadOnlyList<LogFileSummary> ListLogFiles(string logsDirectory)
    {
        if (string.IsNullOrWhiteSpace(logsDirectory) || !Directory.Exists(logsDirectory))
            return [];

        return Directory.EnumerateFiles(logsDirectory, "soul_optimizer_*.log", SearchOption.TopDirectoryOnly)
            .Select(p => new FileInfo(p))
            .OrderByDescending(fi => fi.LastWriteTimeUtc)
            .ThenByDescending(fi => fi.Name, StringComparer.OrdinalIgnoreCase)
            .Select(fi => new LogFileSummary(fi.Name, fi.FullName, fi.Length, fi.LastWriteTimeUtc))
            .ToList();
    }

    public IReadOnlyList<LogEntry> ReadEntries(string logFilePath, LogFilter? filter = null, bool newestFirst = true)
    {
        if (string.IsNullOrWhiteSpace(logFilePath) || !File.Exists(logFilePath))
            return [];

        var entries = new List<LogEntry>();
        string rawContent = ReadFileShared(logFilePath, MaxReadBytes, out bool truncated);
        var lines = rawContent.Split(["\r\n", "\n", "\r"], StringSplitOptions.None);

        int lineNo = 0;
        if (truncated)
        {
            entries.Add(new LogEntry(
                0, null, "-", "WARN", "LogViewer",
                "ไฟล์มีขนาดเกิน 8 MB — แสดงเฉพาะส่วนท้ายล่าสุดของไฟล์เพื่อความลื่นไหล",
                "[Truncated > 8 MB]"));
        }

        foreach (var line in lines)
        {
            lineNo++;
            if (string.IsNullOrEmpty(line))
                continue;

            var parsed = TryParseStructuredLine(lineNo, line);
            if (parsed is not null)
            {
                entries.Add(parsed);
            }
            else if (entries.Count > 0 && entries[^1].LineNumber > 0)
            {
                var prev = entries[^1];
                entries[^1] = prev with
                {
                    Message = prev.Message + Environment.NewLine + line,
                    RawLine = prev.RawLine + Environment.NewLine + line
                };
            }
            else
            {
                entries.Add(new LogEntry(lineNo, null, "-", "INFO", "Raw", line, line));
            }
        }

        IEnumerable<LogEntry> query = entries;
        if (filter is not null)
        {
            if (!string.IsNullOrWhiteSpace(filter.LevelFilter) &&
                !filter.LevelFilter.Equals("ALL", StringComparison.OrdinalIgnoreCase))
            {
                string want = NormalizeLevel(filter.LevelFilter);
                query = query.Where(e => e.Level.Equals(want, StringComparison.OrdinalIgnoreCase));
            }

            if (!string.IsNullOrWhiteSpace(filter.SearchQuery))
            {
                string term = filter.SearchQuery.Trim();
                query = query.Where(e =>
                    e.Message.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                    e.Source.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                    e.Level.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                    e.TimestampText.Contains(term, StringComparison.OrdinalIgnoreCase));
            }
        }

        return newestFirst
            ? query.OrderByDescending(e => e.LineNumber).ToList()
            : query.ToList();
    }

    public string BuildFilteredLogText(IEnumerable<LogEntry> entries)
    {
        var sb = new StringBuilder();
        foreach (var e in entries)
            sb.AppendLine(e.RawLine);
        return sb.ToString();
    }

    public int PruneExpiredLogs(string logsDirectory, int retentionDays)
    {
        if (string.IsNullOrWhiteSpace(logsDirectory) || !Directory.Exists(logsDirectory))
            return 0;

        int safeDays = Math.Clamp(retentionDays, 1, 365);
        DateTime cutoffUtc = DateTime.UtcNow.AddDays(-safeDays);
        int deleted = 0;

        var allFiles = ListLogFiles(logsDirectory);
        foreach (var file in allFiles.Skip(1))
        {
            if (file.LastWriteUtc < cutoffUtc)
            {
                try
                {
                    File.Delete(file.FullPath);
                    deleted++;
                }
                catch { /* ignore */ }
            }
        }

        return deleted;
    }

    public static string NormalizeLevel(string rawLevel)
    {
        string upper = rawLevel.Trim().ToUpperInvariant();
        return upper switch
        {
            "WARNING" or "WRN" => "WARN",
            "ERR" or "FATAL" or "CRITICAL" => "ERROR",
            "INF" or "INFORMATION" => "INFO",
            "DBG" => "DEBUG",
            _ => upper
        };
    }

    public static string ReadFileShared(string path, int maxBytes, out bool truncated)
    {
        truncated = false;
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        if (fs.Length > maxBytes)
        {
            truncated = true;
            fs.Seek(-maxBytes, SeekOrigin.End);
        }

        using var reader = new StreamReader(fs, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        string text = reader.ReadToEnd();

        if (truncated)
        {
            int firstNl = text.IndexOf('\n');
            if (firstNl >= 0 && firstNl + 1 < text.Length)
                text = text[(firstNl + 1)..];
        }

        return text;
    }

    private static LogEntry? TryParseStructuredLine(int lineNo, string line)
    {
        var m = BracketWithSourceRegex().Match(line);
        if (m.Success)
            return BuildEntry(lineNo, m.Groups["ts"].Value, m.Groups["lvl"].Value, m.Groups["src"].Value, m.Groups["msg"].Value, line);

        m = PipeFormatRegex().Match(line);
        if (m.Success)
            return BuildEntry(lineNo, m.Groups["ts"].Value, m.Groups["lvl"].Value, m.Groups["src"].Value.Trim(), m.Groups["msg"].Value, line);

        m = BracketSimpleRegex().Match(line);
        if (m.Success)
            return BuildEntry(lineNo, m.Groups["ts"].Value, m.Groups["lvl"].Value, "General", m.Groups["msg"].Value, line);

        return null;
    }

    private static LogEntry BuildEntry(int lineNo, string tsRaw, string lvlRaw, string src, string msg, string rawLine)
    {
        DateTime? parsedTs = DateTime.TryParse(tsRaw, CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeLocal | DateTimeStyles.AllowWhiteSpaces, out var dt)
            ? dt
            : null;

        return new LogEntry(
            LineNumber: lineNo,
            Timestamp: parsedTs,
            TimestampText: tsRaw.Trim(),
            Level: NormalizeLevel(lvlRaw),
            Source: string.IsNullOrWhiteSpace(src) ? "General" : src.Trim(),
            Message: msg,
            RawLine: rawLine);
    }
}
