using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;

namespace PhoneBox.Agent;

/// <summary>
/// The game's frame rate for the Game performance widget: <see cref="State"/> says why there is none ("ready",
/// "nopresentmon", "access", "failed", "idle" while no game draws), the rest describes the game drawing now.
/// </summary>
public sealed record FrameView(bool Found, string State, string? Game, double? Fps, double? Low1, double? FrameMs,
    IReadOnlyList<double> History, string? Error = null);

/// <summary>
/// Frame times from Intel's PresentMon (github.com/GameTechDev/PresentMon), the tool games and GPU vendors use to
/// measure FPS: Windows has no other public source. PresentMon runs only while some phone asked for a Game performance
/// widget in the last 30 s, and is ended when none does. The executable is the one in the widget's options, or found in
/// PATH, the WinGet packages, PhoneBox's tools folder or Intel's install folder. Reading frames needs the Windows
/// permission to trace performance: an administrator, or a member of "Performance Log Users".
/// </summary>
public sealed class FrameMonitor(ConfigStore config, ILogger<FrameMonitor> log) : BackgroundService
{
    internal const string Type = "game-fps";
    private const string Session = "PhoneBoxFrames";
    private static readonly string[] Ignored = ["dwm", "explorer", "PhoneBoxAgent", "steamwebhelper", "msedgewebview2", "Discord", "chrome", "msedge", "firefox"];

    private readonly object _gate = new();
    /// <summary>Frames per process id: when it was read (ms) and its frame time.</summary>
    private readonly Dictionary<int, (string App, Queue<(long At, double Ms)> Frames)> _frames = [];
    private readonly Queue<double> _history = new();
    private long _wantedAt = long.MinValue / 2, _historyAt;
    private string? _wantedPath;
    private string _state = "idle";
    private string? _error;
    private Process? _proc;

    internal Func<long> Clock { get; init; } = () => Environment.TickCount64;
    internal Func<int>? ForegroundPid { get; init; }

    public FrameView View(string? deviceId, string? widget)
    {
        if (PanelWidgets.Find(config.Get(), deviceId, widget, Type) is not { } w) return new(false, "idle", null, null, null, null, []);
        lock (_gate)
        {
            _wantedAt = Clock();
            _wantedPath = w.Str("presentMon") is { Length: > 0 } p ? p.Trim().Trim('"') : null;
            var (game, fps, low, ms) = Current();
            var state = _state == "ready" && fps is null ? "idle" : _state;
            return new(true, state, game, fps, low, ms, _history.ToList(), _error);
        }
    }

    /// <summary>The game drawing now: the foreground window's process if it presents, otherwise the busiest one.</summary>
    private (string? Game, double? Fps, double? Low1, double? FrameMs) Current()
    {
        var now = Clock();
        foreach (var f in _frames.Values) while (f.Frames.Count > 0 && now - f.Frames.Peek().At > 30_000) f.Frames.Dequeue();
        int Recent(Queue<(long At, double Ms)> q) => q.Count(x => now - x.At <= 2000);
        var fg = (ForegroundPid ?? Foreground)();
        var pick = _frames.TryGetValue(fg, out var mine) && Recent(mine.Frames) > 5 ? (fg, mine)
            : _frames.Where(kv => !Ignored.Contains(kv.Value.App, StringComparer.OrdinalIgnoreCase) && Recent(kv.Value.Frames) > 5)
                .OrderByDescending(kv => Recent(kv.Value.Frames)).Select(kv => (kv.Key, kv.Value)).FirstOrDefault();
        if (pick.Item2.Frames is null) return (null, null, null, null);
        var frames = pick.Item2.Frames.ToList();
        var (fps, low, ms) = Figures(frames.Where(x => now - x.At <= 1000).Select(x => x.Ms).ToList(), frames.Select(x => x.Ms).ToList());
        if (fps is { } v && now - _historyAt >= 1000)
        {
            _historyAt = now;
            _history.Enqueue(Math.Round(v));
            while (_history.Count > 60) _history.Dequeue();
        }
        return (pick.Item2.App, fps, low, ms);
    }

    /// <summary>
    /// FPS from the last second's frame times, the 1% low (the frame rate of the slowest 1% of frames in the last 30 s,
    /// as benchmark tools report it) and the average frame time.
    /// </summary>
    internal static (double? Fps, double? Low1, double? FrameMs) Figures(IReadOnlyList<double> lastSecond, IReadOnlyList<double> window)
    {
        if (lastSecond.Count == 0) return (null, null, null);
        var avg = lastSecond.Average();
        var fps = avg > 0 ? Math.Round(1000 / avg, 0) : (double?)null;
        double? low = null;
        if (window.Count >= 20)
        {
            var sorted = window.OrderByDescending(x => x).ToList();
            var slow = sorted.Take(Math.Max(1, sorted.Count / 100)).Average();
            low = slow > 0 ? Math.Round(1000 / slow, 0) : null;
        }
        return (fps, low, Math.Round(avg, 1));
    }

    /// <summary>The CSV columns PresentMon writes: version 2 has FrameTime, version 1 MsBetweenPresents.</summary>
    internal sealed record Columns(int App, int Pid, int Ms);

    internal static Columns? Header(string line)
    {
        var cols = line.Split(',').Select(c => c.Trim()).ToList();
        int Find(params string[] names) => cols.FindIndex(c => names.Any(n => string.Equals(c, n, StringComparison.OrdinalIgnoreCase)));
        var (app, pid, ms) = (Find("Application"), Find("ProcessID"), Find("FrameTime", "MsBetweenPresents"));
        return app < 0 || pid < 0 || ms < 0 ? null : new(app, pid, ms);
    }

