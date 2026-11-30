using System.Diagnostics;
using System.Text.Json;

namespace PhoneBox.Agent;

/// <summary>What the Game mode widget shows: on or off, since when, what it closed and the power plan it chose.</summary>
public sealed record GameModeView(bool Found, bool On, long? Since, IReadOnlyList<string> Closed, string? Plan, bool CanControl,
    string? Error = null);

/// <summary>
/// The Game mode widget: one tap closes the apps listed in the widget (Docker, Ollama, Teams…) and switches the
/// power plan; a second tap puts the old plan back and starts the closed apps again (with "Restore on exit", the
/// default). Off by default per widget ("Let the phone switch Game mode"), and the agent reads that widget's own
/// options: the phone only says on or off, never which apps or which plan.
/// </summary>
public sealed class GameMode(ConfigStore config, ProcessMonitor procs, ControlDeck deck, ILogger<GameMode> log)
{
    internal const string Type = "game-mode";

    /// <summary>The standard Windows power plans (the same GUIDs on every Windows).</summary>
    internal static readonly IReadOnlyDictionary<string, string> PlanIds = new Dictionary<string, string>
    {
        ["balanced"] = "381b4222-f694-41f0-9685-ff5bb260df2e",
        ["high"] = "8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c",
        ["ultimate"] = "e9a42b02-d5df-448d-aa00-03f14749eb61",
    };

    private readonly SemaphoreSlim _gate = new(1, 1);
    private bool _on;
    private long? _since;
    private string? _previousPlan, _planName;
    private readonly List<(string Name, string? Exe)> _closed = [];

    internal Action<ProcessStartInfo> StartProcess { get; init; } = psi => { using var p = Process.Start(psi); };
    internal Func<string, TimeSpan, (int Found, string? Exe, string? Error)>? CloseApp { get; init; }
    internal Func<IReadOnlyList<DeckItem>>? Plans { get; init; }
    internal Func<string, Task<bool>>? SetPlan { get; init; }

    /// <summary>The process names a widget closes: one per line, ".exe" taken off, at most 20.</summary>
    internal static IReadOnlyList<string> AppsOf(WidgetConfig w)
    {
        IEnumerable<string> raw = w.Opt("apps") switch
        {
            { ValueKind: JsonValueKind.Array } a => a.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.String).Select(e => e.GetString()!),
            { ValueKind: JsonValueKind.String } s => s.GetString()!.Split('\n'),
            _ => [],
        };
        return raw.Select(x => x.Trim().Trim('"'))
            .Select(x => x.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? x[..^4] : x)
            .Where(x => x.Length is > 0 and <= 128 && x.IndexOfAny(['\\', '/', ':', '*', '?']) < 0)
            .Distinct(StringComparer.OrdinalIgnoreCase).Take(20).ToList();
    }

    public GameModeView View(string? deviceId, string? widget)
    {
        if (PanelWidgets.Find(config.Get(), deviceId, widget, Type) is not { } w) return new(false, false, null, [], null, false);
        lock (_closed) return new(true, _on, _since, _closed.Select(c => c.Name).ToList(), _planName, w.Bool("allowControl") == true);
    }

    /// <summary>Turns Game mode on or off for the asking widget; returns the new view (with an error when it was refused).</summary>
    public async Task<GameModeView> Switch(string? deviceId, string? widget, bool on, CancellationToken ct)
    {
        if (PanelWidgets.Find(config.Get(), deviceId, widget, Type) is not { } w) return new(false, false, null, [], null, false, "off");
        if (w.Bool("allowControl") != true) return View(deviceId, widget) with { Error = "off" };
        await _gate.WaitAsync(ct);
        try
        {
            if (on && !_on) await TurnOn(w);
            else if (!on && _on) await TurnOff(w.Bool("restore") != false);
        }
        finally { _gate.Release(); }
        return View(deviceId, widget);
    }

    private IReadOnlyList<DeckItem> CurrentPlans() => Plans is not null ? Plans() : deck.PowerPlans();

    private async Task<bool> ApplyPlan(string id) =>
        SetPlan is not null ? await SetPlan(id) : (await deck.Act("power-plan", id, null, null, null, null, CancellationToken.None)).Ok;

    private async Task TurnOn(WidgetConfig w)
    {
        var closed = new List<(string, string?)>();
        foreach (var name in AppsOf(w))
        {
            // each app gets a few seconds to save and close by itself; Close then ends what is left
            var (found, exe, error) = await Task.Run(() => (CloseApp ?? procs.Close)(name, TimeSpan.FromSeconds(5)));
            if (found > 0) closed.Add((name, exe));
            if (error is not null) log.LogInformation("game mode: {Name}: {Error}", name, error);
        }
        string? previous = null, planName = null;
        if (w.Str("powerPlan") is { } key && PlanIds.TryGetValue(key, out var target))
        {
            var plans = CurrentPlans();
            previous = plans.FirstOrDefault(p => p.State == "Active")?.Id;
            var plan = plans.FirstOrDefault(p => string.Equals(p.Id, target, StringComparison.OrdinalIgnoreCase));
            if (plan is not null && !string.Equals(previous, plan.Id, StringComparison.OrdinalIgnoreCase) && await ApplyPlan(plan.Id))
                planName = plan.Name;
            else if (plan is not null && string.Equals(previous, plan.Id, StringComparison.OrdinalIgnoreCase)) { planName = plan.Name; previous = null; }
            else previous = null; // the plan is not on this computer (Ultimate is hidden on most): nothing to put back
        }
        lock (_closed)
        {
            _closed.Clear();
            _closed.AddRange(closed);
            (_on, _since, _previousPlan, _planName) = (true, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), previous, planName);
        }
        log.LogInformation("game mode on: {Count} apps closed, plan {Plan}", closed.Count, planName ?? "unchanged");
    }

    private async Task TurnOff(bool restore)
    {
        List<(string Name, string? Exe)> closed;
        string? previous;
        lock (_closed)
        {
            closed = [.. _closed];
            previous = _previousPlan;
            _closed.Clear();
            (_on, _since, _previousPlan, _planName) = (false, null, null, null);
        }
        if (!restore) return;
        if (previous is not null && !await ApplyPlan(previous)) log.LogInformation("game mode: the previous power plan could not be restored");
        foreach (var (name, exe) in closed)
        {
            if (exe is null || !File.Exists(exe)) continue;
            try { StartProcess(new ProcessStartInfo(exe) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(exe) ?? "" }); }
            catch (Exception ex) { log.LogInformation("game mode: {Name} could not be started again: {Msg}", name, ex.Message); }
        }
        log.LogInformation("game mode off: {Count} apps started again", closed.Count(c => c.Exe is not null));
    }
}
