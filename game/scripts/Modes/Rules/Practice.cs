using System;
using System.Collections.Generic;
using System.Linq;

namespace OpenTee.Rules;

// Pure C#: no Godot here (tests/OpenTee.Modes.Tests compiles this folder directly).

public enum PracticeKind { ClosestToPin, LongDrive }

/// <summary>
/// One ball of a practice game. <see cref="Offline"/> is metres right (+) of the centre line; for closest to the pin,
/// <see cref="Long"/> and <see cref="Side"/> place the ball against the flag along the line from the tee (long +, right +).
/// </summary>
public sealed record PracticeAttempt(int Ball, double Carry, double Total, double Offline, double Score, bool Counts, string Note, double Long = 0, double Side = 0);

/// <summary>
/// A ten-ball practice game on the range. Closest to the pin: one target green, each ball scored by how far it
/// finished from the flag (lower is better). Long drive: the longest total distance of a ball that finished
/// inside the grid (the fairway), ±<see cref="GridHalfWidth"/> metres of the centre line.
/// </summary>
public sealed class PracticeSession
{
    /// <summary>Half the width of the long-drive grid, metres (50 m ≈ 55 yd wide).</summary>
    public const double GridHalfWidth = 25;

    public PracticeKind Kind { get; }
    public int Balls { get; }
    /// <summary>Target flag (closest to the pin), range coordinates in metres.</summary>
    public double TargetForward { get; }
    public double TargetRight { get; }
    public string TargetLabel { get; }
    public List<PracticeAttempt> Attempts { get; } = new();

    public PracticeSession(PracticeKind kind, int balls = 10, double targetForward = 0, double targetRight = 0, string targetLabel = "")
    {
        Kind = kind;
        Balls = Math.Max(1, balls);
        TargetForward = targetForward;
        TargetRight = targetRight;
        TargetLabel = targetLabel;
    }

    public bool Done => Attempts.Count >= Balls;
    public int BallNumber => Math.Min(Attempts.Count + 1, Balls);

    /// <summary>Distance from the start to the target flag, metres.</summary>
    public double TargetDistance(double startForward = 0, double startRight = 0) => Hypot(TargetForward - startForward, TargetRight - startRight);

    /// <summary>
    /// Scores one ball. <paramref name="startForward"/>/<paramref name="startRight"/> is where it was hit from,
    /// <paramref name="restForward"/>/<paramref name="restRight"/> where it stopped. Ignored once the game is done.
    /// </summary>
    public PracticeAttempt? Record(double startForward, double startRight, double restForward, double restRight, double carry)
    {
        if (Done) return null;
        int ball = Attempts.Count + 1;
        double total = Hypot(restForward - startForward, restRight - startRight);
        double offline = restRight - startRight;
        PracticeAttempt a;
        if (Kind == PracticeKind.ClosestToPin)
        {
            double df = restForward - TargetForward, dr = restRight - TargetRight;
            double len = Math.Max(1e-9, TargetDistance(startForward, startRight));
            double uf = (TargetForward - startForward) / len, ur = (TargetRight - startRight) / len;
            a = new PracticeAttempt(ball, carry, total, offline, Hypot(df, dr), true, "", df * uf + dr * ur, -df * ur + dr * uf);
        }
        else
        {
            bool inGrid = Math.Abs(offline) <= GridHalfWidth;
            a = new PracticeAttempt(ball, carry, total, offline, total, inGrid, inGrid ? "" : "Out of the grid");
        }
        Attempts.Add(a);
        return a;
    }

    /// <summary>The best ball so far (closest, or longest in the grid), or null.</summary>
    public PracticeAttempt? Best
    {
        get
        {
            var counting = Attempts.Where(a => a.Counts).ToList();
            if (counting.Count == 0) return null;
            return Kind == PracticeKind.ClosestToPin ? counting.MinBy(a => a.Score) : counting.MaxBy(a => a.Score);
        }
    }

    /// <summary>Average of the balls that count (closest to the pin: every ball; long drive: balls in the grid).</summary>
    public double? Average
    {
        get
        {
            var counting = Attempts.Where(a => a.Counts).ToList();
            return counting.Count == 0 ? null : counting.Average(a => a.Score);
        }
    }

    public int Counting => Attempts.Count(a => a.Counts);

    public static string Name(PracticeKind k) => k == PracticeKind.ClosestToPin ? "Closest to the pin" : "Long drive";

    public static bool TryParse(string s, out PracticeKind k)
    {
        switch (s.Trim().ToLowerInvariant().Replace("-", "").Replace("_", "").Replace(" ", ""))
        {
            case "ctp": case "closest": case "closesttopin": case "closesttothepin": k = PracticeKind.ClosestToPin; return true;
            case "ld": case "long": case "longdrive": case "drive": k = PracticeKind.LongDrive; return true;
            default: k = PracticeKind.ClosestToPin; return false;
        }
    }

    /// <summary>A plain-text result, for the console.</summary>
    public string ToText(Func<double, string> dist)
    {
        var lines = new List<string>();
        string head = Kind == PracticeKind.ClosestToPin ? $"{Name(Kind)} · target {TargetLabel} ({dist(TargetDistance())})" : $"{Name(Kind)} · grid ±{dist(GridHalfWidth)}";
        lines.Add(head);
        foreach (var a in Attempts)
        {
            string s = Kind == PracticeKind.ClosestToPin
                ? $"  Ball {a.Ball,2}: {dist(a.Score),8} from the pin ({FromFlag(a, dist)}; carry {dist(a.Carry)}, total {dist(a.Total)})"
                : $"  Ball {a.Ball,2}: total {dist(a.Total),8}, carry {dist(a.Carry)}, {Side(a.Offline, dist)}{(a.Counts ? "" : " · out of the grid, no score")}";
            lines.Add(s);
        }
        var best = Best;
        if (best == null) lines.Add("Best: none (no ball counted)");
        else lines.Add(Kind == PracticeKind.ClosestToPin
            ? $"Best: ball {best.Ball}, {dist(best.Score)} from the pin · average {dist(Average ?? 0)} over {Counting} balls"
            : $"Best: ball {best.Ball}, {dist(best.Score)} (carry {dist(best.Carry)}) · {Counting} of {Attempts.Count} in the grid, average {dist(Average ?? 0)}");
        return string.Join("\n", lines);
    }

    /// <summary>Where a closest-to-the-pin ball finished against the flag: "4 yd long, 2 yd left".</summary>
    public static string FromFlag(PracticeAttempt a, Func<double, string> dist)
    {
        string l = Math.Abs(a.Long) < 0.5 ? "pin high" : $"{dist(Math.Abs(a.Long))} {(a.Long > 0 ? "long" : "short")}";
        string s = Math.Abs(a.Side) < 0.5 ? "on line" : $"{dist(Math.Abs(a.Side))} {(a.Side > 0 ? "right" : "left")}";
        return $"{l}, {s}";
    }

    private static string Side(double offline, Func<double, string> dist) =>
        Math.Abs(offline) < 0.5 ? "on line" : $"{dist(Math.Abs(offline))} {(offline > 0 ? "right" : "left")}";

    private static double Hypot(double a, double b) => Math.Sqrt(a * a + b * b);
}