    internal static (string App, int Pid, double Ms)? Row(Columns c, string line)
    {
        var cols = line.Split(',');
        if (cols.Length <= Math.Max(c.App, Math.Max(c.Pid, c.Ms))) return null;
        if (!int.TryParse(cols[c.Pid], NumberStyles.Integer, CultureInfo.InvariantCulture, out var pid)) return null;
        if (!double.TryParse(cols[c.Ms], NumberStyles.Float, CultureInfo.InvariantCulture, out var ms) || ms <= 0 || ms > 5000) return null;
        var app = cols[c.App].Trim();
        if (app.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) app = app[..^4];
        return (app, pid, ms);
    }

    internal void Add(string app, int pid, double ms)
    {
        lock (_gate)
        {
            if (!_frames.TryGetValue(pid, out var f)) _frames[pid] = f = (app, new Queue<(long, double)>());
            f.Frames.Enqueue((Clock(), ms));
            while (f.Frames.Count > 20_000) f.Frames.Dequeue(); // 30 s of a 600 FPS game
        }
    }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        if (!OperatingSystem.IsWindows()) return;
        while (!ct.IsCancellationRequested)
        {
            bool wanted;
            string? configured;
            lock (_gate) { wanted = Clock() - _wantedAt < 30_000; configured = _wantedPath; }
            if (wanted && _proc is null) Start(configured);
            else if (!wanted && _proc is not null) Stop();
            try { await Task.Delay(1000, ct); } catch (OperationCanceledException) { break; }
        }
        Stop();
    }

    private void Start(string? configured)
    {
        var exe = configured is not null ? (File.Exists(configured) && configured.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? configured : null) : FindPresentMon();
        if (exe is null) { SetState("nopresentmon", null); return; }
        var psi = new ProcessStartInfo(exe)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
            ArgumentList = { "--output_stdout", "--no_console_stats", "--stop_existing_session", "--session_name", Session },
        };
        try
        {
            var p = Process.Start(psi)!;
            _proc = p;
            SetState("ready", null);
            _ = Task.Run(() => ReadFrames(p));
            _ = Task.Run(async () =>
            {
                var err = await p.StandardError.ReadToEndAsync();
                await p.WaitForExitAsync();
                if (_proc != p) return;
                _proc = null;
                var denied = err.Contains("access", StringComparison.OrdinalIgnoreCase) || err.Contains("admin", StringComparison.OrdinalIgnoreCase)
                    || err.Contains("Performance Log Users", StringComparison.OrdinalIgnoreCase);
                SetState(denied ? "access" : "failed", err.Trim() is { Length: > 0 } e ? e[..Math.Min(e.Length, 300)] : null);
                log.LogInformation("PresentMon ended ({Code}): {Err}", p.ExitCode, err.Trim());
                lock (_gate) _wantedAt = Clock() - 25_000; // try again in about 5 s if a widget still asks, not in a tight loop
            });
            log.LogInformation("PresentMon started for the Game performance widget: {Exe}", exe);
        }
        catch (Exception ex) { SetState("failed", ex.Message); }
    }

    private void ReadFrames(Process p)
    {
        Columns? cols = null;
        try
        {
            while (p.StandardOutput.ReadLine() is { } line)
            {
                if (cols is null) { cols = Header(line); continue; }
                if (Row(cols, line) is { } r) Add(r.App, r.Pid, r.Ms);
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or ObjectDisposedException) { }
    }

    private void Stop()
    {
        var p = _proc;
        _proc = null;
        if (p is null) return;
        try { if (!p.HasExited) p.Kill(); } catch { }
        p.Dispose();
        lock (_gate) { _frames.Clear(); _history.Clear(); }
        SetState("idle", null);
        log.LogInformation("PresentMon stopped: no Game performance widget is shown");
    }

    private void SetState(string state, string? error) { lock (_gate) { _state = state; _error = error; } }

    /// <summary>PresentMon's console executable in the usual places, newest name first.</summary>
    internal static string? FindPresentMon()
    {
        var dirs = new List<string>();
        dirs.AddRange((Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries));
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        dirs.Add(Path.Combine(local, "PhoneBox-proprio", "tools"));
        dirs.Add(Path.Combine(local, "PhoneBox", "tools"));
        dirs.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Intel", "PresentMon", "PresentMonConsoleApplication"));
        var winget = Path.Combine(local, "Microsoft", "WinGet", "Packages");
        try { if (Directory.Exists(winget)) dirs.AddRange(Directory.GetDirectories(winget, "*PresentMon*")); } catch { }
        foreach (var dir in dirs)
        {
            try
            {
                if (!Directory.Exists(dir)) continue;
                var hit = Directory.EnumerateFiles(dir, "PresentMon*.exe").Where(f => !f.Contains("Service", StringComparison.OrdinalIgnoreCase))
                    .OrderByDescending(f => f, StringComparer.OrdinalIgnoreCase).FirstOrDefault();
                if (hit is not null) return hit;
            }
            catch { }
        }
        return null;
    }

    private static int Foreground()
    {
        if (!OperatingSystem.IsWindows()) return -1;
        var hwnd = GetForegroundWindow();
        if (hwnd == IntPtr.Zero) return -1;
        GetWindowThreadProcessId(hwnd, out var pid);
        return (int)pid;
    }

    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
}
