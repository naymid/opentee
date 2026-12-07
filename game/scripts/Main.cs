using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using OpenTee.Input;
using OpenTee.Physics;

namespace OpenTee.Game;

/// <summary>
/// Driving range: wires launch monitor input → physics → ball playback, cameras and HUD.
/// Command line (after "--"): --benchmark [low|medium|high|ultra] [--seconds N] runs the scripted
/// benchmark and writes a report; --screenshot PATH saves one frame after the scene settles.
/// </summary>
public partial class Main : Node3D
{
    private GameSettings _settings = null!;
    private GolfWorld _world = null!;
    private BallView _ball = null!;
    private CameraRig _cam = null!;
    private Hud _hud = null!;
    private InputHub? _hub;
    private ShotSimulator _sim = null!;
    private readonly List<ShotRecord> _shots = new();
    private ShotRecord? _current;
    private bool _carryShown;
    private readonly Queue<ShotData> _pending = new();
    private int _shotNumber;
    private double _connRefresh;
    private bool _flightRelayWasConnected;
    private readonly Dictionary<string, DateTime> _deviceSeen = new();
    private Benchmark? _bench;
    private AutoPick? _autoPick;

    /// <summary>Features switched off with --disable a,b,c (for profiling): trees, shadows, grass, ssao, glow, fog, terrain, hud.</summary>
    public static HashSet<string> Disabled { get; } = new();

