using System.Diagnostics;
using System.Text.Json;
#if WINDOWS
using System.Drawing.Imaging;
#endif

namespace PhoneBox.Agent;

/// <summary>A game in the Game launcher: <see cref="Id"/> is "store:key" (steam:440, epic:Fortnite, riot:valorant.live, custom:0).</summary>
public sealed record LauncherGame(string Id, string Store, string Name, long LastPlayed, bool Icon);

/// <summary>What the phone gets: whether the widget is there at all, the games and the one Steam says is running.</summary>
public sealed record LauncherView(bool Found, string? Running, IReadOnlyList<LauncherGame> Games);

/// <summary>
/// The Game launcher widget: installed games from Steam (through <see cref="SteamLibrary"/>), the Epic Games Launcher
/// and the Riot Client, plus games the user lists by hand in the widget's options ("Name=C:\path\game.exe"), in one
/// grid. Everything is read from the stores' own files on this computer; nothing needs a sign-in. Starting a game is
/// opt-in per widget, like the Steam library: the agent reads the asking widget's own options, never the request.
/// </summary>
public sealed class GameLibrary(ConfigStore config, SteamLibrary steam, ILogger<GameLibrary> log)
{
    internal const string Type = "game-launcher";
    internal static readonly string[] Stores = ["steam", "epic", "riot", "custom"];

    /// <summary>A game this class can start: how, and where its icon comes from.</summary>
    internal sealed record Entry(LauncherGame Game, string? Exe, Func<ProcessStartInfo>? Start);

    private readonly object _gate = new();
    private readonly Dictionary<string, (long At, List<Entry> Games)> _scans = [];
    private readonly Dictionary<string, byte[]?> _icons = new(StringComparer.OrdinalIgnoreCase);

    internal Func<string> ProgramData { get; init; } = () => Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
    internal Func<long> Clock { get; init; } = () => Environment.TickCount64;
    internal Action<ProcessStartInfo> StartProcess { get; init; } = psi => { using var p = Process.Start(psi); };
    internal Func<IReadOnlyList<SteamGame>?>? SteamGames { get; init; }
    internal Func<string, bool> FileExists { get; init; } = File.Exists;

