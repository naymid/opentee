using System;
using System.Collections.Generic;

namespace OpenTee.Physics;

public enum BallPhase : byte { Flight, Bounce, Roll, Rest }

public readonly record struct TrajectoryPoint(double Time, Vec3 Position, BallPhase Phase);

public sealed record ShotResult
{
    public required IReadOnlyList<TrajectoryPoint> Trajectory { get; init; }
    public required Vec3 Start { get; init; }
    public required Vec3 LandingPoint { get; init; }
    public required Vec3 RestPoint { get; init; }

    /// <summary>Horizontal distance from the start to the first landing, metres.</summary>
    public double Carry { get; init; }
    /// <summary>Distance right (+) or left (−) of the target line at the first landing, metres.</summary>
    public double CarrySide { get; init; }
    /// <summary>Horizontal distance from the start to where the ball stopped, metres.</summary>
    public double Total { get; init; }
    public double TotalSide { get; init; }
    /// <summary>Highest point above the start height, metres.</summary>
    public double Apex { get; init; }
    public double FlightTime { get; init; }
    public double LandingAngleDeg { get; init; }
    public double LandingSpeed { get; init; }
    public double TotalTime { get; init; }
    public Surface LandingSurface { get; init; }
    public Surface RestSurface { get; init; }
    public bool EndedInHazard { get; init; }
}

public sealed record SimulationOptions
{
    /// <summary>Integration step in flight, seconds.</summary>
    public double FlightStep { get; init; } = 0.001;
    /// <summary>Integration step on the ground, seconds.</summary>
    public double GroundStep { get; init; } = 0.002;
    /// <summary>Spacing of the recorded trajectory, seconds (for rendering and replays).</summary>
    public double SampleInterval { get; init; } = 1.0 / 120.0;
    public double MaxTime { get; init; } = 60.0;
    /// <summary>Stop after the first landing (used for carry-only calibration).</summary>
    public bool StopAtLanding { get; init; }
    /// <summary>Normal rebound speed below which the ball stops bouncing and rolls, m/s.</summary>
    public double RollTransitionSpeed { get; init; } = 0.45;
}

/// <summary>
/// Computes a complete shot (flight, bounces, roll) in one call. Deterministic and allocation-light,
/// so the game can show the full result the instant a shot arrives and then animate the samples.
/// </summary>
public sealed class ShotSimulator
{
    public AeroModel Aero { get; }
    public Atmosphere Air { get; }
    public GroundConditions Conditions { get; }
    public SimulationOptions Options { get; }

    private readonly double _rho;
    private readonly double _mu;
    private readonly SurfaceProperties[] _surfaces;

    public ShotSimulator(AeroModel? aero = null, Atmosphere? air = null, GroundConditions? conditions = null, SimulationOptions? options = null)
    {
        Aero = aero ?? AeroModel.Default;
        Air = air ?? Atmosphere.Standard;
        Conditions = conditions ?? GroundConditions.Normal;
        Options = options ?? new SimulationOptions();
        _rho = Air.AirDensity;
        _mu = Air.DynamicViscosity;
        var all = (Surface[])Enum.GetValues(typeof(Surface));
        _surfaces = new SurfaceProperties[all.Length];
        foreach (var s in all) _surfaces[(int)s] = Conditions.Resolve(s);
    }

