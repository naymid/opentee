using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using OpenTee.Input;
using OpenTee.Physics;
using OpenTee.Rules;

namespace OpenTee.Game;

/// <summary>
/// Range practice games: closest to the pin (a random target green, 10 balls, each scored by its distance
/// from the flag) and long drive (10 balls, the longest total that finishes inside the grid counts).
/// </summary>
public partial class Main
{
    /// <summary>The practice game to start on the range after a scene reload (menu), or null for the plain range.</summary>
    public static PracticeKind? Practice { get; set; }

    private PracticeSession? _practiceGame;
    private PracticeAttempt? _practiceLast;
    private bool _practiceShotInFlight;
    private int _practiceAuto = -1;
    private double _practiceAutoWait;
    private string? _practiceTargetArg;
    private Random _practiceRng = new();

    /// <summary>On the range: reads --practice / --target / --autoplay and starts the chosen game, if any.</summary>
    private void InitPractice(string[] user)
    {
        int pi = Array.IndexOf(user, "--practice");
        if (pi >= 0 && pi + 1 < user.Length)
        {
            if (PracticeSession.TryParse(user[pi + 1], out var k)) Practice = k;
            else GD.PrintErr($"Unknown --practice '{user[pi + 1]}' (ctp or longdrive)");
        }
        int ti = Array.IndexOf(user, "--target");
        if (ti >= 0 && ti + 1 < user.Length) _practiceTargetArg = user[ti + 1];
        if (Practice == null) return;
        ReadSnapEvents(user);
        int ai = Array.IndexOf(user, "--autoplay");
        if (ai >= 0)
        {
            _practiceAuto = ai + 1 < user.Length && int.TryParse(user[ai + 1], out int n) ? n : 10;
            _practiceRng = new Random(1234); // the test bot's misses are the same every run
        }
        StartPractice(Practice.Value);
    }

    private RangeWorld? RangeWorldNode => _world as RangeWorld;

    private void StartPractice(PracticeKind kind)
    {
        var range = RangeWorldNode;
        if (range == null) return;
        Practice = kind;
        if (kind == PracticeKind.ClosestToPin)
        {
            var greens = range.Range.Greens;
            var g = greens.FirstOrDefault(x => x.Label == _practiceTargetArg) ?? greens[Random.Shared.Next(greens.Count)];
            _practiceTargetArg = null; // "new game" picks a fresh random green
            _practiceGame = new PracticeSession(kind, 10, g.Forward, g.Right, g.Label);
            _hud.Toast($"Closest to the pin: the {g.Label} green, {DistText(_practiceGame.TargetDistance())}. 10 balls.", 5);
        }
        else
        {
            _practiceGame = new PracticeSession(kind, 10);
            _hud.Toast($"Long drive: 10 balls. Only drives that finish in the grid (±{DistText(PracticeSession.GridHalfWidth)}) count.", 5);
        }
        _practiceLast = null;
        _practiceShotInFlight = false;
        _hud.ShowPractice(true);
        UpdatePracticePanel();
        GD.Print($"Practice: {PracticeSession.Name(kind)}{(kind == PracticeKind.ClosestToPin ? $" · target {_practiceGame.TargetLabel} green, {DistText(_practiceGame.TargetDistance())}" : "")}");
    }

    private void StopPractice()
    {
        _practiceGame = null;
        Practice = null;
        _hud.ShowPractice(false);
    }

    /// <summary>A range shot was hit: score it now, show it when the ball stops.</summary>
    private void PracticeShot(ShotRecord rec)
    {
        var s = _practiceGame;
        if (s == null || s.Done) return;
        var res = rec.Result;
        _practiceLast = s.Record(res.Start.X, res.Start.Z, res.RestPoint.X, res.RestPoint.Z, res.Carry);
        _practiceShotInFlight = true;
    }