    /// <summary>The widget's stores, in the fixed order; a widget without the option shows them all.</summary>
    internal static IReadOnlyList<string> StoresOf(WidgetConfig w)
    {
        if (w.Opt("stores") is not { ValueKind: JsonValueKind.Array } arr) return Stores;
        var picked = arr.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.String).Select(e => e.GetString()).ToHashSet();
        return Stores.Where(picked.Contains).ToList();
    }

    private static IEnumerable<string> LinesOf(WidgetConfig w, string key) => w.Opt(key) switch
    {
        { ValueKind: JsonValueKind.Array } a => a.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.String).Select(e => e.GetString()!),
        { ValueKind: JsonValueKind.String } s => s.GetString()!.Split('\n'),
        _ => [],
    };

    /// <summary>The games for the asking widget, or <see cref="LauncherView.Found"/> false when it is not on an enabled page.</summary>
    public LauncherView View(string? deviceId, string? widget)
    {
        if (PanelWidgets.Find(config.Get(), deviceId, widget, Type) is not { } w) return new(false, null, []);
        var games = Scan(w).Select(e => e.Game).ToList();
        string? running = null;
        if (StoresOf(w).Contains("steam"))
        {
            var view = steam.View();
            running = view.Running is { } id ? "steam:" + id : null;
        }
        return new(true, running, games);
    }

    /// <summary>The games of a widget, read again at most every 30 s (per set of stores and custom entries).</summary>
    private List<Entry> Scan(WidgetConfig w)
    {
        var stores = StoresOf(w);
        var custom = stores.Contains("custom") ? LinesOf(w, "custom").ToList() : [];
        var key = string.Join(',', stores) + "\n" + string.Join('\n', custom);
        lock (_gate)
        {
            if (_scans.TryGetValue(key, out var s) && Clock() - s.At < 30_000) return s.Games;
        }
        var list = new List<Entry>();
        foreach (var store in stores)
        {
            try
            {
                list.AddRange(store switch
                {
                    "steam" => ReadSteam(),
                    "epic" => ReadEpic(Path.Combine(ProgramData(), "Epic", "EpicGamesLauncher", "Data", "Manifests")),
                    "riot" => ReadRiot(Path.Combine(ProgramData(), "Riot Games")),
                    "custom" => ReadCustom(custom),
                    _ => [],
                });
            }
            catch (Exception ex) { log.LogDebug("game launcher: {Store} could not be read: {Msg}", store, ex.Message); }
        }
        // most recently played first (only Steam knows), then by name
        var sorted = list.OrderByDescending(e => e.Game.LastPlayed).ThenBy(e => e.Game.Name, StringComparer.OrdinalIgnoreCase).ToList();
        lock (_gate) _scans[key] = (Clock(), sorted);
        return sorted;
    }

    private IEnumerable<Entry> ReadSteam()
    {
        var games = SteamGames is not null ? SteamGames() : steam.View().Games;
        foreach (var g in games ?? [])
        {
            if (!SteamLibrary.IsAppId(g.Id) || g.State != "ready") continue;
            var id = g.Id;
            yield return new(new LauncherGame("steam:" + id, "steam", g.Name, g.LastPlayed, g.Cover), null,
                () => Shell("steam://rungameid/" + id));
        }
    }

    /// <summary>
    /// The Epic Games Launcher's install manifests (*.item, JSON): installed games only, not engines or plug-ins, started
    /// through the launcher's own URL so it signs in and checks for updates as when you click Play.
    /// </summary>
    internal IEnumerable<Entry> ReadEpic(string folder)
    {
        if (!Directory.Exists(folder)) yield break;
        foreach (var file in Directory.EnumerateFiles(folder, "*.item"))
        {
            Entry? entry = null;
            try { entry = EpicEntry(File.ReadAllText(file)); }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException) { }
            if (entry is not null) yield return entry;
        }
    }

    internal Entry? EpicEntry(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var r = doc.RootElement;
        string? S(string k) => r.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        if (r.TryGetProperty("bIsIncompleteInstall", out var inc) && inc.ValueKind == JsonValueKind.True) return null;
        var categories = r.TryGetProperty("AppCategories", out var c) && c.ValueKind == JsonValueKind.Array
            ? c.EnumerateArray().Select(x => x.GetString()).ToList() : [];
        if (!categories.Contains("games")) return null;
        var (name, app, ns, item) = (S("DisplayName"), S("AppName"), S("CatalogNamespace"), S("CatalogItemId"));
        if (string.IsNullOrWhiteSpace(name) || !SafeKey(app) || !SafeKey(ns) || !SafeKey(item)) return null;
        var exe = S("InstallLocation") is { } dir && S("LaunchExecutable") is { } launch ? Path.Combine(dir, launch) : null;
        var url = $"com.epicgames.launcher://apps/{ns}%3A{item}%3A{app}?action=launch&silent=true";
        return new(new LauncherGame("epic:" + app, "epic", name.Trim(), 0, exe is not null), exe, () => Shell(url));
    }

    /// <summary>
    /// Riot games from the Riot Client's metadata (Metadata/&lt;product&gt;.&lt;patchline&gt;/*.product_settings.yaml),
    /// started with RiotClientServices.exe --launch-product, the way the Riot Client's own shortcuts do.
    /// </summary>
    internal IEnumerable<Entry> ReadRiot(string root)
    {
        var meta = Path.Combine(root, "Metadata");
        if (!Directory.Exists(meta)) yield break;
        var client = RiotClient(Path.Combine(root, "RiotClientInstalls.json"));
        if (client is null) yield break;
        foreach (var dir in Directory.EnumerateDirectories(meta))
        {
            var folder = Path.GetFileName(dir);                      // e.g. valorant.live, league_of_legends.live
            var dot = folder.IndexOf('.');
            if (dot <= 0) continue;
            var (product, patchline) = (folder[..dot], folder[(dot + 1)..]);
            // "league_of_legends.live.game_patch" holds a patch of the live game, not a patchline of its own
            if (product == "riot_client" || !SafeKey(product) || !SafeKey(patchline) || patchline.Contains('.')) continue;
            var settings = Path.Combine(dir, folder + ".product_settings.yaml");
            if (!FileExists(settings)) continue;
            string? install = null;
            try { install = YamlValue(File.ReadAllText(settings), "product_install_full_path"); } catch (IOException) { }
            if (install is null || !Directory.Exists(install)) continue;
            var exe = RiotExe(product, install);
            // a test server (PBE) installs next to the live game: its name says which one it is
            var name = patchline == "live" ? RiotName(product) : $"{RiotName(product)} ({patchline.ToUpperInvariant()})";
            yield return new(new LauncherGame($"riot:{product}.{patchline}", "riot", name, 0, true), exe ?? client,
                () => new ProcessStartInfo(client) { UseShellExecute = false, ArgumentList = { "--launch-product=" + product, "--launch-patchline=" + patchline } });
        }
    }

    internal string? RiotClient(string installsJson)
    {
        if (!FileExists(installsJson)) return null;
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(installsJson));
            var path = doc.RootElement.TryGetProperty("rc_default", out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
            return path is not null && path.EndsWith("RiotClientServices.exe", StringComparison.OrdinalIgnoreCase) && FileExists(path) ? path : null;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>One "key: value" line of the Riot Client's flat YAML; quotes are taken off.</summary>
    internal static string? YamlValue(string yaml, string key)
    {
        foreach (var raw in yaml.Split('\n'))
        {
            var line = raw.Trim();
            if (!line.StartsWith(key + ":", StringComparison.Ordinal)) continue;
            var v = line[(key.Length + 1)..].Trim().Trim('"', '\'');
            return v.Length > 0 ? v.Replace('/', Path.DirectorySeparatorChar) : null;
        }
        return null;
    }

    internal static string RiotName(string product) => product switch
    {
        "league_of_legends" => "League of Legends",
        "teamfighttactics" => "Teamfight Tactics",
        "valorant" => "VALORANT",
        "bacon" => "Legends of Runeterra",
        "lion" => "2XKO",
        _ => string.Join(' ', product.Split('_', StringSplitOptions.RemoveEmptyEntries).Select(w => char.ToUpperInvariant(w[0]) + w[1..])),
    };

    /// <summary>The game's own executable, for its icon: the known names first, then any .exe in the install folder.</summary>
    private string? RiotExe(string product, string install)
    {
        string[] known = product switch
        {
            "league_of_legends" => ["LeagueClient.exe", Path.Combine("Game", "League of Legends.exe")],
            "valorant" => [Path.Combine("live", "VALORANT.exe"), "VALORANT.exe"],
            "bacon" => ["LoR.exe"],
            _ => [],
        };
        foreach (var k in known) if (FileExists(Path.Combine(install, k))) return Path.Combine(install, k);
        try { return Directory.EnumerateFiles(install, "*.exe").FirstOrDefault(); } catch { return null; }
    }

    /// <summary>
    /// Games listed by hand: "Name=C:\Games\game.exe" (or only the path). Only executables that exist are offered, and
    /// only the path from the settings is ever started: the phone sends nothing but the entry's number.
    /// </summary>
    internal IEnumerable<Entry> ReadCustom(IReadOnlyList<string> lines)
    {
        for (var i = 0; i < lines.Count && i < 60; i++)
        {
            var line = lines[i].Trim();
            if (line.Length == 0) continue;
            var eq = line.IndexOf('=');
            var (name, path) = eq > 0 ? (line[..eq].Trim(), line[(eq + 1)..].Trim()) : (null, line);
            path = path.Trim('"');
            if (!path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || !Path.IsPathFullyQualified(path) || !FileExists(path)) continue;
            name = string.IsNullOrWhiteSpace(name) ? Path.GetFileNameWithoutExtension(path) : name;
            var exe = path;
            yield return new(new LauncherGame("custom:" + i.ToString(System.Globalization.CultureInfo.InvariantCulture), "custom", name, 0, true), exe,
                () => new ProcessStartInfo(exe) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(exe) ?? "" });
        }
    }

    /// <summary>Store ids go into a URL or a command line: letters, digits and a few separators only.</summary>
    internal static bool SafeKey(string? s) => s is { Length: > 0 and <= 128 } && s.All(ch => char.IsAsciiLetterOrDigit(ch) || ch is '_' or '-' or '.');

    private static ProcessStartInfo Shell(string url) => new(url) { UseShellExecute = true };

    /// <summary>A refused start: a code the phone translates (off, missing, failed).</summary>
    public sealed record LaunchError(string Code, string Error);

    /// <summary>Starts the game <paramref name="id"/> for the asking widget; null when it was started.</summary>
    public LaunchError? Launch(string? deviceId, string? widget, string? id)
    {
        if (PanelWidgets.Find(config.Get(), deviceId, widget, Type) is not { } w || w.Bool("allowLaunch") != true)
            return new("off", "Turn on \"Let the phone start games\" in this Game launcher widget's settings");
        // the list as it is now, for this widget's own stores: an id the phone made up matches nothing
        var entry = Scan(w).FirstOrDefault(e => e.Game.Id == id);
        if (entry?.Start is null) return new("missing", "That game is not installed");
        try
        {
            StartProcess(entry.Start());
            log.LogInformation("game started from the phone: {Id}", entry.Game.Id);
            return null;
        }
        catch (Exception ex)
        {
            log.LogWarning("could not start game {Id}: {Msg}", entry.Game.Id, ex.Message);
            return new("failed", "The game could not be started");
        }
    }

    /// <summary>A game's picture for the asking widget: Steam's cover, otherwise the executable's icon as PNG.</summary>
    public (byte[] Bytes, string Type)? Icon(string? deviceId, string? widget, string? id)
    {
        if (PanelWidgets.Find(config.Get(), deviceId, widget, Type) is not { } w) return null;
        var entry = Scan(w).FirstOrDefault(e => e.Game.Id == id);
        if (entry is null) return null;
        if (entry.Game.Store == "steam")
        {
            if (steam.CoverPath(id![6..]) is not { } cover) return null;
            var bytes = File.ReadAllBytes(cover);
            return bytes.Length > SteamLibrary.MaxCoverBytes ? null
                : (bytes, cover.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ? "image/png" : "image/jpeg");
        }
        if (entry.Exe is null) return null;
        lock (_gate) if (_icons.TryGetValue(entry.Exe, out var hit)) return hit is null ? null : (hit, "image/png");
        var png = ExeIcon(entry.Exe);
        lock (_gate) _icons[entry.Exe] = png;
        return png is null ? null : (png, "image/png");
    }

    private static byte[]? ExeIcon(string exe)
    {
#if WINDOWS
        try
        {
            using var ico = System.Drawing.Icon.ExtractAssociatedIcon(exe);
            if (ico is null) return null;
            using var bmp = ico.ToBitmap();
            using var ms = new MemoryStream();
            bmp.Save(ms, ImageFormat.Png);
            return ms.ToArray();
        }
        catch { return null; }
#else
        return null;
#endif
    }
}