    public ShotResult Simulate(LaunchData launch, IGround ground, Vec3? start = null)
    {
        Vec3 p0 = start ?? new Vec3(0, ground.HeightAt(0, 0) + Ball.Radius, 0);
        Vec3 pos = p0;
        Vec3 vel = launch.InitialVelocity();
        Vec3 spin = launch.InitialSpin();

        var samples = new List<TrajectoryPoint>(2048) { new(0, pos, BallPhase.Flight) };
        double t = 0, nextSample = Options.SampleInterval;
        double apexY = pos.Y;

        // ---------- Flight ----------
        double dt = Options.FlightStep;
        Vec3 landing = pos;
        double flightTime = 0, landingSpeed = 0, landingAngle = 0;
        bool landed = false;
        while (t < Options.MaxTime)
        {
            var (np, nv, ns) = Rk4(pos, vel, spin, dt, ground);
            double groundH = ground.HeightAt(np.X, np.Z) + Ball.Radius;
            bool descending = nv.Y < 0 || t > 0.05;
            if (np.Y <= groundH && descending && t > 0.01)
            {
                // Interpolate to the contact moment.
                double h0 = pos.Y - (ground.HeightAt(pos.X, pos.Z) + Ball.Radius);
                double h1 = np.Y - groundH;
                double f = h0 - h1 > 1e-12 ? Math.Clamp(h0 / (h0 - h1), 0, 1) : 1;
                pos = pos + (np - pos) * f;
                vel = vel + (nv - vel) * f;
                spin = spin + (ns - spin) * f;
                t += dt * f;
                landed = true;
                break;
            }
            pos = np; vel = nv; spin = ns; t += dt;
            if (pos.Y > apexY) apexY = pos.Y;
            if (t >= nextSample) { samples.Add(new(t, pos, BallPhase.Flight)); nextSample += Options.SampleInterval; }
        }

        landing = pos;
        flightTime = t;
        landingSpeed = vel.Length;
        landingAngle = Math.Atan2(-vel.Y, vel.HorizontalLength) * 180 / Math.PI;
        Surface landingSurface = ground.SurfaceAt(pos.X, pos.Z);
        samples.Add(new(t, pos, BallPhase.Bounce));

        bool hazard = false;
        if (landed && !Options.StopAtLanding)
        {
            hazard = RunGround(ref pos, ref vel, ref spin, ref t, ref nextSample, ground, samples);
        }

        samples.Add(new(t, pos, BallPhase.Rest));
        Vec3 d0 = landing - p0, d1 = pos - p0;
        return new ShotResult
        {
            Trajectory = samples,
            Start = p0,
            LandingPoint = landing,
            RestPoint = pos,
            Carry = d0.HorizontalLength,
            CarrySide = d0.Z,
            Total = d1.HorizontalLength,
            TotalSide = d1.Z,
            Apex = apexY - p0.Y,
            FlightTime = flightTime,
            LandingAngleDeg = landingAngle,
            LandingSpeed = landingSpeed,
            TotalTime = t,
            LandingSurface = landingSurface,
            RestSurface = ground.SurfaceAt(pos.X, pos.Z),
            EndedInHazard = hazard,
        };
    }

    // ------------------------------------------------------------------ flight

    private (Vec3 acc, Vec3 spinDot) Derivatives(Vec3 pos, Vec3 vel, Vec3 spin, IGround ground)
    {
        double hag = pos.Y - ground.HeightAt(pos.X, pos.Z);
        Vec3 vr = vel - Air.WindAt(hag);
        double speed = vr.Length;
        Vec3 acc = new(0, -Ball.Gravity, 0);
        if (speed < 1e-6) return (acc, Vec3.Zero);

        double omega = spin.Length;
        double re = _rho * speed * Ball.Diameter / _mu;
        double s = Ball.Radius * omega / speed;
        double q = 0.5 * _rho * Ball.Area * speed * speed / Ball.Mass;

        Vec3 dragDir = vr / -speed;
        acc += dragDir * (q * Aero.DragCoefficient(re, s));

        if (omega > 1e-6)
        {
            Vec3 liftDir = Vec3.Cross(spin, vr).Normalized();
            acc += liftDir * (q * Aero.LiftCoefficient(re, s));
        }

        Vec3 spinDot = spin * (-Aero.SpinDecay * speed / Ball.Radius);
        return (acc, spinDot);
    }

