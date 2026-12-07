using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using OpenTee.Input;
using OpenTee.Physics;

namespace OpenTee.Game;

/// <summary>
/// Course play on top of the range wiring: aims every shot from where the ball lies, resolves strokes
/// through <see cref="CourseRound"/>, moves the ball and camera, and keeps the hole card current.
/// Command line: --course ID [--hole N] [--tee back|middle|forward].
/// </summary>
public partial class Main
{
    /// <summary>Course to play (null = driving range). Set by the menu or --course.</summary>
    public static string? CourseId { get; set; }
    public static int StartHole { get; set; } = 1;
    public static TeeSet Tees { get; set; } = TeeSet.Back;

    private CourseWorld? _course;
    private CourseRound? _round;
    private double _aimDeg;
    private bool _aimTouched;
    private double _puttM = 3;
    private double _advanceIn = -1;
    private bool _replaying;
    private bool _autoClub = true;
    private readonly Dictionary<string, double> _clubCarry = new();
    private MeshInstance3D? _aimMarker;

    private bool InCourse => _round != null;

    private static void ParseCourseArgs(string[] user)
    {
        int ci = Array.IndexOf(user, "--course");
        if (ci >= 0 && ci + 1 < user.Length) CourseId = user[ci + 1];
        int hi = Array.IndexOf(user, "--hole");
        if (hi >= 0 && hi + 1 < user.Length && int.TryParse(user[hi + 1], out int h)) StartHole = h;
        int ti = Array.IndexOf(user, "--tee");
        if (ti >= 0 && ti + 1 < user.Length && Enum.TryParse<TeeSet>(user[ti + 1], true, out var t)) Tees = t;
    }

    private bool BuildCourseWorld()
    {
        try
        {
            var info = CourseLibrary.Load(CourseId!);
            _course = new CourseWorld(info) { Name = "Course" };
            AddChild(_course);
            _course.Build();
            _world = _course;
            return true;
        }
        catch (Exception e)
        {
            GD.PrintErr($"Could not load course '{CourseId}': {e}");
            _course?.QueueFree();
            _course = null;
            CourseId = null;
            return false;
        }
    }

