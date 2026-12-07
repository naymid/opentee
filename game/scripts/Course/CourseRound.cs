using System;
using System.Collections.Generic;
using System.Linq;
using OpenTee.Physics;

namespace OpenTee.Game;

public enum OutcomeKind { Normal, Holed, Gimme, Water, PenaltyArea, OutOfBounds, PickedUp }

/// <summary>What one stroke did: how it ends on the scorecard and where the next shot is played from.</summary>
public sealed record StrokeOutcome(OutcomeKind Kind, ShotResult Display, Vec3 NextBall, int Penalty, string Message);

/// <summary>
/// The rules of a stroke-play round on one course, free of rendering: tee and pin of the day, strokes,
/// lie, penalties (water: one stroke and a drop where the ball went in; out of bounds: stroke and distance),
/// gimmes, a pick-up at double par, and the ball dropping into the cup.
/// </summary>
public sealed class CourseRound
{
    public const double CupRadius = 0.054;
    /// <summary>Fastest a ball can cross the centre of the cup and still drop, m/s.</summary>
    public const double CaptureSpeed = 1.6;

    public CourseInfo Info { get; }
    public CourseGround Ground { get; }
    public TeeSet Tees { get; }
    public int[] Scores { get; }
    public (double X, double Z)[] Pins { get; }

    public int HoleIndex { get; private set; }
    public HoleInfo Hole => Info.Holes[HoleIndex];
    public int Strokes { get; private set; }
    public Vec3 Ball { get; private set; }
    public bool OnTee { get; private set; }
    public bool HoleDone { get; private set; }
    public double GimmeM { get; set; } = 0.9;
    public int MaxScore => Hole.Par * 2;

    private Vec3 _previousBall;
    private bool _previousOnTee;

    /// <summary>Holes in this round, in playing order (all of them, or a nine).</summary>
    public IReadOnlyList<int> HoleOrder { get; }

    /// <summary>
    /// <paramref name="holeOrder"/> limits the round to some holes in a given order (a nine); null plays every
    /// hole, starting at <paramref name="startHole"/> and wrapping round.
    /// </summary>
    public CourseRound(CourseInfo info, CourseGround ground, TeeSet tees, int startHole = 1, int pinSeed = -1, IReadOnlyList<int>? holeOrder = null)
    {
        Info = info;
        Ground = ground;
        Tees = tees;
        Scores = new int[info.Holes.Count];
        HoleOrder = holeOrder is { Count: > 0 } ? holeOrder : Enumerable.Range(0, info.Holes.Count).ToArray();
        if (holeOrder is { Count: > 0 }) startHole = holeOrder[0] + 1;
        // Pin of the day: the same for everyone on a given date unless a seed is given.
        int seed = pinSeed >= 0 ? pinSeed : DateTime.Now.DayOfYear;
        Pins = info.Holes.Select((h, i) =>
        {
            if (h.Pins.Count == 0) return (h.Green.X, h.Green.Z);
            var p = h.Pins[(seed + i * 7) % h.Pins.Count];
            return (p[0], p[1]);
        }).ToArray();
        StartHole(Math.Clamp(startHole - 1, 0, info.Holes.Count - 1));
    }

    public (double X, double Z) Pin => Pins[HoleIndex];
    public bool RoundOver => HoleOrder.All(i => Scores[i] > 0);
    public int ToPar => Scores.Select((s, i) => s > 0 ? s - Info.Holes[i].Par : 0).Sum();
    public int TotalStrokes => Scores.Sum();

    public void StartHole(int index)
    {
        HoleIndex = index;
        Strokes = 0;
        HoleDone = false;
        var t = Hole.Tee(Tees);
        Ball = OnGround(t.X, t.Z);
        OnTee = true;
        _previousBall = Ball;
        _previousOnTee = true;
    }

    /// <summary>The next hole not yet finished after this one, or −1 when the round is complete.</summary>
    public int NextHole()
    {
        int at = Math.Max(0, IndexOf(HoleOrder, HoleIndex));
        for (int k = 1; k <= HoleOrder.Count; k++)
        {
            int i = HoleOrder[(at + k) % HoleOrder.Count];
            if (Scores[i] == 0) return i;
        }
        return -1;
    }

    private static int IndexOf(IReadOnlyList<int> list, int v)
    {
        for (int i = 0; i < list.Count; i++) if (list[i] == v) return i;
        return -1;
    }