    private (Vec3 p, Vec3 v, Vec3 w) Rk4(Vec3 p, Vec3 v, Vec3 w, double h, IGround g)
    {
        var (a1, s1) = Derivatives(p, v, w, g);
        Vec3 p2 = p + v * (h / 2), v2 = v + a1 * (h / 2), w2 = w + s1 * (h / 2);
        var (a2, s2) = Derivatives(p2, v2, w2, g);
        Vec3 p3 = p + v2 * (h / 2), v3 = v + a2 * (h / 2), w3 = w + s2 * (h / 2);
        var (a3, s3) = Derivatives(p3, v3, w3, g);
        Vec3 p4 = p + v3 * h, v4 = v + a3 * h, w4 = w + s3 * h;
        var (a4, s4) = Derivatives(p4, v4, w4, g);

        Vec3 np = p + (v + 2 * v2 + 2 * v3 + v4) * (h / 6);
        Vec3 nv = v + (a1 + 2 * a2 + 2 * a3 + a4) * (h / 6);
        Vec3 nw = w + (s1 + 2 * s2 + 2 * s3 + s4) * (h / 6);
        return (np, nv, nw);
    }

    // ------------------------------------------------------------------ ground

    /// <summary>Penner's coefficient of restitution for turf as a function of normal impact speed (m/s).</summary>
    public static double PennerRestitution(double normalSpeed)
    {
        double v = Math.Abs(normalSpeed);
        return v <= 20 ? 0.510 - 0.0375 * v + 0.000903 * v * v : 0.120;
    }

    /// <summary>Returns true when the ball finished in a hazard (water).</summary>
    private bool RunGround(ref Vec3 pos, ref Vec3 vel, ref Vec3 spin, ref double t, ref double nextSample, IGround ground, List<TrajectoryPoint> samples)
    {
        const int maxBounces = 30;
        int bounces = 0;
        double dtAir = Options.FlightStep;

        // Bounce until the rebound is too small, then roll.
        while (bounces < maxBounces && t < Options.MaxTime)
        {
            Surface surf = ground.SurfaceAt(pos.X, pos.Z);
            var props = _surfaces[(int)surf];
            if (props.IsHazardStop) return true;

            Vec3 n = ground.NormalAt(pos.X, pos.Z);
            Bounce(ref vel, ref spin, n, props);
            bounces++;

            double vnOut = Vec3.Dot(vel, n);
            if (vnOut < Options.RollTransitionSpeed) break;

            // Short hop through the air.
            pos = pos + n * 1e-4;
            while (t < Options.MaxTime)
            {
                var (np, nv, ns) = Rk4(pos, vel, spin, dtAir, ground);
                double gh = ground.HeightAt(np.X, np.Z) + Ball.Radius;
                if (np.Y <= gh && nv.Y < 0)
                {
                    np = new Vec3(np.X, gh, np.Z);
                    pos = np; vel = nv; spin = ns; t += dtAir;
                    break;
                }
                pos = np; vel = nv; spin = ns; t += dtAir;
                if (t >= nextSample) { samples.Add(new(t, pos, BallPhase.Bounce)); nextSample += Options.SampleInterval; }
            }
        }

        return Roll(ref pos, ref vel, ref spin, ref t, ref nextSample, ground, samples);
    }

    private void Bounce(ref Vec3 vel, ref Vec3 spin, Vec3 n, SurfaceProperties props)
    {
        double vnIn = -Vec3.Dot(vel, n);
        if (vnIn <= 0) return;

        // Penner: the ball digs a small crater, so it effectively hits a surface tilted back toward it.
        Vec3 vt = vel + n * vnIn;
        double speed = vel.Length;
        double impactAngle = Math.Atan2(vnIn, vt.Length) * 180 / Math.PI;
        double craterDeg = 15.4 * (speed / 18.6) * (impactAngle / 44.4) * props.Softness;
        // Penner fitted the crater angle for moderate landings; past ~14° it turns every high-spin wedge into a big spin-back.
        craterDeg = Math.Clamp(craterDeg, 0, 14);
        Vec3 nEff = n;
        if (vt.Length > 1e-6 && craterDeg > 0)
        {
            double c = craterDeg * Math.PI / 180;
            nEff = (n * Math.Cos(c) - vt.Normalized() * Math.Sin(c)).Normalized();
        }

        double vn = -Vec3.Dot(vel, nEff);
        if (vn <= 0) { nEff = n; vn = vnIn; }
        Vec3 vtan = vel + nEff * vn;

        double e = PennerRestitution(vn) * props.BounceScale;
        e = Math.Clamp(e, 0, 0.95);

        // Tangential impulse from friction, limited to what it takes to reach rolling.
        Vec3 rc = nEff * -Ball.Radius;
        Vec3 vc = vtan + Vec3.Cross(spin, rc);
        vc = vc - nEff * Vec3.Dot(vc, nEff);
        double vcLen = vc.Length;
        double jn = Ball.Mass * (1 + e) * vn;
        Vec3 jt = Vec3.Zero;
        if (vcLen > 1e-9)
        {
            double jRoll = 2.0 / 7.0 * Ball.Mass * vcLen;
            double jMag = Math.Min(props.ImpactFriction * jn, jRoll);
            jt = vc / vcLen * -jMag;
        }

        vel = vtan + jt / Ball.Mass + nEff * (e * vn);
        spin = spin + Vec3.Cross(rc, jt) / Ball.Inertia;
    }