    private void StartRound()
    {
        _round = new CourseRound(_course!.Info, _course.Course, Tees, StartHole);
        foreach (var c in Clubs.All)
        {
            if (c.Code == "PT") continue;
            var r = _sim.Simulate(LaunchData.FromImperial(c.SpeedMph, c.Vla, 0, c.Spin, 0), new FlatGround(0, Surface.Fairway));
            _clubCarry[c.Code] = r.Carry;
        }
        _hud.EnterCourseMode(_course.Info.Name);
        _ball.RestMarkers = false;
        int ai = Array.IndexOf(OS.GetCmdlineUserArgs(), "--autoplay");
        if (ai >= 0) _autoplayHoles = ai + 1 < OS.GetCmdlineUserArgs().Length && int.TryParse(OS.GetCmdlineUserArgs()[ai + 1], out int n) ? n : 1;
        _aimMarker = new MeshInstance3D
        {
            Name = "AimMarker",
            Mesh = new CylinderMesh { TopRadius = 0.5f, BottomRadius = 0.5f, Height = 0.02f, RadialSegments = 32 },
            MaterialOverride = new StandardMaterial3D
            {
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                AlbedoColor = new Color(1f, 0.85f, 0.15f, 0.55f),
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
            },
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        AddChild(_aimMarker);
        BeginHole();
    }

    private void BeginHole()
    {
        var r = _round!;
        _course!.SetPins(r.Pins, r.HoleIndex);
        _ball.ClearMarkers();
        PlaceBallForShot(reaim: true);
        _course.ShowTeeMarkers(BallGodot(), _cam.AimDir, r.Tees);
        _hud.HoleMap?.SetHole(r.Ground, r.Hole, r.Tees, r.Pin);
        UpdateMapAim();
        var tee = r.Hole.Tee(r.Tees);
        _hud.Toast($"Hole {r.Hole.Number} · Par {r.Hole.Par} · {(_settings.Imperial ? tee.Yards : (int)Math.Round(tee.Yards * 0.9144))} {_hud.Units.DistUnit}", 4);
        UpdateScorecard();
    }

    private Vector3 BallGodot()
    {
        var r = _round!;
        return Coords.ToGodot(r.Ball) + new Vector3(0, (float)(Ball.Radius + (r.OnTee ? 0.015 : 0.0)), 0);
    }

    private Vector3 AimDirGodot()
    {
        double a = _aimDeg * Math.PI / 180;
        return Coords.ToGodot(new Vec3(Math.Cos(a), 0, Math.Sin(a))).Normalized();
    }

    /// <summary>Puts the ball where the round says it lies, picks the club and aim, and frames the shot.</summary>
    private void PlaceBallForShot(bool reaim)
    {
        var r = _round!;
        if (_autoClub && reaim) SelectClub(PickClub(), announce: false);
        if (reaim || !_aimTouched)
        {
            _aimDeg = r.AutoAim(Reach());
            _aimTouched = false;
        }
        _puttM = Math.Max(0.3, r.DistanceToPin);
        _markerDistM = r.DistanceToPin;
        _markerRiseM = r.Ground.HeightAt(r.Pin.X, r.Pin.Z) - r.Ball.Y;
        var pos = BallGodot();
        _ball.PlaceOnTee(pos);
        _cam.TeePosition = pos;
        _cam.AimDir = AimDirGodot();
        _cam.Putting = r.OnGreen || _settings.Club == "PT";
        _cam.ViewDistance = (float)r.DistanceToPin;
        if (_cam.Mode != CameraMode.Free) _cam.ResetToTee();
        _hud.HoleMap?.SetBall(r.Ball.X, r.Ball.Z);
        UpdateAimMarker();
        UpdateHoleCard();
    }

    private double Reach()
    {
        if (_settings.Club == "PT") return _round!.DistanceToPin;
        double carry = _clubCarry.TryGetValue(_settings.Club, out var c) ? c : 200;
        return carry * 1.04;
    }

    private string PickClub()
    {
        var r = _round!;
        double d = r.DistanceToPin;
        if (r.OnGreen || (r.Lie == Surface.Fringe && d < 18)) return "PT";
        if (r.OnTee && r.Hole.Par >= 4) return "DR";
        foreach (var (code, carry) in _clubCarry.Where(kv => kv.Key != "DR").OrderBy(kv => kv.Value))
            if (carry >= d * 0.97) return code;
        return "W3";
    }

    private void SelectClub(string code, bool announce)
    {
        _settings.Club = code;
        _hub?.SetPlayer(_settings.RightHanded, code);
        _hud.SetClub(code);
        if (announce) _hud.Toast(Clubs.Get(code).Name, 1.2);
    }

    // ---------------------------------------------------------------- shots

    private void HandleCourseShot(ShotData shot)
    {
        var r = _round!;
        if (r.HoleDone) return;
        var launch = r.ApplyLie(shot.ToLaunchData());
        var aimed = new AimedGround(_world.Ground, r.Ball.X, r.Ball.Z, _aimDeg);
        var startY = BallGodot().Y;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var local = _sim.Simulate(launch, aimed, new Vec3(0, startY, 0));
        var result = aimed.ToWorld(local);
        double simMs = sw.Elapsed.TotalMilliseconds;
        var outcome = r.Resolve(result);
        var rec = new ShotRecord(++_shotNumber, _settings.Club, shot, outcome.Display, DateTime.Now);
        _shots.Add(rec);
        if (_bench == null) ShotLog.Append(rec);
        _replaying = false;
        _pendingOutcome = outcome;
        _pendingTrack = result.Trajectory;
        _hud.HoleMap?.SetAim(null);
        PlayRecord(rec, 1.0);
        _aimMarker!.Visible = false;
        const double yd = 0.9144;
        GD.Print($"Hole {r.Hole.Number} shot {r.Strokes}: {shot.BallSpeedMps / 0.44704:0.0} mph → carry {result.Carry / yd:0.0} yd, total {result.Total / yd:0.0} yd, rest {Look.Name(result.RestSurface)}, {outcome.Kind} (sim {simMs:0.0} ms)");
    }

    private StrokeOutcome? _pendingOutcome;
    private IReadOnlyList<TrajectoryPoint>? _pendingTrack;

    private void OnCourseBallFinished()
    {
        if (_replaying)
        {
            _replaying = false;
            _advanceIn = 1.2;
            return;
        }
        var o = _pendingOutcome;
        _pendingOutcome = null;
        if (_pendingTrack != null) _hud.HoleMap?.AddShot(_pendingTrack);
        _pendingTrack = null;
        if (o == null) return;
        if (o.Message.Length > 0) _hud.Toast(o.Message, o.Kind is OutcomeKind.Holed or OutcomeKind.Gimme ? 4 : 3.5);
        UpdateScorecard();
        _advanceIn = _round!.HoleDone ? 3.2 : o.Kind == OutcomeKind.Normal ? 1.6 : 2.4;
    }

    private void Advance()
    {
        var r = _round!;
        if (!r.HoleDone) { PlaceBallForShot(reaim: true); return; }
        int next = r.NextHole();
        if (next < 0)
        {
            UpdateScorecard();
            _hud.ShowScorecard(true);
            _hud.Toast($"Round complete: {r.TotalStrokes} ({FormatToPar(r.ToPar)})", 8);
            if (_autoplayHoles > 0)
            {
                GD.Print($"Autoplay done: {string.Join(" ", r.Scores)} total {r.TotalStrokes} ({FormatToPar(r.ToPar)})");
                GetTree().CreateTimer(1.5).Timeout += () => GetTree().Quit();
            }
            return;
        }
        if (_autoplayHoles > 0 && ++_autoplayDone >= _autoplayHoles)
        {
            GD.Print($"Autoplay done: {string.Join(" ", r.Scores)} total {r.TotalStrokes} ({FormatToPar(r.ToPar)})");
            GetTree().Quit();
            return;
        }
        r.StartHole(next);
        BeginHole();
    }

    private int _autoplayHoles = -1, _autoplayDone;

    /// <summary>Test driver (--autoplay N): plays N holes with clean simulator shots and keyboard putts, then quits.</summary>
    private void AutoplayTick()
    {
        var r = _round!;
        if (_autoplayHoles < 0 || CourseBusy || _pending.Count > 0) return;
        if (r.HoleDone) return;
        if (_settings.Club == "PT") { _pending.Enqueue(KeyboardPutt()); return; }
        var c = Clubs.Get(_settings.Club);
        double carry = _clubCarry.TryGetValue(c.Code, out var cc) ? cc : 200;
        double scale = Math.Sqrt(Math.Min(1.0, r.DistanceToPin / carry * 0.97));
        _pending.Enqueue(new ShotData
        {
            Source = InputSource.Simulator, DeviceId = "",
            BallSpeedMps = c.SpeedMph * scale * OpenTee.Input.Units.MphToMps,
            VerticalLaunchDeg = c.Vla, HorizontalLaunchDeg = 0, TotalSpinRpm = c.Spin, SpinAxisDeg = 0,
        });
    }

    private void TickCourse(double delta)
    {
        AutoplayTick();
        UpdatePinMarker();
        UpdateHoleMap();
        if (_advanceIn > 0)
        {
            _advanceIn -= delta;
            if (_advanceIn <= 0) Advance();
        }
    }

    private bool CourseBusy => _advanceIn > 0 || _ball.Playing;

    private void ReplayCourse(double speed)
    {
        if (_current == null || _ball.Playing) return;
        _replaying = true;
        _cam.TeePosition = Coords.ToGodot(_current.Result.Start);
        PlayRecord(_current, speed);
        _aimMarker!.Visible = false;
    }

    /// <summary>Space on the green with the putter: a putt of the chosen length, without a device.</summary>
    private ShotData KeyboardPutt()
    {
        // Ball speed that rolls the chosen distance on a flat green at today's speed (binary search on the simulator).
        double lo = 0.2, hi = 14;
        var flat = new FlatGround(0, Surface.Green);
        for (int i = 0; i < 22; i++)
        {
            double mid = 0.5 * (lo + hi);
            var res = _sim.Simulate(new LaunchData { BallSpeedMps = mid, VerticalLaunchDeg = 1.5, TotalSpinRpm = 0 }, flat);
            if (res.Total < _puttM) lo = mid; else hi = mid;
        }
        return new ShotData
        {
            Source = InputSource.Simulator,
            DeviceId = "",
            BallSpeedMps = 0.5 * (lo + hi),
            VerticalLaunchDeg = 1.5,
            HorizontalLaunchDeg = 0,
            TotalSpinRpm = 0,
            SpinAxisDeg = 0,
            IsPutt = true,
        };
    }

    private bool CourseKey(InputEventKey k)
    {
        var r = _round!;
        bool shift = k.ShiftPressed;
        bool putting = _settings.Club == "PT";
        switch (k.Keycode)
        {
            case Key.Space when putting:
                if (!CourseBusy && !r.HoleDone) _pending.Enqueue(KeyboardPutt());
                return true;
            case Key.Left or Key.Right:
                if (CourseBusy) return true;
                double step = putting ? (shift ? 2 : 0.25) : (shift ? 5 : 1);
                _aimDeg += k.Keycode == Key.Right ? step : -step;
                _aimTouched = true;
                _cam.AimDir = AimDirGodot();
                if (_cam.Mode != CameraMode.Free) _cam.ResetToTee();
                UpdateAimMarker();
                return true;
            case Key.Up or Key.Down:
                if (!putting) return true;
                double ft = shift ? 5 : 1;
                double dm = ft * 0.3048 * (_puttM > 15 ? 2 : 1);
                _puttM = Math.Clamp(_puttM + (k.Keycode == Key.Up ? dm : -dm), 0.3, 60);
                UpdateAimMarker();
                UpdateHoleCard();
                return true;
            case Key.S:
                if (_cam.Mode == CameraMode.Free) return false;
                UpdateScorecard();
                _hud.ToggleScorecard();
                return true;
            case Key.N:
                if (CourseBusy) return true;
                if (!r.HoleDone) { r.PickUp(); _hud.Toast($"Picked up: {r.MaxScore}", 2.5); UpdateScorecard(); }
                Advance();
                return true;
            case Key.M:
                _mapHidden = !_mapHidden;
                return true;
            case Key.T:
                _autoClub = !_autoClub;
                _hud.Toast(_autoClub ? "Auto club on" : "Auto club off", 2);
                if (_autoClub && !CourseBusy) PlaceBallForShot(reaim: true);
                return true;
            case Key.R:
                ReplayCourse(shift ? 0.35 : 1.0);
                return true;
        }
        return false;
    }

    // ---------------------------------------------------------------- HUD

    private void UpdateAimMarker()
    {
        UpdateMapAim();
        if (_aimMarker == null || _round == null) return;
        var r = _round;
        bool putting = _settings.Club == "PT";
        double dist = putting ? _puttM : Math.Min(Reach(), r.DistanceToPin);
        double a = _aimDeg * Math.PI / 180;
        double x = r.Ball.X + Math.Cos(a) * dist, z = r.Ball.Z + Math.Sin(a) * dist;
        _aimMarker.Position = Coords.ToGodot(x, r.Ground.HeightAt(x, z) + 0.03, z);
        float size = putting ? 0.22f : (float)Math.Clamp(dist * 0.012, 1.0, 4.5);
        _aimMarker.Scale = new Vector3(size, 1, size);
        // Full shots: the player picks the club in real life, so only the distance marker over the pin shows.
        _aimMarker.Visible = putting;
    }

    private bool _mapHidden;
    private readonly List<Vec3> _mapLive = new();

    /// <summary>Per frame: hides the map behind menus, and follows the ball while a shot plays.</summary>
    private void UpdateHoleMap()
    {
        var map = _hud.HoleMap;
        var r = _round;
        if (map == null || r == null) return;
        map.Visible = !_mapHidden && !_hud.MenuOpen && !_hud.ScorecardOpen;
        if (!map.Visible || !_ball.Playing) return;
        _ball.TracerPoints(_tracerWorld);
        _mapLive.Clear();
        foreach (var w in _tracerWorld) _mapLive.Add(Coords.ToPhysics(w));
        map.SetLive(_mapLive);
        var b = Coords.ToPhysics(_ball.BallPosition);
        map.SetBall(b.X, b.Z);
    }

    /// <summary>Map aim line: from the ball along the aim, as far as the pin (or the putt length).</summary>
    private void UpdateMapAim()
    {
        var r = _round;
        if (r == null || _hud.HoleMap == null || r.HoleDone || _ball.Playing) return;
        double dist = _settings.Club == "PT" ? _puttM : r.DistanceToPin;
        double a = _aimDeg * Math.PI / 180;
        _hud.HoleMap.SetAim((r.Ball.X + Math.Cos(a) * dist, r.Ball.Z + Math.Sin(a) * dist));
    }

    private double _markerDistM, _markerRiseM;
    private readonly List<Vector3> _tracerWorld = new();

    private void UpdatePinMarker()
    {
        var r = _round;
        if (r == null) return;
        var cam = _cam.Camera;
        var pinG = Coords.ToGodot(r.Pin.X, r.Ground.HeightAt(r.Pin.X, r.Pin.Z) + 2.6, r.Pin.Z);
        bool show = !r.HoleDone && !_hud.MenuOpen && !_hud.ScorecardOpen && !cam.IsPositionBehind(pinG);
        // The round already knows where the ball will stop, so the marker keeps the numbers from address until the next shot.
        _hud.SetPinMarker(show ? cam.UnprojectPosition(pinG) : null, _markerDistM, _markerRiseM);
        if (!show) return;
        // The tracer is 3D and the marker is 2D on top of it, so the marker gets a gap wherever the tracer crosses it.
        _ball.TracerPoints(_tracerWorld);
        var pts = new List<Vector2>(_tracerWorld.Count);
        foreach (var w in _tracerWorld)
            if (!cam.IsPositionBehind(w)) pts.Add(cam.UnprojectPosition(w));
        float px = 0;
        if (_tracerWorld.Count > 0)
        {
            float d = cam.GlobalPosition.DistanceTo(pinG);
            float h = GetViewport().GetVisibleRect().Size.Y;
            px = 2 * BallView.TracerHalfWidth(d) * (h * 0.5f) / (Mathf.Tan(Mathf.DegToRad(cam.Fov) * 0.5f) * d);
        }
        _hud.SetPinTracer(pts, px);
    }

    private void UpdateHoleCard()
    {
        var r = _round!;
        var (sp, _, note) = CourseRound.LieEffect(r.Lie, _settings.Club == "PT");
        int played = r.Scores.Count(s => s > 0);
        string round = played == 0 ? "Round: E" : $"Round: {FormatToPar(r.ToPar)} thru {played}";
        string aim;
        if (_settings.Club == "PT")
        {
            double rise = r.Ground.HeightAt(r.Pin.X, r.Pin.Z) - r.Ball.Y;
            string len = _settings.Imperial ? $"{_puttM / 0.3048:0} ft" : $"{_puttM:0.0} m";
            string slope = Math.Abs(rise) < 0.03 ? "flat" : (_settings.Imperial ? $"{Math.Abs(rise) / 0.0254:0} in {(rise > 0 ? "uphill" : "downhill")}" : $"{Math.Abs(rise) * 100:0} cm {(rise > 0 ? "uphill" : "downhill")}");
            aim = $"Putt {len} (↑/↓) · {slope}";
        }
        else aim = "Aim ←/→";
        _hud.SetHoleCard(r.Hole.Number, r.Hole.Par, r.Hole.Tee(r.Tees).Yards, r.Hole.Handicap, r.DistanceToPin,
            Look.Name(r.Lie), note, r.Strokes + 1, round, aim);
    }

    private void UpdateScorecard()
    {
        var r = _round!;
        string title = $"{r.Info.Name} · {r.Tees} tees · {(r.Scores.Any(s => s > 0) ? $"{r.TotalStrokes} ({FormatToPar(r.ToPar)})" : "")}";
        _hud.SetScorecard(title, r.Info.Holes.Select(h => h.Par).ToList(), r.Info.Holes.Select(h => h.Tee(r.Tees).Yards).ToList(), r.Scores, r.HoleIndex);
    }

    private static string FormatToPar(int d) => d == 0 ? "E" : d > 0 ? $"+{d}" : $"{d}";
}