    // ---------------------------------------------------------------- snapshots (mulligans, scramble)

    /// <summary>Everything a stroke can change on the current hole.</summary>
    public readonly record struct Snapshot(int Strokes, Vec3 Ball, bool OnTee, bool HoleDone, int Score, Vec3 PreviousBall, bool PreviousOnTee);

    public Snapshot Save() => new(Strokes, Ball, OnTee, HoleDone, Scores[HoleIndex], _previousBall, _previousOnTee);

    /// <summary>Puts the hole back exactly as it was when <paramref name="s"/> was saved (same hole only).</summary>
    public void Restore(Snapshot s)
    {
        Strokes = s.Strokes;
        Ball = s.Ball;
        OnTee = s.OnTee;
        HoleDone = s.HoleDone;
        Scores[HoleIndex] = s.Score;
        _previousBall = s.PreviousBall;
        _previousOnTee = s.PreviousOnTee;
    }

    public Vec3 OnGround(double x, double z) => new(x, Ground.HeightAt(x, z), z);

    public Surface Lie => OnTee ? Surface.Tee : Ground.SurfaceAt(Ball.X, Ball.Z);
    public bool OnGreen => !OnTee && Lie == Surface.Green;

    public double DistanceToPin => Horizontal(Ball, Pin.X, Pin.Z);

    private static double Horizontal(Vec3 a, double x, double z) => Math.Sqrt((a.X - x) * (a.X - x) + (a.Z - z) * (a.Z - z));

    // ---------------------------------------------------------------- lie

    /// <summary>How the lie changes a full swing: ball speed and spin factors, and a short description.</summary>
    public static (double speed, double spin, string note) LieEffect(Surface lie, bool putt) => putt ? (1, 1, "") : lie switch
    {
        Surface.FirstCut => (0.99, 0.9, "−1% speed"),
        Surface.Rough => (0.95, 0.65, "−5% speed, less spin"),
        Surface.DeepRough => (0.84, 0.45, "−16% speed, flier spin"),
        Surface.Bunker => (0.92, 0.8, "−8% speed"),
        Surface.Trees => (0.85, 0.7, "−15% speed"),
        _ => (1, 1, ""),
    };

    public LaunchData ApplyLie(LaunchData l)
    {
        bool putt = l.VerticalLaunchDeg < 5 && l.BallSpeedMps < 14;
        var (sp, spin, _) = LieEffect(Lie, putt);
        return l with { BallSpeedMps = l.BallSpeedMps * sp, TotalSpinRpm = l.TotalSpinRpm * spin };
    }

    // ---------------------------------------------------------------- aim

    /// <summary>
    /// Bearing to aim along (degrees, 0 = north, clockwise toward east, matching <see cref="AimedGround"/>):
    /// at the pin when it is within <paramref name="reachM"/>, otherwise at the point on the hole's line
    /// about that far ahead.
    /// </summary>
    public double AutoAim(double reachM)
    {
        var target = AimTarget(reachM);
        return Math.Atan2(target.Z - Ball.Z, target.X - Ball.X) * 180 / Math.PI;
    }