    private bool Roll(ref Vec3 pos, ref Vec3 vel, ref Vec3 spin, ref double t, ref double nextSample, IGround ground, List<TrajectoryPoint> samples)
    {
        double dt = Options.GroundStep;
        double g = Ball.Gravity;
        while (t < Options.MaxTime)
        {
            Surface surf = ground.SurfaceAt(pos.X, pos.Z);
            var props = _surfaces[(int)surf];
            if (props.IsHazardStop) return true;

            Vec3 n = ground.NormalAt(pos.X, pos.Z);
            vel = vel - n * Vec3.Dot(vel, n);
            double cos = Math.Max(n.Y, 0.05);
            Vec3 gTan = new Vec3(0, -g, 0) - n * Vec3.Dot(new Vec3(0, -g, 0), n);

            Vec3 rc = n * -Ball.Radius;
            Vec3 vc = vel + Vec3.Cross(spin, rc);
            vc = vc - n * Vec3.Dot(vc, n);
            double speed = vel.Length;

            if (vc.Length > 0.05)
            {
                // Sliding: kinetic friction fights the contact-point velocity and spins the ball up or down.
                Vec3 fDir = vc.Normalized() * -1;
                double fMag = props.SlideFriction * Ball.Mass * g * cos;
                Vec3 acc = gTan + fDir * (fMag / Ball.Mass);
                Vec3 alpha = Vec3.Cross(rc, fDir * fMag) / Ball.Inertia;
                vel = vel + acc * dt;
                spin = spin + alpha * dt;
            }
            else
            {
                // Pure rolling: 5/7 of the downhill pull, minus rolling resistance along the motion.
                double resist = (props.RollingResistance + props.LowSpeedGrab * Math.Max(0, 1 - speed / 1.5)) * g * cos;
                Vec3 downhill = gTan * (5.0 / 7.0);
                if (speed < 0.03)
                {
                    if (downhill.Length <= resist) { vel = Vec3.Zero; break; }
                    vel = vel + downhill * dt;
                }
                else
                {
                    Vec3 dir = vel / speed;
                    Vec3 acc = downhill - dir * resist;
                    Vec3 nv = vel + acc * dt;
                    // Resistance can stop the ball but never reverse it within one step.
                    if (Vec3.Dot(nv, dir) < 0 && downhill.Length <= resist) { vel = Vec3.Zero; break; }
                    vel = nv;
                }
                spin = Vec3.Cross(n, vel) / Ball.Radius;
            }

            Vec3 np = pos + vel * dt;
            np = new Vec3(np.X, ground.HeightAt(np.X, np.Z) + Ball.Radius, np.Z);
            pos = np;
            t += dt;
            if (t >= nextSample) { samples.Add(new(t, pos, BallPhase.Roll)); nextSample += Options.SampleInterval; }
        }
        return Conditions.Resolve(ground.SurfaceAt(pos.X, pos.Z)).IsHazardStop;
    }
}