    private void OnPracticeBallFinished()
    {
        var s = _practiceGame;
        if (s == null || !_practiceShotInFlight) return;
        _practiceShotInFlight = false;
        var a = _practiceLast;
        UpdatePracticePanel();
        if (a == null) return;
        bool best = s.Best == a;
        string msg = s.Kind == PracticeKind.ClosestToPin
            ? $"Ball {a.Ball}: {DistText(a.Score)} from the pin{(best && a.Ball > 1 ? " · new best" : "")}"
            : a.Counts ? $"Ball {a.Ball}: {DistText(a.Total)}{(best && a.Ball > 1 ? " · new best" : "")}" : $"Ball {a.Ball}: {DistText(a.Total)}, out of the grid";
        if (s.Done)
        {
            var b = s.Best;
            msg = b == null ? "Game over: no ball counted. Enter for a new game."
                : s.Kind == PracticeKind.ClosestToPin ? $"Game over: best {DistText(b.Score)} from the pin (ball {b.Ball}). Enter for a new game."
                : $"Game over: longest {DistText(b.Total)} (ball {b.Ball}). Enter for a new game.";
            GD.Print("---- practice ----\n" + s.ToText(DistText));
        }
        _hud.Toast(msg, s.Done ? 8 : 3);
        SnapEvent("ball", a.Ball);
        if (s.Done && _practiceAuto >= 0) FinishPracticeAutoplay();
    }

    private void UpdatePracticePanel()
    {
        var s = _practiceGame;
        if (s == null) return;
        bool ctp = s.Kind == PracticeKind.ClosestToPin;
        string status = s.Done
            ? "Game over · Enter for a new game"
            : ctp ? $"{s.TargetLabel} green · {DistText(s.TargetDistance())} · ball {s.BallNumber} of {s.Balls}"
                  : $"Ball {s.BallNumber} of {s.Balls} · grid ±{DistText(PracticeSession.GridHalfWidth)}";
        var best = s.Best;
        string big = best == null ? "–" : DistText(best.Score);
        string cap = ctp ? "Closest" : "Longest in the grid";
        var rows = new List<PracticeRow>();
        foreach (var a in s.Attempts)
        {
            string side = Math.Abs(a.Offline) < 0.5 ? "on line" : $"{DistText(Math.Abs(a.Offline))} {(a.Offline > 0 ? "right" : "left")}";
            string detail = ctp ? PracticeSession.FromFlag(a, DistText) : a.Counts ? $"carry {DistText(a.Carry)} · {side}" : $"out of the grid · {side}";
            string value = ctp ? DistText(a.Score) : DistText(a.Total);
            rows.Add(new PracticeRow($"Ball {a.Ball}", detail, value, a == best, a.Counts));
        }
        string foot = s.Attempts.Count == 0
            ? (ctp ? "Hit 10 balls at the flag. Each one scores its distance from the pin; the closest wins." : "Hit 10 drives. The longest total that stops inside the grid wins.")
            : ctp ? $"Average {DistText(s.Average ?? 0)} from the pin" : $"{s.Counting} of {s.Attempts.Count} in the grid{(s.Average is double av ? $" · average {DistText(av)}" : "")}";
        _hud.SetPractice(PracticeSession.Name(s.Kind), status, cap, big, rows, foot + " · P next game");
    }

    private string DistText(double m) => _settings.Imperial ? (m < 27.4 ? $"{m / 0.3048:0} ft" : $"{m / 0.9144:0.0} yd") : $"{m:0.0} m";

    /// <summary>Range keys while a practice game could run: P cycles plain range → closest to the pin → long drive; Enter starts a new game.</summary>
    private bool PracticeKey(InputEventKey k)
    {
        if (k.Echo || RangeWorldNode == null) return false;
        switch (k.Keycode)
        {
            case Key.P:
                if (_practiceGame == null) StartPractice(PracticeKind.ClosestToPin);
                else if (_practiceGame.Kind == PracticeKind.ClosestToPin) StartPractice(PracticeKind.LongDrive);
                else { StopPractice(); _hud.Toast("Practice off: free range", 2.5); }
                return true;
            case Key.Enter or Key.KpEnter when _practiceGame != null:
                StartPractice(_practiceGame.Kind);
                return true;
            default:
                return false;
        }
    }