    public (double X, double Z) AimTarget(double reachM)
    {
        double toPin = DistanceToPin;
        if (toPin <= reachM * 1.08 || Hole.Path.Count < 2) return Pin;
        // Walk the hole line from the green back; take the first point within reach that is still ahead.
        var path = Hole.Path.Select(p => (X: p[0], Z: p[1])).ToList();
        path.Add(Pin);
        (double X, double Z) best = Pin;
        double bestScore = double.MaxValue;
        // Sample the polyline every 5 m.
        for (int i = 0; i + 1 < path.Count; i++)
        {
            var a = path[i]; var b = path[i + 1];
            double len = Math.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Z - a.Z) * (b.Z - a.Z));
            int n = Math.Max(1, (int)(len / 5));
            for (int k = 0; k <= n; k++)
            {
                double t = k / (double)n;
                double x = a.X + (b.X - a.X) * t, z = a.Z + (b.Z - a.Z) * t;
                double d = Horizontal(Ball, x, z);
                double remaining = Math.Sqrt((x - Pin.X) * (x - Pin.X) + (z - Pin.Z) * (z - Pin.Z));
                if (remaining >= toPin) continue; // behind the ball
                double score = Math.Abs(d - reachM) + (d > reachM ? 2 * (d - reachM) : 0);
                if (score < bestScore) { bestScore = score; best = (x, z); }
            }
        }
        return best;
    }

    // ---------------------------------------------------------------- resolving a stroke

    public StrokeOutcome Resolve(ShotResult r)
    {
        _previousBall = Ball;
        _previousOnTee = OnTee;
        Strokes++;

        // Into the cup?
        var holed = CupCapture(r);
        if (holed != null)
            return Finish(OutcomeKind.Holed, holed, OnGround(Pin.X, Pin.Z), 0, HoledMessage(Strokes));

        var rest = r.RestPoint;
        Surface restSurface = r.RestSurface;

        if (restSurface == Surface.Water || r.EndedInHazard)
        {
            Vec3 drop = WaterDrop(r);
            return Next(OutcomeKind.Water, r, drop, 1, "Water: one-stroke penalty, drop where it went in");
        }
        byte restLook = Ground.LookAt(rest.X, rest.Z);
        if (Look.IsPenaltyArea(restLook))
        {
            Vec3 drop = BoundaryDrop(r);
            return Next(OutcomeKind.PenaltyArea, r, drop, 1, "Penalty area: one stroke, drop where it left the course");
        }
        if (restSurface == Surface.OutOfBounds || Look.IsOutOfBounds(restLook))
        {
            return Next(OutcomeKind.OutOfBounds, r, _previousBall, 1, "Out of bounds: stroke and distance", keepTee: _previousOnTee);
        }

        var restBall = OnGround(rest.X, rest.Z);
        if (restSurface == Surface.Green && Horizontal(restBall, Pin.X, Pin.Z) <= GimmeM)
        {
            Strokes++;
            return Finish(OutcomeKind.Gimme, r, OnGround(Pin.X, Pin.Z), 0, $"Gimme. {HoledMessage(Strokes)}");
        }
        return Next(OutcomeKind.Normal, r, restBall, 0, "");
    }

    /// <summary>Gives up on the hole: scores double par.</summary>
    public void PickUp()
    {
        if (HoleDone) return;
        Strokes = MaxScore;
        HoleDone = true;
        Scores[HoleIndex] = Strokes;
    }

    private StrokeOutcome Next(OutcomeKind kind, ShotResult r, Vec3 next, int penalty, string msg, bool keepTee = false)
    {
        Strokes += penalty;
        Ball = next;
        OnTee = keepTee;
        if (Strokes >= MaxScore)
        {
            Strokes = MaxScore;
            return Finish(OutcomeKind.PickedUp, r, next, penalty, $"{msg}{(msg.Length > 0 ? ". " : "")}Picked up at {MaxScore} (double par)");
        }
        return new StrokeOutcome(kind, r, next, penalty, msg);
    }

    private StrokeOutcome Finish(OutcomeKind kind, ShotResult r, Vec3 ball, int penalty, string msg)
    {
        Ball = ball;
        HoleDone = true;
        Scores[HoleIndex] = Strokes;
        return new StrokeOutcome(kind, r, ball, penalty, msg);
    }

    private string HoledMessage(int strokes)
    {
        int diff = strokes - Hole.Par;
        if (strokes == 1) return "Hole in one!";
        return diff switch
        {
            <= -3 => "Albatross!",
            -2 => "Eagle!",
            -1 => "Birdie",
            0 => "Par",
            1 => "Bogey",
            2 => "Double bogey",
            _ => $"{strokes} ({diff:+0})",
        };
    }

    /// <summary>
    /// The ball drops if it crosses the cup slowly enough: the allowed speed falls off toward the edge
    /// (a ball catching the lip needs to be nearly dead). Returns the trajectory cut at the cup, or null.
    /// </summary>
    public ShotResult? CupCapture(ShotResult r)
    {
        var tr = r.Trajectory;
        double px = Pin.X, pz = Pin.Z;
        for (int i = 0; i + 1 < tr.Count; i++)
        {
            var a = tr[i]; var b = tr[i + 1];
            if (a.Phase == BallPhase.Flight && b.Phase == BallPhase.Flight) continue;
            // Closest approach of the segment to the pin, horizontally.
            double dx = b.Position.X - a.Position.X, dz = b.Position.Z - a.Position.Z;
            double len2 = dx * dx + dz * dz;
            double t = len2 > 1e-12 ? Math.Clamp(((px - a.Position.X) * dx + (pz - a.Position.Z) * dz) / len2, 0, 1) : 0;
            double cx = a.Position.X + dx * t, cz = a.Position.Z + dz * t;
            double d = Math.Sqrt((cx - px) * (cx - px) + (cz - pz) * (cz - pz));
            if (d >= CupRadius) continue;
            // Only rolling (or nearly) balls drop: a bouncing ball well above the green flies over.
            double groundY = Ground.HeightAt(cx, cz);
            double y = a.Position.Y + (b.Position.Y - a.Position.Y) * t;
            if (y - groundY > Ball_Radius * 3) continue;
            double dt = Math.Max(b.Time - a.Time, 1e-6);
            double speed = Math.Sqrt(len2) / dt;
            double allowed = CaptureSpeed * Math.Sqrt(Math.Max(0, 1 - (d / CupRadius) * (d / CupRadius)));
            if (speed > allowed && i + 2 < tr.Count) continue;

            var cut = new List<TrajectoryPoint>(i + 4);
            for (int k = 0; k <= i; k++) cut.Add(tr[k]);
            double tc = a.Time + dt * t;
            double gy = Ground.HeightAt(px, pz);
            cut.Add(new TrajectoryPoint(tc, new Vec3(px, gy + Ball_Radius, pz), BallPhase.Roll));
            cut.Add(new TrajectoryPoint(tc + 0.12, new Vec3(px, gy - 0.07, pz), BallPhase.Rest));
            var restPt = new Vec3(px, gy - 0.07, pz);
            return r with
            {
                Trajectory = cut,
                RestPoint = restPt,
                Total = Math.Sqrt((px - r.Start.X) * (px - r.Start.X) + (pz - r.Start.Z) * (pz - r.Start.Z)),
                TotalTime = tc + 0.12,
                RestSurface = Surface.Green,
            };
        }
        return null;
    }

    private const double Ball_Radius = 0.02135;

    /// <summary>
    /// Where the ball first touched water, then back along its line toward where it was hit until it is on
    /// dry ground, plus two metres (a simplified lateral/back-on-the-line relief).
    /// </summary>
    private Vec3 WaterDrop(ShotResult r)
    {
        Vec3 entry = r.RestPoint;
        foreach (var p in r.Trajectory)
        {
            if (p.Phase == BallPhase.Flight) continue;
            if (Ground.SurfaceAt(p.Position.X, p.Position.Z) == Surface.Water) { entry = p.Position; break; }
        }
        if (Ground.SurfaceAt(r.LandingPoint.X, r.LandingPoint.Z) == Surface.Water) entry = r.LandingPoint;
        double bx = _previousBall.X - entry.X, bz = _previousBall.Z - entry.Z;
        double len = Math.Sqrt(bx * bx + bz * bz);
        if (len < 0.5) return _previousBall;
        bx /= len; bz /= len;
        for (double s = 0.5; s < len; s += 0.5)
        {
            double x = entry.X + bx * s, z = entry.Z + bz * s;
            if (!Look.Playable(Ground.LookAt(x, z))) continue;
            double s2 = Math.Min(s + 2, len);
            x = entry.X + bx * s2; z = entry.Z + bz * s2;
            if (!Look.Playable(Ground.LookAt(x, z))) { x = entry.X + bx * s; z = entry.Z + bz * s; }
            return OnGround(x, z);
        }
        return _previousBall;
    }

    /// <summary>The last point of the shot still over the course, then two metres back toward where it was hit.</summary>
    private Vec3 BoundaryDrop(ShotResult r)
    {
        Vec3? last = null;
        foreach (var p in r.Trajectory)
            if (Look.Playable(Ground.LookAt(p.Position.X, p.Position.Z))) last = p.Position;
        if (last is not Vec3 cross) return _previousBall;
        double bx = _previousBall.X - cross.X, bz = _previousBall.Z - cross.Z;
        double len = Math.Sqrt(bx * bx + bz * bz);
        if (len < 0.5) return _previousBall;
        bx /= len; bz /= len;
        for (double s = 2; s < len; s += 0.5)
        {
            double x = cross.X + bx * s, z = cross.Z + bz * s;
            if (Look.Playable(Ground.LookAt(x, z))) return OnGround(x, z);
        }
        return _previousBall;
    }
}
