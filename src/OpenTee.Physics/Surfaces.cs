using System;
using System.Collections.Generic;

namespace OpenTee.Physics;

public enum Surface : byte
{
    Fairway = 0,
    Tee = 1,
    FirstCut = 2,
    Rough = 3,
    DeepRough = 4,
    Fringe = 5,
    Green = 6,
    Bunker = 7,
    CartPath = 8,
    Water = 9,
    OutOfBounds = 10,
    Trees = 11,
}

/// <summary>How a surface treats a landing and rolling ball.</summary>
public sealed record SurfaceProperties
{
    /// <summary>Multiplies the impact coefficient of restitution (1 = firm turf).</summary>
    public double BounceScale { get; init; } = 1.0;

    /// <summary>Sliding friction coefficient during an impact.</summary>
    public double ImpactFriction { get; init; } = 0.4;

    /// <summary>Kinetic friction while the ball skids along the surface after landing (decides check and spin-back).</summary>
    public double SlideFriction { get; init; } = 0.25;

    /// <summary>Rolling resistance as a fraction of g (deceleration = value × 9.81 m/s²).</summary>
    public double RollingResistance { get; init; } = 0.12;

    /// <summary>
    /// Extra resistance that grows as the ball slows, fraction of g at rest. Long grass grabs a slow ball.
    /// </summary>
    public double LowSpeedGrab { get; init; } = 0.0;

    /// <summary>How deep a landing ball digs in (scales Penner's crater angle). 0 = concrete, 1 = soft turf.</summary>
    public double Softness { get; init; } = 1.0;

    /// <summary>True when the ball is lost here (penalty) and must stop.</summary>
    public bool IsHazardStop { get; init; }
}

public static class SurfaceTable
{
    // Values are starting points tuned against typical tour roll-outs; course firmness scales them.
    private static readonly Dictionary<Surface, SurfaceProperties> Defaults = new()
    {
        [Surface.Fairway] = new() { BounceScale = 0.90, ImpactFriction = 0.40, RollingResistance = 0.220, LowSpeedGrab = 0.05, Softness = 0.9 },
        [Surface.Tee] = new() { BounceScale = 0.90, ImpactFriction = 0.40, RollingResistance = 0.220, LowSpeedGrab = 0.05, Softness = 0.9 },
        [Surface.FirstCut] = new() { BounceScale = 0.80, ImpactFriction = 0.50, RollingResistance = 0.300, LowSpeedGrab = 0.10, Softness = 1.0 },
        [Surface.Rough] = new() { BounceScale = 0.55, ImpactFriction = 0.60, SlideFriction = 0.45, RollingResistance = 0.320, LowSpeedGrab = 0.30, Softness = 1.2 },
        [Surface.DeepRough] = new() { BounceScale = 0.35, ImpactFriction = 0.70, SlideFriction = 0.60, RollingResistance = 0.600, LowSpeedGrab = 0.60, Softness = 1.4 },
        [Surface.Fringe] = new() { BounceScale = 0.90, ImpactFriction = 0.45, SlideFriction = 0.22, RollingResistance = 0.110, LowSpeedGrab = 0.04, Softness = 1.0 },
        [Surface.Green] = new() { BounceScale = 0.80, ImpactFriction = 0.50, SlideFriction = 0.20, RollingResistance = 0.056, LowSpeedGrab = 0.0, Softness = 1.15 },
        [Surface.Bunker] = new() { BounceScale = 0.10, ImpactFriction = 0.90, SlideFriction = 0.90, RollingResistance = 1.500, LowSpeedGrab = 1.0, Softness = 2.0 },
        [Surface.CartPath] = new() { BounceScale = 1.45, ImpactFriction = 0.30, SlideFriction = 0.35, RollingResistance = 0.040, LowSpeedGrab = 0.0, Softness = 0.1 },
        [Surface.Trees] = new() { BounceScale = 0.45, ImpactFriction = 0.60, RollingResistance = 0.400, LowSpeedGrab = 0.40, Softness = 1.2 },
        [Surface.Water] = new() { BounceScale = 0, ImpactFriction = 1, RollingResistance = 10, Softness = 0, IsHazardStop = true },
        [Surface.OutOfBounds] = new() { BounceScale = 0.6, ImpactFriction = 0.6, RollingResistance = 0.4, Softness = 1, IsHazardStop = false },
    };

    public static SurfaceProperties Get(Surface s) => Defaults[s];

    /// <summary>Green speed in feet on the Stimpmeter → rolling resistance (fraction of g).</summary>
    /// <remarks>The Stimpmeter releases a ball at about 1.83 m/s; deceleration = v²/(2·distance).</remarks>
    public static double RollingResistanceFromStimp(double stimpFeet)
    {
        double d = Math.Max(stimpFeet, 4) * 0.3048;
        return 1.83 * 1.83 / (2 * d) / 9.81;
    }
}

/// <summary>Course conditions that scale every surface.</summary>
public sealed record GroundConditions
{
    /// <summary>0.5 = soft and wet, 1 = normal, 1.5 = firm and fast.</summary>
    public double Firmness { get; init; } = 1.0;

    /// <summary>Green speed in feet.</summary>
    public double StimpFeet { get; init; } = 11.0;

    public static GroundConditions Normal => new();

    public SurfaceProperties Resolve(Surface s)
    {
        var p = SurfaceTable.Get(s);
        double f = Math.Clamp(Firmness, 0.3, 2.0);
        double roll = s == Surface.Green ? SurfaceTable.RollingResistanceFromStimp(StimpFeet) : p.RollingResistance;
        return p with
        {
            BounceScale = p.BounceScale * (0.4 + 0.6 * f),
            Softness = p.Softness / f,
            RollingResistance = s == Surface.Green ? roll : roll / Math.Pow(f, 1.5),
        };
    }
}