    public override void _Ready()
    {
        _settings = GameSettings.Load();
        var user = OS.GetCmdlineUserArgs();
        int di = Array.IndexOf(user, "--disable");
        if (di >= 0 && di + 1 < user.Length) foreach (var d in user[di + 1].Split(',')) Disabled.Add(d.Trim().ToLowerInvariant());
        int bi = Array.IndexOf(user, "--benchmark");
        if (bi >= 0)
        {
            var preset = _settings.Preset;
            if (bi + 1 < user.Length && Enum.TryParse<QualityPreset>(user[bi + 1], true, out var p)) preset = p;
            if (Graphics.NeedsRestart(preset) && !OS.GetCmdlineArgs().Contains("--rendering-method"))
            {
                Graphics.RestartInto(GetTree(), preset);
                return;
            }
            _settings = new GameSettings { Preset = preset, PresetChosen = true, ShowFps = true };
            double seconds = 75;
            int si = Array.IndexOf(user, "--seconds");
            if (si >= 0 && si + 1 < user.Length) double.TryParse(user[si + 1], System.Globalization.CultureInfo.InvariantCulture, out seconds);
            _bench = new Benchmark(this, preset, seconds);
        }
        else if (Array.IndexOf(user, "--preset") is int pi && pi >= 0 && pi + 1 < user.Length && Enum.TryParse<QualityPreset>(user[pi + 1], true, out var forced))
        {
            // Session-only preset for screenshots and tests; the saved settings are not touched.
            if (Graphics.NeedsRestart(forced) && !OS.GetCmdlineArgs().Contains("--rendering-method"))
            {
                Graphics.RestartInto(GetTree(), forced);
                return;
            }
            _settings = new GameSettings { Preset = forced, PresetChosen = true, Imperial = _settings.Imperial, Camera = _settings.Camera, LastRound = _settings.LastRound };
        }
        else if (Graphics.NeedsRestart(_settings.Preset) && _settings.PresetChosen && !OS.GetCmdlineArgs().Contains("--rendering-method"))
        {
            Graphics.RestartInto(GetTree(), _settings.Preset);
            return;
        }

        ParseCourseArgs(user);
        _sim = new ShotSimulator();
        if (CourseId == null || !BuildCourseWorld())
        {
            var range = new RangeWorld { Name = "Range" };
            AddChild(range);
            range.Build();
            _world = range;
        }

        _ball = new BallView { Name = "BallView" };
        AddChild(_ball);
        _ball.GroundHeight = _world.Ground.HeightAt;
        _ball.Finished += OnBallFinished;

        _cam = new CameraRig { Name = "CameraRig", Ball = _ball, TeePosition = TeeBallPosition(), GroundHeight = _world.Ground.HeightAt };
        AddChild(_cam);
        _ball.ViewCamera = _cam.Camera;
        _ball.PlaceOnTee(TeeBallPosition());

        _hud = new Hud { Name = "Hud" };
        AddChild(_hud);
        _hud.Units.Imperial = _settings.Imperial;
        WireHud();
        _hud.SetClub(_settings.Club);
        if (_settings.Camera != CameraMode.Free) _cam.Mode = _settings.Camera;
        int ci = Array.IndexOf(user, "--camera");
        if (ci >= 0 && ci + 1 < user.Length && Enum.TryParse<CameraMode>(user[ci + 1], true, out var cm)) _cam.Mode = cm; // session only, for tests
        _hud.SetCameraMode(_cam.Mode);
        if (_course != null) StartRound();
        else InitPractice(user);
        Graphics.OnCourse = _course != null;

        Graphics.Apply(_settings.Preset, GetViewport(), _world, _settings.RenderScale);
        int scaleArg = Array.IndexOf(user, "--scale");
        if (scaleArg >= 0 && scaleArg + 1 < user.Length && float.TryParse(user[scaleArg + 1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float sc))
            GetViewport().Scaling3DScale = Mathf.Clamp(sc, 0.25f, 2f);
        _hud.SyncSettings(_settings, Graphics.AdapterSummary());
        ApplyDebugDisables();

        if (_bench == null)
        {
            StartInput();
            if (!_settings.PresetChosen) _autoPick = new AutoPick();
        }
        else
        {
            _hud.Toast($"Benchmark: {_bench.Preset}", 3);
            _bench.Start();
        }
        RefreshConnections();
        ApplyDebugView(user);
        bool scripted = _bench != null || user.Contains("--view") || user.Contains("--autoplay") || user.Contains("--range") || user.Contains("--course") || user.Contains("--practice");
        if (!_menuShown && !scripted) _hud.ShowMenu(canResume: false);
        // --setup [COURSE]: opens the round setup screen (for screenshots).
        int su = Array.IndexOf(user, "--setup");
        if (su >= 0 && !_menuShown)
        {
            _hud.ShowMenu(canResume: false);
            string? id = su + 1 < user.Length && !user[su + 1].StartsWith("--", StringComparison.Ordinal) ? user[su + 1] : _hud.MenuSelectedCourse;
            if (id != null) _hud.OpenSetup(id, Setup ?? _settings.LastRound, Tees);
        }
        _menuShown = true;
        GD.Print($"OpenTee {(_course != null ? _course.Info.Name : "range")} ready. {Graphics.AdapterSummary()}, preset {_settings.Preset}");
    }

    private void ApplyDebugDisables()
    {
        if (Disabled.Count == 0) return;
        var env = _world.WorldEnv.Environment;
        foreach (var n in _world.GetChildren())
        {
            if (n is MultiMeshInstance3D mm && Disabled.Contains("trees") && mm.Name != "Grass") mm.Visible = false;
            if (n is MultiMeshInstance3D g && Disabled.Contains("grass") && g.Name == "Grass") g.Visible = false;
            if (n is MeshInstance3D t && Disabled.Contains("terrain") && t.Name == "Terrain") t.Visible = false;
        }
        if (Disabled.Contains("shadows")) _world.Sun.ShadowEnabled = false;
        if (Disabled.Contains("ssao")) env.SsaoEnabled = false;
        if (Disabled.Contains("glow")) env.GlowEnabled = false;
        if (Disabled.Contains("fog")) env.FogEnabled = false;
        if (Disabled.Contains("gi")) env.SdfgiEnabled = false;
        if (Disabled.Contains("volfog")) env.VolumetricFogEnabled = false;
        if (Disabled.Contains("hud")) _hud.Visible = false;
        if (Disabled.Contains("sky"))
        {
            env.BackgroundMode = Godot.Environment.BGMode.Color;
            env.BackgroundColor = new Color(0.5f, 0.65f, 0.85f);
            env.AmbientLightSource = Godot.Environment.AmbientSource.Color;
            env.AmbientLightColor = new Color(0.5f, 0.55f, 0.6f);
            env.ReflectedLightSource = Godot.Environment.ReflectionSource.Disabled;
        }
        if (Disabled.Contains("upscale")) GetViewport().Scaling3DMode = Viewport.Scaling3DModeEnum.Bilinear;
    }

    /// <summary>
    /// Debug views for screenshots: --view x,y,z,tx,ty,tz puts the free camera at a physics-frame point
    /// (course: x north, y height, z east) looking at another; --snap-at SECONDS PATH saves a frame and quits.
    /// </summary>
    private void ApplyDebugView(string[] user)
    {
        int vi = Array.IndexOf(user, "--view");
        if (vi >= 0 && vi + 1 < user.Length)
        {
            var f = user[vi + 1].Split(',').Select(v => float.Parse(v, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
            if (f.Length == 6)
            {
                var from = Coords.ToGodot(new Vec3(f[0], f[1], f[2]));
                var to = Coords.ToGodot(new Vec3(f[3], f[4], f[5]));
                _cam.Camera.LookAtFromPosition(from, to, Vector3.Up);
                _cam.EnterFree();
            }
        }
        // --shot SECONDS mph,vla,hla,spin,axis fires one shot from the simulator, for screenshots.
        int hi = Array.IndexOf(user, "--shot");
        if (hi >= 0 && hi + 2 < user.Length && double.TryParse(user[hi + 1], System.Globalization.CultureInfo.InvariantCulture, out double ht))
        {
            var v = user[hi + 2].Split(',').Select(x => double.Parse(x, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
            GetTree().CreateTimer(ht).Timeout += () =>
            {
                if (!IsInstanceValid(this) || !IsInsideTree()) return;
                QueueShot(new ShotData
                {
                    Source = InputSource.Simulator,
                    BallSpeedMps = v[0] * OpenTee.Input.Units.MphToMps, VerticalLaunchDeg = v[1], HorizontalLaunchDeg = v[2],
                    TotalSpinRpm = v[3], SpinAxisDeg = v[4],
                });
            };
        }
        int si = Array.IndexOf(user, "--snap-at");
        if (si >= 0 && si + 2 < user.Length && double.TryParse(user[si + 1], System.Globalization.CultureInfo.InvariantCulture, out double t))
        {
            string path = user[si + 2];
            GetTree().CreateTimer(t).Timeout += () =>
            {
                if (!IsInstanceValid(this) || !IsInsideTree()) return; // the scene was reloaded meanwhile
                SaveScreenshot(path);
                GetTree().Quit();
            };
        }
    }

    private static Vector3 TeeBallPosition() => new(0, 0.0365f, 0);

    // ---------------------------------------------------------------- input hub

    private void StartInput()
    {
        _hub?.Dispose();
        _hub = new InputHub(new InputSettings
        {
            E6Enabled = _settings.E6Enabled,
            OpenConnectAllowNetwork = _settings.AllowNetwork,
        });
        try { _hub.Start(); }
        catch (Exception e) { _hud.Toast($"Input error: {e.Message}", 8); }
        _hub.SetPlayer(_settings.RightHanded, _settings.Club);
    }

    private void DrainInput()
    {
        if (_hub == null) return;
        while (_hub.TryDequeue(out var ev))
        {
            switch (ev)
            {
                case ShotEvent s:
                    _pending.Enqueue(s.Shot);
                    break;
                case StatusEvent st:
                    if (st.Status.Connected && !_deviceSeen.ContainsKey(st.Status.DeviceId))
                        _hud.Toast($"{(string.IsNullOrEmpty(st.Status.DeviceId) ? st.Status.Source.ToString() : st.Status.DeviceId)} connected");
                    _deviceSeen[st.Status.DeviceId] = DateTime.UtcNow;
                    break;
                case LogEvent l:
                    GD.Print($"[input] {l.Message}");
                    if (l.Message.StartsWith("Rejected", StringComparison.Ordinal) || l.Message.Contains("in use", StringComparison.Ordinal))
                        _hud.Toast(l.Message, 6);
                    break;
            }
        }
    }

    private void RefreshConnections()
    {
        var items = new List<(string, string, bool, bool)>();
        if (_hub == null)
        {
            items.Add(("Inputs", _bench != null ? "off during benchmark" : "starting", false, false));
            _hud.SetConnections(items);
            return;
        }
        foreach (var l in _hub.Listeners)
        {
            string name = l switch
            {
                OpenConnectListener => "Open Connect",
                E6Listener => "Garmin E6",
                OpenGolfSimListener => "OpenGolfSim",
                _ => l.GetType().Name,
            };
            bool connected = l.ClientCount > 0;
            string detail = l.Error ?? (connected ? $"connected · :{l.Port}" : $"listening · :{l.Port}");
            items.Add((name, detail, connected, l.Error == null));
        }
        if (!_settings.E6Enabled) items.Add(("Garmin E6", "off (Settings)", false, false));
        items.Add(("Flight Relay", _hub.FlightRelayConnected ? "connected" : "not running", _hub.FlightRelayConnected, _hub.Settings.FlightRelayEnabled));
        if (_hub.FlightRelayConnected && !_flightRelayWasConnected) _hud.Toast("Flight Relay connected");
        _flightRelayWasConnected = _hub.FlightRelayConnected;
        _hud.SetConnections(items);
    }

    // ---------------------------------------------------------------- shots

    private void HandleShot(ShotData shot)
    {
        if (!shot.IsPlausible(out string reason))
        {
            _hud.Toast($"Shot ignored: {reason}", 5);
            return;
        }
        if (InCourse) { HandleCourseShot(shot); return; }
        var launch = shot.ToLaunchData();
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var result = _sim.Simulate(launch, _world.Ground, Coords.ToPhysics(TeeBallPosition()));
        double simMs = sw.Elapsed.TotalMilliseconds;
        var rec = new ShotRecord(++_shotNumber, _settings.Club, shot, result, DateTime.Now);
        _shots.Add(rec);
        if (_bench == null) ShotLog.Append(rec);
        PlayRecord(rec, 1.0);
        PracticeShot(rec);
        _hud.SetShots(_shots, _settings.Club);
        const double yd = 0.9144;
        GD.Print($"Shot {rec.Number} via {shot.Source} {shot.DeviceId}: {shot.BallSpeedMps / 0.44704:0.0} mph, {shot.VerticalLaunchDeg:0.0}° up, {shot.TotalSpinRpm:0} rpm, axis {shot.SpinAxisDeg:0.0} → carry {result.Carry / yd:0.0} yd, total {result.Total / yd:0.0} yd, side {result.TotalSide / yd:0.0} yd (sim {simMs:0.0} ms)");
    }

    private void PlayRecord(ShotRecord rec, double speed)
    {
        _current = rec;
        _carryShown = false;
        _ball.Play(rec.Result, TracerColor(rec), speed);
        _cam.OnShotStarted();
        _hud.ShowLaunch(rec.Data);
        _hud.TagShot(rec.Player);
    }

    private static Color TracerColor(ShotRecord r) => r.Data.Source == InputSource.Simulator ? new Color(1.0f, 0.42f, 0.05f) : new Color(0.95f, 0.12f, 0.08f);

    private void OnBallFinished()
    {
        if (_current != null) _hud.ShowResult(_current);
        if (InCourse) OnCourseBallFinished();
        else OnPracticeBallFinished();
        if (Array.IndexOf(OS.GetCmdlineUserArgs(), "--snap-after-shot") >= 0)
            GetTree().CreateTimer(1.0).Timeout += () => SaveScreenshot("user://screenshots/last_shot.png");
    }

    private bool ReadyForShot => InCourse ? !CourseBusy : !_ball.Playing || _ball.PlayTime > 1.0;

    // ---------------------------------------------------------------- HUD wiring

    /// <summary>Switches the shot camera and remembers it for next time.</summary>
    private void SetCamera(CameraMode m)
    {
        _cam.Mode = m;
        if (!_ball.Playing) _cam.ResetToTee();
        _settings.Camera = m;
        _settings.Save();
        _hud.SetCameraMode(m);
        _hud.SyncSettings(_settings, Graphics.AdapterSummary());
    }

    private void WireHud()
    {
        _hud.ClubChanged += code =>
        {
            _settings.Club = code;
            _settings.Save();
            _hub?.SetPlayer(_settings.RightHanded, code);
            _hud.SetClub(code);
            _hud.SetShots(_shots, code);
            if (InCourse && !CourseBusy) PlaceBallForShot(reaim: false);
        };
        _hud.SimulatorShot += s => _pending.Enqueue(s);
        _hud.ReplayRequested += i => { if (i >= 0 && i < _shots.Count) PlayRecord(_shots[i], 1.0); };
        _hud.PresetRequested += p =>
        {
            _settings.Preset = p;
            _settings.PresetChosen = true;
            _settings.RenderScale = 0;
            _settings.Save();
            if (Graphics.NeedsRestart(p)) { _hud.Toast("Restarting with the new renderer…"); Graphics.RestartInto(GetTree(), p); return; }
            Graphics.Apply(p, GetViewport(), _world, 0);
            _hud.SyncSettings(_settings, Graphics.AdapterSummary());
            _hud.Toast($"Graphics: {p}");
        };
        _hud.RenderScaleChanged += v =>
        {
            _settings.RenderScale = v;
            _settings.Save();
            GetViewport().Scaling3DScale = v;
        };
        _hud.UnitsToggled += () =>
        {
            _settings.Imperial = !_settings.Imperial;
            _settings.Save();
            _hud.Units.Imperial = _settings.Imperial;
            _hud.SetShots(_shots, _settings.Club);
            if (_current != null) { _hud.ShowLaunch(_current.Data); if (!_ball.Playing) _hud.ShowResult(_current); }
            _hud.SyncSettings(_settings, Graphics.AdapterSummary());
        };
        _hud.FpsToggled += on => { _settings.ShowFps = on; _settings.Save(); };
        _hud.CameraRequested += m => SetCamera(m);
        _hud.E6Toggled += on => { _settings.E6Enabled = on; _settings.Save(); StartInput(); RefreshConnections(); };
        _hud.NetworkToggled += on => { _settings.AllowNetwork = on; _settings.Save(); StartInput(); RefreshConnections(); };
        _hud.MenuResume += () => _hud.HideMenu();
        _hud.MenuQuit += () => GetTree().Quit();
        _hud.MenuRange += () =>
        {
            if (!InCourse) { StopPractice(); _hud.HideMenu(); return; }
            Practice = null;
            CourseId = null;
            GetTree().ReloadCurrentScene();
        };
        _hud.MenuPractice += kind =>
        {
            if (!InCourse) { _hud.HideMenu(); StartPractice(kind); return; }
            Practice = kind;
            CourseId = null;
            GetTree().ReloadCurrentScene();
        };
        _hud.MenuPlay += (id, tees, hole) =>
        {
            CourseId = id;
            Tees = tees;
            StartHole = hole;
            Setup = null; // "Tee off" is always a solo stroke-play round
            GetTree().ReloadCurrentScene();
        };
        _hud.MenuSetup += (id, tees) => _hud.OpenSetup(id, _settings.LastRound, tees);
        _hud.SetupStart += (id, setup) =>
        {
            _settings.LastRound = setup;
            _settings.Save();
            CourseId = id;
            Setup = setup;
            Tees = Enum.TryParse<TeeSet>(setup.Players[0].Tees, true, out var t) ? t : TeeSet.Back;
            StartHole = 1;
            GetTree().ReloadCurrentScene();
        };
        _hud.ClearSession += () => { _shots.Clear(); _ball.ClearMarkers(); _hud.SetShots(_shots, _settings.Club); };
    }

    public override void _UnhandledInput(Godot.InputEvent e)
    {
        if (e is not InputEventKey { Pressed: true } k) return;
        if (_hud.MenuOpen && k.Keycode != Key.Escape) return;
        if (InCourse && CourseKey(k)) { GetViewport().SetInputAsHandled(); return; }
        if (!InCourse && PracticeKey(k)) { GetViewport().SetInputAsHandled(); return; }
        if (k.Echo) return;
        switch (k.Keycode)
        {
            case Key.Space:
                _hud.FireSimulator();
                break;
            case Key.R:
                if (_current != null) PlayRecord(_current, k.ShiftPressed ? 0.35 : 1.0);
                break;
            case Key.C:
                SetCamera(_cam.Mode switch
                {
                    CameraMode.Auto => CameraMode.Follow,
                    CameraMode.Follow => CameraMode.Tee,
                    CameraMode.Tee => CameraMode.Landing,
                    _ => CameraMode.Auto,
                });
                break;
            case Key.F:
                if (_cam.Mode == CameraMode.Free) { _cam.Mode = CameraMode.Auto; _cam.ResetToTee(); }
                else _cam.EnterFree();
                _hud.SetCameraMode(_cam.Mode);
                break;
            case Key.Tab:
                _hud.ToggleSimulator();
                break;
            case Key.G:
                _hud.ToggleSettings();
                break;
            case Key.Escape:
                if (_hud.SettingsOpen) _hud.CloseSettings();
                else if (_hud.SetupOpen) _hud.CloseSetup();
                else if (_hud.MenuOpen) _hud.HideMenu();
                else _hud.ShowMenu(canResume: true);
                break;
            case Key.H:
                _hudHidden = !_hudHidden;
                _hud.Visible = !_hudHidden;
                break;
            case Key.F11:
                var mode = DisplayServer.WindowGetMode();
                DisplayServer.WindowSetMode(mode == DisplayServer.WindowMode.Fullscreen ? DisplayServer.WindowMode.Windowed : DisplayServer.WindowMode.Fullscreen);
                break;
            case Key.F12:
                SaveScreenshot(null);
                break;
            case >= Key.Key1 and <= Key.Key9:
                int idx = (int)(k.Keycode - Key.Key1);
                string[] quick = { "DR", "W3", "H4", "I5", "I7", "I9", "PW", "SW", "PT" };
                string code = quick[idx];
                _settings.Club = code;
                _settings.Save();
                _hub?.SetPlayer(_settings.RightHanded, code);
                _hud.SetClub(code);
                _hud.SetShots(_shots, code);
                _hud.Toast(Clubs.Get(code).Name, 1.2);
                if (InCourse && !CourseBusy) PlaceBallForShot(reaim: false);
                break;
            default:
                return;
        }
        GetViewport().SetInputAsHandled();
    }

    private bool _hudHidden;
    private static bool _menuShown;

    public string SaveScreenshot(string? path)
    {
        path ??= $"user://screenshots/opentee_{DateTime.Now:yyyyMMdd_HHmmss}.png";
        DirAccess.MakeDirRecursiveAbsolute(path.GetBaseDir());
        var img = GetViewport().GetTexture().GetImage();
        img.SavePng(path);
        string abs = ProjectSettings.GlobalizePath(path);
        GD.Print($"Screenshot: {abs}");
        return abs;
    }

    // ---------------------------------------------------------------- frame

    public override void _Process(double delta)
    {
        if (_hud == null) return; // _Ready returned early to restart into another renderer
        DrainInput();
        if (InCourse) TickCourse(delta);
        else TickPractice(delta);
        if (_pending.Count > 0 && ReadyForShot) HandleShot(_pending.Dequeue());

        if (_current != null && !_carryShown && _ball.Shot == _current.Result && _ball.TimeToLanding <= 0)
        {
            _carryShown = true;
            _hud.ShowCarry(_current);
        }
        // Carry and total count up with the ball: horizontal distance from where it started.
        if (_current != null && _ball.Playing && _ball.Shot == _current.Result)
        {
            Vector3 s = _ball.StartPoint, p = _ball.BallPosition;
            double dist = new Vector2(p.X - s.X, p.Z - s.Z).Length();
            _hud.ShowLive(dist, p.Y - s.Y, _carryShown);
        }

        _connRefresh -= delta;
        if (_connRefresh <= 0) { _connRefresh = 1.0; RefreshConnections(); }

        if (_settings.ShowFps || _bench != null)
            _hud.SetFps($"{Engine.GetFramesPerSecond():0} fps · {_settings.Preset} · {GetViewport().Scaling3DScale * 100:0}% · {Graphics.CurrentRenderer}");
        else
            _hud.SetFps("");

        _bench?.Tick(delta);
        if (_autoPick != null && _autoPick.Tick(delta, out var pick))
        {
            _autoPick = null;
            _settings.Preset = pick;
            _settings.PresetChosen = true;
            _settings.Save();
            _hud.Toast($"Graphics set to {pick} for this PC (change in Settings, G)", 6);
            if (Graphics.NeedsRestart(pick)) Graphics.RestartInto(GetTree(), pick);
            else { Graphics.Apply(pick, GetViewport(), _world, 0); _hud.SyncSettings(_settings, Graphics.AdapterSummary()); }
        }
    }

    public override void _ExitTree() => _hub?.Dispose();

    // ---------------------------------------------------------------- benchmark hooks

    internal CameraRig Cam => _cam;
    internal Hud HudLayer => _hud;
    internal void QueueShot(ShotData s) => _pending.Enqueue(s);
    internal bool BallBusy => _ball.Playing || _pending.Count > 0 || (InCourse && CourseBusy);
}

/// <summary>First launch: measure a few seconds at Medium and pick the preset this PC can hold at 60 fps.</summary>
public sealed class AutoPick
{
    private double _t;
    private readonly List<double> _frames = new();

    public bool Tick(double delta, out QualityPreset pick)
    {
        pick = QualityPreset.Medium;
        _t += delta;
        if (_t < 2.0) return false; // let shaders compile first
        _frames.Add(delta);
        if (_t < 7.0) return false;
        double avg = _frames.Average();
        double fps = 1.0 / Math.Max(avg, 1e-6);
        bool discrete = RenderingServer.GetVideoAdapterType() == RenderingDevice.DeviceType.DiscreteGpu;
        pick = fps < 50 ? QualityPreset.Low : fps < 95 || !discrete ? QualityPreset.Medium : fps < 160 ? QualityPreset.High : QualityPreset.Ultra;
        GD.Print($"Auto graphics: {fps:0} fps at Medium on {Graphics.AdapterSummary()} → {pick}");
        return true;
    }
}
