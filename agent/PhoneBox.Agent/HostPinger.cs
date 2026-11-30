using System.Net.NetworkInformation;
using System.Text.Json;

namespace PhoneBox.Agent;

/// <summary>One target of the Connection quality widget: the last answer, the 5-minute figures and the recent history.</summary>
public sealed record HostStats(string Name, string Host, double? Ms, double? Avg, double? Min, double? Max, double? Jitter,
    double Loss, int Samples, IReadOnlyList<double?> History);

public sealed record HostPingView(bool Found, int IntervalSec, IReadOnlyList<HostStats> Hosts);

/// <summary>
/// The Connection quality widget: pings the hosts listed in the widget ("Name=host", one per line; at most 6) every
/// 2 s and keeps 5 minutes per host: average, best, worst, jitter (the mean change between two answers) and loss.
/// The hosts come from the widget's options, never from the request, and only hosts some phone asked about in the last
/// minute are pinged, so nothing goes out while no panel shows the widget.
/// </summary>
public sealed class HostPinger(ConfigStore config, ILogger<HostPinger> log) : BackgroundService
{
    internal const string Type = "ping-monitor";
    internal const int IntervalSec = 2, Keep = 150, MaxHosts = 6;
    private static readonly TimeSpan WantedFor = TimeSpan.FromMinutes(1);

    private sealed class Target
    {
        public readonly Queue<double?> Samples = new();
        public long WantedAt;
    }

    private readonly Dictionary<string, Target> _targets = new(StringComparer.OrdinalIgnoreCase);

    internal Func<string, Task<double?>>? PingOnce { get; init; }
    internal Func<long> Clock { get; init; } = () => Environment.TickCount64;

    /// <summary>The widget's targets as (name, host): "Name=host" or a bare host; bad host names are left out.</summary>
    internal static IReadOnlyList<(string Name, string Host)> HostsOf(WidgetConfig w)
    {
        IEnumerable<string> raw = w.Opt("hosts") switch
        {
            { ValueKind: JsonValueKind.Array } a => a.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.String).Select(e => e.GetString()!),
            { ValueKind: JsonValueKind.String } s => s.GetString()!.Split('\n'),
            _ => ["Cloudflare=1.1.1.1", "Google=8.8.8.8"],
        };
        var list = new List<(string, string)>();
        foreach (var line in raw.Select(x => x.Trim()).Where(x => x.Length > 0))
        {
            var eq = line.LastIndexOf('=');
            var (name, host) = eq > 0 ? (line[..eq].Trim(), line[(eq + 1)..].Trim()) : (line, line);
            if (!ValidHost(host) || list.Any(x => string.Equals(x.Item2, host, StringComparison.OrdinalIgnoreCase))) continue;
            list.Add((name.Length is > 0 and <= 40 ? name : host, host));
            if (list.Count == MaxHosts) break;
        }
        return list;
    }

    /// <summary>A host name or an IP address: letters, digits, dots, hyphens and (IPv6) colons, at most 253.</summary>
    internal static bool ValidHost(string h) => h.Length is > 0 and <= 253 && h.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or ':')
        && !h.StartsWith('-') && !h.StartsWith('.');

    public HostPingView View(string? deviceId, string? widget)
    {
        if (PanelWidgets.Find(config.Get(), deviceId, widget, Type) is not { } w) return new(false, IntervalSec, []);
        var now = Clock();
        var result = new List<HostStats>();
        lock (_targets)
        {
            foreach (var (name, host) in HostsOf(w))
            {
                if (!_targets.TryGetValue(host, out var t)) _targets[host] = t = new Target();
                t.WantedAt = now;
                result.Add(Stats(name, host, t.Samples.ToList()));
            }
        }
        return new(true, IntervalSec, result);
    }

    /// <summary>The figures of one host from its samples (null = no answer), oldest first.</summary>
    internal static HostStats Stats(string name, string host, IReadOnlyList<double?> samples)
    {
        var ok = samples.Where(s => s is not null).Select(s => s!.Value).ToList();
        double? jitter = null;
        if (ok.Count >= 2) jitter = Math.Round(ok.Zip(ok.Skip(1), (a, b) => Math.Abs(b - a)).Average(), 1);
        return new(name, host, samples.Count > 0 ? samples[^1] : null,
            ok.Count > 0 ? Math.Round(ok.Average(), 1) : null, ok.Count > 0 ? ok.Min() : null, ok.Count > 0 ? ok.Max() : null,
            jitter, samples.Count > 0 ? Math.Round(100.0 * (samples.Count - ok.Count) / samples.Count, 1) : 0, samples.Count,
            samples.Skip(Math.Max(0, samples.Count - 60)).ToList());
    }

    internal void Record(string host, double? ms)
    {
        lock (_targets)
        {
            if (!_targets.TryGetValue(host, out var t)) return;
            t.Samples.Enqueue(ms);
            while (t.Samples.Count > Keep) t.Samples.Dequeue();
        }
    }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            string[] hosts;
            lock (_targets)
            {
                // a host no phone asked about for a minute is dropped, with its history
                foreach (var stale in _targets.Where(kv => Clock() - kv.Value.WantedAt > WantedFor.TotalMilliseconds).Select(kv => kv.Key).ToList())
                    _targets.Remove(stale);
                hosts = [.. _targets.Keys];
            }
            // in parallel, so one host that does not answer (2 s timeout) does not delay the others
            await Task.WhenAll(hosts.Select(async h => Record(h, await (PingOnce ?? Send)(h))));
            try { await Task.Delay(TimeSpan.FromSeconds(IntervalSec), ct); } catch (OperationCanceledException) { break; }
        }
    }

    private async Task<double?> Send(string host)
    {
        try
        {
            using var p = new Ping();
            var r = await p.SendPingAsync(host, 2000);
            return r.Status == IPStatus.Success ? r.RoundtripTime : null;
        }
        catch (Exception ex) when (ex is PingException or ArgumentException or InvalidOperationException)
        {
            log.LogDebug("ping {Host}: {Msg}", host, ex.Message);
            return null;
        }
    }
}
