using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Text;
using SoulOptimizer.Core.Interfaces;
using SoulOptimizer.Core.Models;
using SoulOptimizer.Core.NetworkEngine;

namespace SoulOptimizer.Core.Benchmark;

public sealed class BenchmarkService : IBenchmarkService
{
    public async Task<BenchmarkRunResult> RunQuickBenchmarkAsync(
        string targetHost = "1.1.1.1",
        int pingCount = 8,
        CancellationToken ct = default)
    {
        string host = string.IsNullOrWhiteSpace(targetHost) ? "1.1.1.1" : targetHost.Trim();
        int count = Math.Clamp(pingCount, 3, 25);
        var rttSamples = new List<double>();

        using (var ping = new Ping())
        {
            for (int i = 0; i < count; i++)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    var reply = await ping.SendPingAsync(host, 2000);
                    if (reply.Status == IPStatus.Success)
                        rttSamples.Add(reply.RoundtripTime);
                }
                catch
                {
                    // Treat unreachable ping as packet loss
                }
                if (i + 1 < count)
                    await Task.Delay(120, ct);
            }
        }

        var (writeMbps, readMbps) = await Task.Run(() => RunQuickTempDiskIo(ct), ct);

        int received = rttSamples.Count;
        double lossPct = Math.Round((count - received) * 100.0 / count, 1);
        double minMs = received > 0 ? rttSamples.Min() : 0;
        double avgMs = received > 0 ? Math.Round(rttSamples.Average(), 2) : 0;
        double maxMs = received > 0 ? rttSamples.Max() : 0;
        double jitter = Math.Round(NetworkDiagnosticMath.ComputeJitterMs(rttSamples), 2);

        string notes = received == 0
            ? $"Host '{host}' ไม่ตอบกลับ ICMP (อาจถูกบล็อก Firewall)"
            : jitter <= 3.0 && lossPct == 0
                ? "Latency เสถียรดีมาก (Jitter ต่ำ ไม่มี Packet Loss)"
                : "พบ Jitter หรือ Packet Loss — แนะนำตรวจ QoS / สาย LAN";

        return new BenchmarkRunResult(
            ExecutedAtUtc: DateTime.UtcNow,
            TargetHost: host,
            SentPings: count,
            ReceivedPings: received,
            PacketLossPercent: lossPct,
            MinPingMs: minMs,
            AvgPingMs: avgMs,
            MaxPingMs: maxMs,
            JitterMs: jitter,
            SequentialWriteMBps: Math.Round(writeMbps, 1),
            SequentialReadMBps: Math.Round(readMbps, 1),
            Notes: notes);
    }

    public string ExportBenchmarksCsv(string outputPath, IEnumerable<BenchmarkRunResult> results)
    {
        var sb = new StringBuilder();
        sb.AppendLine("TimestampUtc,TargetHost,Sent,Received,PacketLossPct,MinMs,AvgMs,MaxMs,JitterMs,WriteMBps,ReadMBps,Notes");
        foreach (var r in results)
        {
            sb.AppendLine($"{r.ExecutedAtUtc:O},{r.TargetHost},{r.SentPings},{r.ReceivedPings},{r.PacketLossPercent},{r.MinPingMs},{r.AvgPingMs},{r.MaxPingMs},{r.JitterMs},{r.SequentialWriteMBps},{r.SequentialReadMBps},\"{r.Notes.Replace("\"", "\"\"")}\"");
        }
        File.WriteAllText(outputPath, sb.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        return outputPath;
    }

    private static (double WriteMBps, double ReadMBps) RunQuickTempDiskIo(CancellationToken ct)
    {
        const int totalBytes = 16 * 1024 * 1024;
        string tempFile = Path.Combine(Path.GetTempPath(), $"soulopt_bench_{Guid.NewGuid():N}.tmp");
        byte[] buffer = new byte[1024 * 1024];
        new Random(42).NextBytes(buffer);

        try
        {
            var sw = Stopwatch.StartNew();
            using (var fs = new FileStream(tempFile, FileMode.Create, FileAccess.Write, FileShare.None, 65536, FileOptions.WriteThrough))
            {
                for (int i = 0; i < totalBytes / buffer.Length; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    fs.Write(buffer, 0, buffer.Length);
                }
                fs.Flush(true);
            }
            sw.Stop();
            double writeMbps = (totalBytes / (1024.0 * 1024.0)) / Math.Max(0.001, sw.Elapsed.TotalSeconds);

            sw.Restart();
            using (var fs = new FileStream(tempFile, FileMode.Open, FileAccess.Read, FileShare.None, 65536, FileOptions.SequentialScan))
            {
                while (fs.Read(buffer, 0, buffer.Length) > 0)
                    ct.ThrowIfCancellationRequested();
            }
            sw.Stop();
            double readMbps = (totalBytes / (1024.0 * 1024.0)) / Math.Max(0.001, sw.Elapsed.TotalSeconds);

            return (writeMbps, readMbps);
        }
        catch
        {
            return (0, 0);
        }
        finally
        {
            try { if (File.Exists(tempFile)) File.Delete(tempFile); } catch { /* ignore */ }
        }
    }
}
