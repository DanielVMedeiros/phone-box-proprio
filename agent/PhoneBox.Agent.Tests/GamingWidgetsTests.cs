using System.Diagnostics;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using PhoneBox.Agent;
using Xunit;

/// <summary>This fork's gaming widgets: Game launcher, Game mode, Connection quality and Game performance.</summary>
public sealed class GamingWidgetsTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "phonebox-gaming-" + Guid.NewGuid().ToString("N"));
    private readonly List<ProcessStartInfo> _started = [];

    public GamingWidgetsTests() => Directory.CreateDirectory(_dir);
    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    /// <summary>A config with one widget of <paramref name="type"/> on an enabled page "p", id "w".</summary>
    private ConfigStore Config(string type, object options)
    {
        var path = Path.Combine(_dir, "config-" + Guid.NewGuid().ToString("N") + ".json");
        var json = JsonSerializer.Serialize(new
        {
            pages = new[] { new { id = "p", title = "P", enabled = true, widgets = new[] { new { id = "w", type, x = 0, y = 0, w = 6, h = 4, options } } } },
        });
        File.WriteAllText(path, json);
        return new ConfigStore(path);
    }

    private static WidgetConfig Widget(object options) => new()
    {
        Type = "x", Options = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(JsonSerializer.Serialize(options)),
    };

    private string Exe(string name)
    {
        var path = Path.Combine(_dir, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, [0x4d, 0x5a]);
        return path;
    }

    // ------------------------------------------------------------------ Game launcher

    private GameLibrary Launcher(ConfigStore cfg, IReadOnlyList<SteamGame>? steam = null) =>
        new(cfg, new SteamLibrary(cfg, NullLogger<SteamLibrary>.Instance) { FindRoot = () => null }, NullLogger<GameLibrary>.Instance)
        {
            ProgramData = () => _dir, StartProcess = _started.Add, SteamGames = () => steam ?? [],
        };

    [Fact]
    public void EpicManifestsGiveInstalledGamesOnly()
    {
        var lib = Launcher(Config(GameLibrary.Type, new { }));
        var game = lib.EpicEntry("""{"DisplayName":"Rocket League","AppName":"Sugar","CatalogNamespace":"9773aa1aa54f4f7b80e44bef04986cea","CatalogItemId":"530145df28a24424923f5828cc9031a1","AppCategories":["public","games","applications"],"InstallLocation":"C:\\Games\\rocketleague","LaunchExecutable":"Binaries\\Win64\\RocketLeague.exe"}""");
        Assert.NotNull(game);
        Assert.Equal("epic:Sugar", game!.Game.Id);
        Assert.Equal("Rocket League", game.Game.Name);
        Assert.Equal("com.epicgames.launcher://apps/9773aa1aa54f4f7b80e44bef04986cea%3A530145df28a24424923f5828cc9031a1%3ASugar?action=launch&silent=true",
            game.Start!().FileName);
        // an engine or a plug-in, a half-finished install and an id that would break the URL are left out
        Assert.Null(lib.EpicEntry("""{"DisplayName":"Unreal Engine","AppName":"UE_5","CatalogNamespace":"ue","CatalogItemId":"x","AppCategories":["engines"]}"""));
        Assert.Null(lib.EpicEntry("""{"DisplayName":"G","AppName":"G","CatalogNamespace":"n","CatalogItemId":"i","AppCategories":["games"],"bIsIncompleteInstall":true}"""));
        Assert.Null(lib.EpicEntry("""{"DisplayName":"G","AppName":"G?x=1&y","CatalogNamespace":"n","CatalogItemId":"i","AppCategories":["games"]}"""));
    }

    [Fact]
    public void RiotGamesComeFromTheClientMetadata()
    {
        var root = Path.Combine(_dir, "Riot Games");
        var client = Exe(Path.Combine("Riot Games", "Riot Client", "RiotClientServices.exe"));
        File.WriteAllText(Path.Combine(root, "RiotClientInstalls.json"), JsonSerializer.Serialize(new { rc_default = client }));
        var install = Path.Combine(_dir, "VALORANT");
        Exe(Path.Combine("VALORANT", "live", "VALORANT.exe"));
        var meta = Path.Combine(root, "Metadata", "valorant.live");
        Directory.CreateDirectory(meta);
        File.WriteAllText(Path.Combine(meta, "valorant.live.product_settings.yaml"),
            $"product_install_full_path: \"{install.Replace('\\', '/')}\"\nproduct_install_root: \"C:/Riot Games\"\n");
        Directory.CreateDirectory(Path.Combine(root, "Metadata", "riot_client.live")); // the client itself is no game

        var games = Launcher(Config(GameLibrary.Type, new { })).ReadRiot(root).ToList();
        var valorant = Assert.Single(games);
        Assert.Equal("riot:valorant.live", valorant.Game.Id);
        Assert.Equal("VALORANT", valorant.Game.Name);
        var psi = valorant.Start!();
        Assert.Equal(client, psi.FileName);
        Assert.Equal(["--launch-product=valorant", "--launch-patchline=live"], psi.ArgumentList);
    }

    [Fact]
    public void CustomGamesNeedAnExistingExecutable()
    {
        var exe = Exe(Path.Combine("Games", "Celeste.exe"));
        var games = Launcher(Config(GameLibrary.Type, new { })).ReadCustom(["Celeste=" + exe, "Missing=C:\\nope\\game.exe", "notepad", exe]).ToList();
        Assert.Equal(["Celeste", "Celeste"], games.Select(g => g.Game.Name));
        Assert.Equal(["custom:0", "custom:3"], games.Select(g => g.Game.Id));
    }

    [Fact]
    public void StartingAGameIsOffUntilTheWidgetAllowsIt()
    {
        var exe = Exe("Hades.exe");
        var steam = new[] { new SteamGame("440", "Team Fortress 2", 1_700_000_000, 10, "ready", null, true) };
        var off = Launcher(Config(GameLibrary.Type, new { stores = new[] { "steam", "custom" }, custom = new[] { "Hades=" + exe } }), steam);
        Assert.Equal("off", off.Launch(null, "p/w", "custom:0")?.Code);
        Assert.Empty(_started);

        var on = Launcher(Config(GameLibrary.Type, new { allowLaunch = true, stores = new[] { "steam", "custom" }, custom = new[] { "Hades=" + exe } }), steam);
        var view = on.View(null, "p/w");
        Assert.Equal(["steam:440", "custom:0"], view.Games.Select(g => g.Id)); // the played Steam game first
        Assert.Null(on.Launch(null, "p/w", "custom:0"));
        Assert.Equal(exe, _started.Single().FileName);
        Assert.Null(on.Launch(null, "p/w", "steam:440"));
        Assert.Equal("steam://rungameid/440", _started[^1].FileName);
        // an id the phone made up, another widget, or a store this widget does not show starts nothing
        Assert.Equal("missing", on.Launch(null, "p/w", "custom:7")?.Code);
        Assert.Equal("off", on.Launch(null, "p/other", "custom:0")?.Code);
        Assert.Equal(2, _started.Count);
    }

    [Fact]
    public void RiotNamesAreReadableAndATestServerSaysSo()
    {
        var root = Path.Combine(_dir, "Riot Games");
        var client = Exe(Path.Combine("Riot Games", "Riot Client", "RiotClientServices.exe"));
        // the Riot Client writes forward slashes, as on a real install
        File.WriteAllText(Path.Combine(root, "RiotClientInstalls.json"), JsonSerializer.Serialize(new { rc_default = client.Replace('\\', '/') }));
        foreach (var folder in new[] { "teamfighttactics.live", "league_of_legends.pbe", "league_of_legends.live.game_patch" })
        {
            var install = Path.Combine(_dir, folder);
            Directory.CreateDirectory(install);
            var meta = Path.Combine(root, "Metadata", folder);
            Directory.CreateDirectory(meta);
            File.WriteAllText(Path.Combine(meta, folder + ".product_settings.yaml"), $"product_install_full_path: \"{install.Replace('\\', '/')}\"\n");
        }
        // the real Riot Client folders: a game patch folder ("live.game_patch") is no patchline of its own
        var names = Launcher(Config(GameLibrary.Type, new { })).ReadRiot(root).Select(g => g.Game.Name).OrderBy(n => n).ToList();
        Assert.Equal(["League of Legends (PBE)", "Teamfight Tactics"], names);
    }

    [Fact]
    public void RiotYamlValuesLoseTheirQuotes() =>
        Assert.Equal(Path.Combine("C:", "Riot Games", "VALORANT"), GameLibrary.YamlValue("a: 1\nproduct_install_full_path: \"C:/Riot Games/VALORANT\"\n", "product_install_full_path"));

    // ------------------------------------------------------------------ Game mode

    private sealed class FakeSystem
    {
        public readonly List<string> Closed = [];
        public string Active = GameMode.PlanIds["balanced"];
        public IReadOnlyList<DeckItem> Plans() =>
        [
            new(GameMode.PlanIds["balanced"], "Balanced", "power-plan", Active == GameMode.PlanIds["balanced"] ? "Active" : "Available"),
            new(GameMode.PlanIds["high"], "High performance", "power-plan", Active == GameMode.PlanIds["high"] ? "Active" : "Available"),
        ];
    }

    private GameMode Mode(ConfigStore cfg, FakeSystem sys) => new(cfg, null!, null!, NullLogger<GameMode>.Instance)
    {
        StartProcess = _started.Add,
        Plans = sys.Plans,
        SetPlan = id => { sys.Active = id; return Task.FromResult(true); },
        CloseApp = (name, _) =>
        {
            sys.Closed.Add(name);
            return name == "notrunning" ? (0, null, null) : (1, Exe(name + ".exe"), null);
        },
    };

    [Fact]
    public async Task GameModeClosesTheAppsAndPutsEverythingBack()
    {
        var sys = new FakeSystem();
        var mode = Mode(Config(GameMode.Type, new { allowControl = true, powerPlan = "high", apps = new[] { "Docker Desktop.exe", "ollama", "notrunning", "..\\evil" } }), sys);

        var on = await mode.Switch(null, "p/w", true, CancellationToken.None);
        Assert.True(on.On);
        Assert.Equal(["Docker Desktop", "ollama", "notrunning"], sys.Closed); // ".exe" off, a path refused
        Assert.Equal(["Docker Desktop", "ollama"], on.Closed);
        Assert.Equal("High performance", on.Plan);
        Assert.Equal(GameMode.PlanIds["high"], sys.Active);

        var off = await mode.Switch(null, "p/w", false, CancellationToken.None);
        Assert.False(off.On);
        Assert.Equal(GameMode.PlanIds["balanced"], sys.Active);
        Assert.Equal(2, _started.Count); // the two closed apps started again
    }

    [Fact]
    public async Task GameModeIsRefusedWithoutTheWidgetsPermission()
    {
        var sys = new FakeSystem();
        var mode = Mode(Config(GameMode.Type, new { powerPlan = "high", apps = new[] { "ollama" } }), sys);
        var r = await mode.Switch(null, "p/w", true, CancellationToken.None);
        Assert.Equal("off", r.Error);
        Assert.False(r.On);
        Assert.Empty(sys.Closed);
        Assert.Equal(GameMode.PlanIds["balanced"], sys.Active);
        Assert.False((await mode.Switch(null, "p/missing", true, CancellationToken.None)).Found);
    }

    [Fact]
    public async Task WithoutRestoreTheAppsStayClosed()
    {
        var sys = new FakeSystem();
        var mode = Mode(Config(GameMode.Type, new { allowControl = true, restore = false, powerPlan = "high", apps = new[] { "ollama" } }), sys);
        await mode.Switch(null, "p/w", true, CancellationToken.None);
        await mode.Switch(null, "p/w", false, CancellationToken.None);
        Assert.Empty(_started);
        Assert.Equal(GameMode.PlanIds["high"], sys.Active);
    }

    // ------------------------------------------------------------------ Connection quality

    [Fact]
    public void PingHostsAreReadFromTheWidgetAndChecked()
    {
        var hosts = HostPinger.HostsOf(Widget(new { hosts = new[] { "Cloudflare=1.1.1.1", "game.example.com", "bad host", "-x", "Again=1.1.1.1", "v6=2606:4700::1111" } }));
        Assert.Equal([("Cloudflare", "1.1.1.1"), ("game.example.com", "game.example.com"), ("v6", "2606:4700::1111")], hosts);
        Assert.Equal(2, HostPinger.HostsOf(Widget(new { })).Count); // the defaults
    }

    [Fact]
    public void PingFiguresCountLossAndJitter()
    {
        var s = HostPinger.Stats("A", "a", [10, 20, null, 30, null]);
        Assert.Equal(30, s.Ms is null ? 30 : s.Ms); // the last sample is a loss
        Assert.Null(s.Ms);
        Assert.Equal(20, s.Avg);
        Assert.Equal(10, s.Min);
        Assert.Equal(30, s.Max);
        Assert.Equal(10, s.Jitter);
        Assert.Equal(40, s.Loss);
    }

    [Fact]
    public void OnlyHostsAPhoneAskedAboutArePinged()
    {
        var now = 0L;
        var pinger = new HostPinger(Config(HostPinger.Type, new { hosts = new[] { "1.1.1.1" } }), NullLogger<HostPinger>.Instance) { Clock = () => now };
        pinger.Record("1.1.1.1", 12); // nobody asked yet: not kept
        Assert.Equal(0, pinger.View(null, "p/w").Hosts.Single().Samples);
        pinger.Record("1.1.1.1", 12);
        Assert.Equal(12, pinger.View(null, "p/w").Hosts.Single().Ms);
        Assert.False(pinger.View(null, "p/other").Found);
    }

    // ------------------------------------------------------------------ Game performance

    [Fact]
    public void PresentMonCsvIsReadInBothVersions()
    {
        var v2 = FrameMonitor.Header("Application,ProcessID,SwapChainAddress,PresentRuntime,SyncInterval,PresentFlags,AllowsTearing,PresentMode,CPUStartTime,FrameTime,CPUBusy");
        Assert.NotNull(v2);
        Assert.Equal(("Game", 4242, 6.94), FrameMonitor.Row(v2!, "Game.exe,4242,0x1,DXGI,0,0,1,Hardware: Independent Flip,1234.5,6.94,5.1"));
        var v1 = FrameMonitor.Header("Application,ProcessID,SwapChainAddress,Runtime,SyncInterval,PresentFlags,Dropped,TimeInSeconds,msInPresentAPI,msBetweenPresents");
        Assert.Equal(("dwm", 1, 16.67), FrameMonitor.Row(v1!, "dwm.exe,1,0x2,DXGI,1,0,0,12.3,0.1,16.67"));
        Assert.Null(FrameMonitor.Header("error: access denied"));
        Assert.Null(FrameMonitor.Row(v2!, "Game.exe,x,0x1"));
    }

    [Fact]
    public void FrameFiguresGiveFpsAndTheOnePercentLow()
    {
        var second = Enumerable.Repeat(10.0, 100).ToList();              // 100 FPS
        var window = second.Concat(Enumerable.Repeat(40.0, 2)).ToList(); // two stutters
        var (fps, low, ms) = FrameMonitor.Figures(second, window);
        Assert.Equal(100, fps);
        Assert.Equal(25, low); // the slowest 1% (one frame of 40 ms)
        Assert.Equal(10, ms);
        Assert.Equal((null, null, null), FrameMonitor.Figures([], []));
    }

    [Fact]
    public void TheForegroundGameIsShownBeforeABusierOne()
    {
        var now = 1_000_000L;
        var frames = new FrameMonitor(Config(FrameMonitor.Type, new { }), NullLogger<FrameMonitor>.Instance) { Clock = () => now, ForegroundPid = () => 7 };
        for (var i = 0; i < 60; i++) { frames.Add("Browser", 5, 8); frames.Add("Game", 7, 16); }
        var view = frames.View(null, "p/w");
        Assert.Equal("Game", view.Game);
        Assert.Equal(62, view.Fps); // 1000 / 16 ms = 62.5, rounded to even
    }
}