    // ---------------------------------------------------------------- test bot (--practice … --autoplay N)

    private void TickPractice(double delta)
    {
        var s = _practiceGame;
        if (_practiceAuto < 0 || s == null || s.Done) return;
        if (_ball.Playing || _pending.Count > 0 || _practiceShotInFlight) { _practiceAutoWait = 0; return; }
        _practiceAutoWait += delta;
        if (_practiceAutoWait < 1.2) return;
        _practiceAutoWait = 0;
        if (s.Attempts.Count >= _practiceAuto) { FinishPracticeAutoplay(); return; }
        _pending.Enqueue(s.Kind == PracticeKind.ClosestToPin ? BotApproach(s) : BotDrive());
    }

    private void FinishPracticeAutoplay()
    {
        if (_practiceAuto < 0) return;
        _practiceAuto = -1;
        var s = _practiceGame!;
        if (!s.Done) GD.Print("---- practice ----\n" + s.ToText(DistText));
        GD.Print($"Autoplay done: {s.Attempts.Count} balls");
        SnapEvent("practice", 1);
        GetTree().CreateTimer(2.0).Timeout += () => GetTree().Quit();
    }

    private double Noise(double sd)
    {
        // Gaussian (Box-Muller) so most shots are close and a few are poor.
        double u1 = 1.0 - _practiceRng.NextDouble(), u2 = _practiceRng.NextDouble();
        return sd * Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(2 * Math.PI * u2);
    }

    /// <summary>An approach at the flag: the shortest club that gets there, ball speed solved for the distance, plus a human miss.</summary>
    private ShotData BotApproach(PracticeSession s)
    {
        double dist = s.TargetDistance();
        var flat = new FlatGround(0, Surface.Fairway);
        var club = Clubs.All.Where(c => c.Code != "PT")
            .Select(c => (c, total: _sim.Simulate(LaunchData.FromImperial(c.SpeedMph, c.Vla, 0, c.Spin, 0), flat).Total))
            .Where(x => x.total >= dist * 1.03).OrderBy(x => x.total).Select(x => x.c).FirstOrDefault() ?? Clubs.Get("DR");
        double lo = 5, hi = club.SpeedMph * Units.MphToMps * 1.1;
        for (int i = 0; i < 24; i++)
        {
            double mid = 0.5 * (lo + hi);
            var r = _sim.Simulate(new LaunchData { BallSpeedMps = mid, VerticalLaunchDeg = club.Vla, TotalSpinRpm = club.Spin }, flat);
            if (r.Total < dist) lo = mid; else hi = mid;
        }
        double speed = 0.5 * (lo + hi) * (1 + Noise(0.035));
        double hla = Math.Atan2(s.TargetRight, s.TargetForward) * 180 / Math.PI + Noise(1.6);
        return new ShotData
        {
            Source = InputSource.Simulator, DeviceId = "",
            BallSpeedMps = speed, VerticalLaunchDeg = club.Vla, HorizontalLaunchDeg = hla,
            TotalSpinRpm = club.Spin, SpinAxisDeg = Noise(4),
        };
    }

    /// <summary>A driver swing with a realistic spread of speed, start line and curve.</summary>
    private ShotData BotDrive()
    {
        var dr = Clubs.Get("DR");
        return new ShotData
        {
            Source = InputSource.Simulator, DeviceId = "",
            BallSpeedMps = dr.SpeedMph * (1 + Noise(0.03)) * Units.MphToMps,
            VerticalLaunchDeg = dr.Vla + Noise(1.2), HorizontalLaunchDeg = Noise(2.5),
            TotalSpinRpm = dr.Spin + Noise(300), SpinAxisDeg = Noise(9),
        };
    }
}
