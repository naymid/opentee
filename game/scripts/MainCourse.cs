using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using OpenTee.Input;
using OpenTee.Physics;
using OpenTee.Rules;

namespace OpenTee.Game;

/// <summary>
/// Course play on top of the range wiring: aims every shot from where the ball lies, resolves strokes
/// through <see cref="CourseRound"/>, moves the ball and camera, and keeps the hole card current.
/// With more than one player (or another format) a <see cref="GameSession"/> decides who plays next.
/// Command line: --course ID [--hole N] [--tee back|middle|forward]; round options: see <see cref="RoundSetup.FromArgs"/>.
/// </summary>
public partial class Main
{
    /// <summary>Course to play (null = driving range). Set by the menu or --course.</summary>
    public static string? CourseId { get; set; }
    public static int StartHole { get; set; } = 1;
    public static TeeSet Tees { get; set; } = TeeSet.Back;
    /// <summary>Players, format and options from the setup screen or the command line; null = a solo stroke-play round.</summary>
    public static RoundSetup? Setup { get; set; }
    private static bool _setupArgsRead;

    private CourseWorld? _course;
    private GameSession? _game;
    /// <summary>The ball being played: the player who is up (or the scramble team's ball).</summary>
    private CourseRound? _round => _game?.ActiveRound;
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
        // Round options are read once per launch, so a round picked in the menu later isn't overridden by them.
        if (_setupArgsRead) return;
        _setupArgsRead = true;
        var s = RoundSetup.FromArgs(user, Tees.ToString(), out string? err);
        if (err != null) GD.PrintErr($"Round options: {err}");
        if (s == null) return;
        if (s.Validate() is string why)
        {
            GD.PrintErr($"{why} Playing stroke play instead.");
            s.Format = GameFormat.Stroke;
        }
        Setup = s;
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
        var setup = Setup ?? RoundSetup.Solo(Tees.ToString());
        _game = new GameSession(_course!.Info, _course.Course, setup, StartHole);
        foreach (var c in Clubs.All)
        {
            if (c.Code == "PT") continue;
            var r = _sim.Simulate(LaunchData.FromImperial(c.SpeedMph, c.Vla, 0, c.Spin, 0), new FlatGround(0, Surface.Fairway));
            _clubCarry[c.Code] = r.Carry;
        }
        _hud.EnterCourseMode(_course.Info.Name);
        if (!_game.Classic) _hud.EnterGameMode(_game);
        _ball.RestMarkers = false;
        var args = OS.GetCmdlineUserArgs();
        int ai = Array.IndexOf(args, "--autoplay");
        if (ai >= 0) _autoplayHoles = ai + 1 < args.Length && int.TryParse(args[ai + 1], out int n) ? n : 1;
        ReadSnapEvents(args);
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
        if (!_game.Classic)
            GD.Print($"Round: {_game.Title} · {string.Join(", ", _game.Players.Select(p => $"{p.Name} ({p.Tees}{(p.Handicap != 0 ? $", hcp {p.Handicap}" : "")})"))} · mulligans {RoundSetup.MulligansName(setup.Mulligans)} · gimme {RoundSetup.GimmeName(setup.GimmeFt)}");
        BeginHole();
    }

    private void BeginHole()
    {
        var r = _round!;
        var g = _game!;
        _course!.SetPins(r.Pins, r.HoleIndex);
        _ball.ClearMarkers();
        _holeEndShown = false;
        _mull = null;
        if (!g.Classic) _hud.ShowScorecard(false);
        _hud.HoleMap?.SetHole(r.Ground, r.Hole, r.Tees, r.Pin);
        PlaceBallForShot(reaim: true);
        var tee = r.Hole.Tee(r.Tees);
        string honour = !g.Classic && !g.IsScramble && g.Card.HolesComplete > 0 ? $" · {g.ActivePlayer.Name} has the honour" : "";
        _hud.Toast($"Hole {r.Hole.Number} · Par {r.Hole.Par} · {(_settings.Imperial ? tee.Yards : (int)Math.Round(tee.Yards * 0.9144))} {_hud.Units.DistUnit}{honour}", 4);
        UpdateScorecard();
    }

    private Vector3 BallGodot() => BallGodot(_round!.Ball, _round.OnTee);

    private static Vector3 BallGodot(Vec3 ball, bool onTee) => Coords.ToGodot(ball) + new Vector3(0, (float)(Ball.Radius + (onTee ? 0.015 : 0.0)), 0);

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
        if (r.OnTee) _course!.ShowTeeMarkers(pos, _cam.AimDir, r.Tees);
        _hud.HoleMap?.SetBall(r.Ball.X, r.Ball.Z);
        UpdateAimMarker();
        UpdateHoleCard();
        UpdateTurn();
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
        var g = _game!;
        if (r.HoleDone || g.Picking) return;
        var player = g.ActivePlayer;
        var before = r.Save();
        var launch = r.ApplyLie(shot.ToLaunchData());
        var aimed = new AimedGround(_world.Ground, r.Ball.X, r.Ball.Z, _aimDeg);
        var startY = BallGodot().Y;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var local = _sim.Simulate(launch, aimed, new Vec3(0, startY, 0));
        var result = aimed.ToWorld(local);
        double simMs = sw.Elapsed.TotalMilliseconds;
        var outcome = r.Resolve(result);
        int strokesNow = r.Strokes;
        if (g.IsScramble) g.AddTry(player.Index, outcome);
        _mull = (player.Index, r.HoleIndex, before);
        var rec = new ShotRecord(++_shotNumber, _settings.Club, shot, outcome.Display, DateTime.Now, g.Classic ? "" : player.Name);
        _shots.Add(rec);
        if (_bench == null) ShotLog.Append(rec);
        _replaying = false;
        _pendingOutcome = outcome;
        _pendingTrack = result.Trajectory;
        _pendingColor = g.Classic ? null : player.Color;
        _hud.HoleMap?.SetAim(null);
        _hud.SetTurn(null, default, "", "");
        PlayRecord(rec, 1.0);
        _aimMarker!.Visible = false;
        const double yd = 0.9144;
        string who = g.Classic ? "" : g.IsScramble ? $" [{player.Name}, team stroke {before.Strokes + 1}]" : $" [{player.Name}]";
        GD.Print($"Hole {r.Hole.Number}{who} shot {(g.IsScramble ? before.Strokes + 1 : strokesNow)}: {shot.BallSpeedMps / 0.44704:0.0} mph → carry {result.Carry / yd:0.0} yd, total {result.Total / yd:0.0} yd, rest {Look.Name(result.RestSurface)}, {outcome.Kind} (sim {simMs:0.0} ms)");
    }

    private StrokeOutcome? _pendingOutcome;
    private IReadOnlyList<TrajectoryPoint>? _pendingTrack;
    private Color? _pendingColor;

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
        if (_pendingTrack != null) _hud.HoleMap?.AddShot(_pendingTrack, _pendingColor);
        _pendingTrack = null;
        if (o == null) return;
        var g = _game!;
        string who = g.Classic ? "" : $"{g.ActivePlayer.Name}: ";
        if (o.Message.Length > 0) _hud.Toast(who + o.Message, o.Kind is OutcomeKind.Holed or OutcomeKind.Gimme ? 4 : 3.5);
        // The test bot takes a mulligan on a penalty when it has one, so --autoplay exercises them.
        if (_autoplayHoles > 0 && o.Kind is OutcomeKind.Water or OutcomeKind.OutOfBounds or OutcomeKind.PenaltyArea && g.ActivePlayer.HasMulligan)
        {
            _botMulligan = true;
            _advanceIn = 1.2;
            return;
        }
        UpdateScorecard();
        bool done = g.IsScramble ? g.TeamRound!.HoleDone : _round!.HoleDone;
        if (g.Classic) _advanceIn = done ? 3.2 : o.Kind == OutcomeKind.Normal ? 1.6 : 2.4;
        else _advanceIn = done && g.HoleOver ? 3.0 : o.Kind == OutcomeKind.Normal ? 1.6 : 2.4;
    }

    private bool _botMulligan;

    private void Advance()
    {
        var g = _game!;
        if (_botMulligan)
        {
            _botMulligan = false;
            if (TakeMulligan()) return;
            UpdateScorecard();
        }
        if (g.IsScramble) { AdvanceScramble(); return; }
        if (!g.HoleOver)
        {
            if (!g.Classic)
            {
                int n = g.NextToPlay();
                if (n >= 0) g.Active = n;
            }
            PlaceBallForShot(reaim: true);
            return;
        }
        EndOfHole();
    }

    private bool _holeEndShown;
    private int _holeEnds;

    /// <summary>Everyone has holed out: the card shows for a few seconds (multiplayer), then the next hole or the summary.</summary>
    private void EndOfHole()
    {
        var g = _game!;
        if (!g.Classic && !_holeEndShown)
        {
            g.RecordHole();
            UpdateScorecard();
            _hud.SetTurn(null, default, "", "");
            _hud.ShowScorecard(true);
            _holeEndShown = true;
            _advanceIn = _autoplayHoles > 0 ? 2.5 : 7.0;
            var res = g.Card.Evaluate();
            GD.Print($"Hole {g.Info.Holes[g.HoleIndex].Number} done: {string.Join(", ", g.Players.Select(p => $"{p.Name} {g.Card.Gross(p.Index, g.CardHole)}"))} · {res.Status}");
            SnapEvent("holeend", ++_holeEnds);
            if (res.Final && g.Setup.Format == GameFormat.Match && g.NextHole() >= 0)
                _hud.Toast($"{res.Headline}. Play on, or Esc for the menu", 6);
            return;
        }
        g.RecordHole();
        if (!g.Classic) _hud.ShowScorecard(false);
        int next = g.NextHole();
        if (next < 0)
        {
            RoundComplete();
            return;
        }
        if (_autoplayHoles > 0 && ++_autoplayDone >= _autoplayHoles)
        {
            PrintAutoplayResult();
            if (!g.Classic)
            {
                // Leave the summary on screen a moment for --snap-on summary.
                UpdateScorecard(summary: true);
                _hud.ShowScorecard(true);
                SnapEvent("summary", 1);
                GetTree().CreateTimer(2.0).Timeout += () => GetTree().Quit();
                _advanceIn = 999;
                return;
            }
            GetTree().Quit();
            return;
        }
        g.BeginHole(next);
        BeginHole();
    }

    private void RoundComplete()
    {
        var g = _game!;
        var r = _round!;
        UpdateScorecard(summary: true);
        _hud.ShowScorecard(true);
        _hud.SetTurn(null, default, "", "");
        if (g.Classic) _hud.Toast($"Round complete: {r.TotalStrokes} ({FormatToPar(r.ToPar)})", 8);
        else
        {
            var res = g.Card.Evaluate();
            _hud.Toast(res.Headline.Length > 0 ? res.Headline : "Round complete", 8);
            SnapEvent("summary", 1);
        }
        if (_autoplayHoles > 0)
        {
            PrintAutoplayResult();
            GetTree().CreateTimer(2.0).Timeout += () => GetTree().Quit();
        }
    }

    private void PrintAutoplayResult()
    {
        var g = _game!;
        var r = _round!;
        if (g.Classic)
        {
            GD.Print($"Autoplay done: {string.Join(" ", r.Scores)} total {r.TotalStrokes} ({FormatToPar(r.ToPar)})");
            return;
        }
        GD.Print("---- scorecard ----\n" + g.ScoreText());
        GD.Print($"Mulligans used: {string.Join(", ", g.Players.Select(p => $"{p.Name} {p.MulligansUsed}"))}");
        GD.Print($"Autoplay done: {g.Card.HolesComplete} holes");
    }

    // ---------------------------------------------------------------- scramble

    private void AdvanceScramble()
    {
        var g = _game!;
        var team = g.TeamRound!;
        if (g.Picking)
        {
            var t = g.ApplyPick();
            var p = g.Players[t.Player];
            string msg = t.Outcome.Message.Length > 0 && t.Outcome.Kind != OutcomeKind.Normal ? $": {t.Outcome.Message}" : "";
            _hud.Toast($"Team plays {p.Name}'s ball{msg}", 3);
            GD.Print($"Hole {team.Hole.Number}: team plays {p.Name}'s ball → {team.Strokes} strokes{(team.HoleDone ? ", holed" : $", {team.DistanceToPin:0.0} m to go")}");
            UpdateScorecard();
            if (team.HoleDone) { EndOfHole(); return; }
            PlaceBallForShot(reaim: true);
            return;
        }
        if (team.HoleDone) { EndOfHole(); return; } // picked up (N)
        int next = g.NextTry();
        if (next >= 0)
        {
            g.Active = next;
            PlaceBallForShot(reaim: true);
            return;
        }
        if (g.Tries.Count == 0) { PlaceBallForShot(reaim: true); return; }
        g.Picking = true;
        g.PickIndex = g.BestTry();
        ShowPick();
        SnapEvent("pick", 1);
    }

    /// <summary>Shows the ball the team would play: the best try, or the one picked with P.</summary>
    private void ShowPick()
    {
        var g = _game!;
        var t = g.Tries[g.PickIndex];
        var p = g.Players[t.Player];
        var team = g.TeamRound!;
        var pos = BallGodot(t.After.Ball, t.After.OnTee);
        _ball.PlaceOnTee(pos);
        _hud.HoleMap?.SetBall(t.After.Ball.X, t.After.Ball.Z);
        double dx = t.After.Ball.X - team.Pin.X, dz = t.After.Ball.Z - team.Pin.Z;
        string where = t.After.HoleDone ? "holed" : _hud.Units.Imperial ? $"{Math.Sqrt(dx * dx + dz * dz) / 0.9144:0} yd to go" : $"{Math.Sqrt(dx * dx + dz * dz):0} m to go";
        string choose = g.Tries.Count > 1 ? "P: another ball · Enter: play it" : "Enter: play it";
        _hud.SetTurn(p.Name, p.Color, "Team plays", $"{p.Name}'s ball · {where}{(_autoplayHoles > 0 ? "" : " · " + choose)}");
        UpdateOtherBalls();
        _advanceIn = _autoplayHoles > 0 ? 1.5 : 6.0;
    }

    // ---------------------------------------------------------------- mulligans

    private (int Player, int Hole, CourseRound.Snapshot Snap)? _mull;

    /// <summary>U: the last shot didn't happen; the same player hits again (uses one of their mulligans).</summary>
    private bool TakeMulligan()
    {
        var g = _game!;
        if (_ball.Playing) return false;
        if (g.Setup.Mulligans == 0) { _hud.Toast("No mulligans in this round", 2); return false; }
        if (_mull is not (int pi, int hole, CourseRound.Snapshot snap))
        {
            _hud.Toast("No shot to take back", 2);
            return false;
        }
        var p = g.Players[pi];
        if (!p.HasMulligan) { _hud.Toast($"{p.Name} has no mulligans left", 2); return false; }
        if (hole != g.HoleIndex) { _hud.Toast("Too late: that hole is over", 2); return false; }
        if (g.IsScramble)
        {
            int i = g.Tries.FindLastIndex(t => t.Player == pi);
            if (i < 0) return false;
            g.Tries.RemoveAt(i);
            g.Picking = false;
        }
        else
        {
            p.Round.Restore(snap);
            if (_holeEndShown)
            {
                g.ClearHoleScore(pi);
                _holeEndShown = false;
                _hud.ShowScorecard(false);
            }
        }
        g.Active = pi;
        if (p.MulligansLeft > 0) p.MulligansLeft--;
        p.MulligansUsed++;
        _mull = null;
        _advanceIn = -1;
        _pendingOutcome = null;
        _pendingTrack = null;
        _hud.HoleMap?.RemoveLastShot();
        string left = p.MulligansLeft < 0 ? "" : p.MulligansLeft == 0 ? " · no more left" : $" · {p.MulligansLeft} left";
        _hud.Toast($"Mulligan: {(g.Classic ? "replay the shot" : $"{p.Name} replays the shot")}{left}", 3);
        GD.Print($"Mulligan: {p.Name} replays hole {g.Info.Holes[g.HoleIndex].Number} shot {snap.Strokes + 1}");
        UpdateScorecard();
        PlaceBallForShot(reaim: true);
        return true;
    }

    // ---------------------------------------------------------------- autoplay

    private int _autoplayHoles = -1, _autoplayDone;
    private double _sinceTurn;

    /// <summary>Test driver (--autoplay N): plays N holes with clean simulator shots and keyboard putts for every player, then quits.</summary>
    private void AutoplayTick()
    {
        var r = _round!;
        if (_autoplayHoles < 0 || CourseBusy || _pending.Count > 0) return;
        if (r.HoleDone || _game!.Picking) return;
        // With several players, hold the shot a moment so the whose-turn banner is on screen.
        if (!_game.Classic && _sinceTurn < 1.0) return;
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
        _sinceTurn += delta;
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
        var g = _game!;
        bool shift = k.ShiftPressed;
        bool putting = _settings.Club == "PT";
        switch (k.Keycode)
        {
            case Key.Space when putting:
                if (!CourseBusy && !r.HoleDone && !g.Picking) _pending.Enqueue(KeyboardPutt());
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
                if (!r.HoleDone)
                {
                    r.PickUp();
                    _hud.Toast($"{(g.Classic ? "" : g.IsScramble ? "Team: " : $"{g.ActivePlayer.Name}: ")}Picked up: {r.MaxScore}", 2.5);
                    UpdateScorecard();
                }
                Advance();
                return true;
            case Key.U:
                if (k.Echo) return true;
                TakeMulligan();
                return true;
            case Key.P when g.Picking && g.Tries.Count > 1:
                g.PickIndex = (g.PickIndex + 1) % g.Tries.Count;
                ShowPick();
                return true;
            case Key.Enter or Key.KpEnter:
                if ((_holeEndShown || g.Picking) && _advanceIn > 0.05) _advanceIn = 0.05;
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
        _hud.SetGameOverlaysVisible(!_hud.MenuOpen && !_hud.ScorecardOpen);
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
        var g = _game!;
        var (sp, _, note) = CourseRound.LieEffect(r.Lie, _settings.Club == "PT");
        string round;
        if (g.Classic)
        {
            int played = r.Scores.Count(s => s > 0);
            round = played == 0 ? "Round: E" : $"Round: {FormatToPar(r.ToPar)} thru {played}";
        }
        else
        {
            var res = g.Card.Evaluate();
            string name = g.IsScramble ? "Team" : g.ActivePlayer.Name;
            round = res.SideValue.TryGetValue(g.ActivePlayer.Index, out var v) ? $"{name} · {v}" : name;
        }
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

    private void UpdateScorecard(bool summary = false)
    {
        var g = _game!;
        var r = _round!;
        if (g.Classic)
        {
            string title = $"{r.Info.Name} · {r.Tees} tees · {(r.Scores.Any(s => s > 0) ? $"{r.TotalStrokes} ({FormatToPar(r.ToPar)})" : "")}";
            _hud.SetScorecard(title, r.Info.Holes.Select(h => h.Par).ToList(), r.Info.Holes.Select(h => h.Tee(r.Tees).Yards).ToList(), r.Scores, r.HoleIndex);
            return;
        }
        GameHud.UpdateCard(_hud, g, summary || g.NextHole() < 0 && g.Card.AllComplete);
        GameHud.UpdateBoard(_hud, g, _settings.Imperial);
    }

    /// <summary>The whose-turn banner, the side leaderboard and the other players' balls.</summary>
    private void UpdateTurn()
    {
        var g = _game;
        if (g == null || g.Classic) return;
        _sinceTurn = 0;
        if (!g.Picking)
        {
            var (caption, detail) = GameHud.TurnText(g, _settings.Imperial, _settings.Club);
            _hud.SetTurn(g.ActivePlayer.Name, g.ActivePlayer.Color, caption, detail);
            SnapEvent("turn", ++_turns);
        }
        UpdateOtherBalls();
        GameHud.UpdateBoard(_hud, g, _settings.Imperial);
    }

    private int _turns;
    private readonly List<Node3D> _otherBalls = new();
    private static ImageTexture? _markerTex;

    /// <summary>White disc with a dark rim (tinted per player), for other players' balls.</summary>
    private static ImageTexture MarkerTexture()
    {
        if (_markerTex != null) return _markerTex;
        const int n = 64;
        var img = Image.CreateEmpty(n, n, false, Image.Format.Rgba8);
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                float d = new Vector2(x + 0.5f - n / 2f, y + 0.5f - n / 2f).Length() / (n / 2f);
                Color c = d > 1 ? new Color(0, 0, 0, 0) : d > 0.78f ? new Color(0.04f, 0.04f, 0.04f, Mathf.Clamp((1 - d) * 20, 0, 0.9f)) : Colors.White;
                img.SetPixel(x, y, c);
            }
        return _markerTex = ImageTexture.CreateFromImage(img);
    }

    /// <summary>Small coloured markers (and dots on the map) for every other ball on the hole.</summary>
    private void UpdateOtherBalls()
    {
        var g = _game!;
        var list = new List<(Vec3 Ball, Color Color, string Name)>();
        if (g.IsScramble)
        {
            for (int i = 0; i < g.Tries.Count; i++)
            {
                var t = g.Tries[i];
                if (t.After.HoleDone || (g.Picking && i == g.PickIndex)) continue;
                list.Add((t.After.Ball, g.Players[t.Player].Color, g.Players[t.Player].Name));
            }
        }
        else
        {
            foreach (var p in g.Players)
                if (p.Index != g.Active && !p.Round.HoleDone && !(p.Round.OnTee && p.Round.Strokes == 0))
                    list.Add((p.Round.Ball, p.Color, p.Name));
        }
        while (_otherBalls.Count < list.Count)
        {
            var n = new Node3D { Name = $"OtherBall{_otherBalls.Count}" };
            n.AddChild(new MeshInstance3D
            {
                Mesh = new SphereMesh { Radius = 0.0214f, Height = 0.0428f, RadialSegments = 12, Rings = 6 }, // the ball itself, white
                MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.95f, 0.95f, 0.95f), Roughness = 0.4f },
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            });
            // A disc in the player's colour, the same size on screen at any distance; the side panel is the key.
            n.AddChild(new Sprite3D
            {
                Texture = MarkerTexture(), Billboard = BaseMaterial3D.BillboardModeEnum.Enabled, FixedSize = true,
                PixelSize = 0.00035f, NoDepthTest = true, Shaded = false, RenderPriority = 10, Position = new Vector3(0, 0.07f, 0),
            });
            AddChild(n);
            _otherBalls.Add(n);
        }
        for (int i = 0; i < _otherBalls.Count; i++)
        {
            var n = _otherBalls[i];
            n.Visible = i < list.Count;
            if (i >= list.Count) continue;
            var (ball, color, _) = list[i];
            n.Position = BallGodot(ball, false);
            ((Sprite3D)n.GetChild(1)).Modulate = color;
        }
        _hud.HoleMap?.SetOthers(list.Select(x => (x.Ball.X, x.Ball.Z, x.Color)).ToList());
    }

    // ---------------------------------------------------------------- screenshots on events

    private readonly List<(string Event, int N, string Path)> _snapEvents = new();

    /// <summary>--snap-on EVENT[:N] PATH (repeatable): saves a screenshot when the event happens for the Nth time (turn, holeend, pick, summary).</summary>
    private void ReadSnapEvents(string[] args)
    {
        for (int i = 0; i + 2 < args.Length; i++)
        {
            if (args[i] != "--snap-on") continue;
            var parts = args[i + 1].Split(':');
            int n = parts.Length > 1 && int.TryParse(parts[1], out int k) ? k : 1;
            _snapEvents.Add((parts[0].ToLowerInvariant(), n, args[i + 2]));
        }
    }

    private void SnapEvent(string ev, int count)
    {
        foreach (var (e, n, path) in _snapEvents)
        {
            if (e != ev || n != count) continue;
            GetTree().CreateTimer(0.7).Timeout += () => { if (IsInstanceValid(this) && IsInsideTree()) SaveScreenshot(path); };
        }
    }

    private static string FormatToPar(int d) => d == 0 ? "E" : d > 0 ? $"+{d}" : $"{d}";
}
