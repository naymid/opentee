using System;

namespace OpenTee.Physics;

/// <summary>A USGA-conforming golf ball.</summary>
public static class Ball
{
    public const double Mass = 0.04593;          // kg (1.62 oz max)
    public const double Diameter = 0.04267;      // m (1.68 in min)
    public const double Radius = Diameter / 2;
    public static readonly double Area = Math.PI * Radius * Radius;
    public static readonly double Inertia = 0.4 * Mass * Radius * Radius; // solid-sphere approximation
    public const double Gravity = 9.80665;
}

/// <summary>
/// Drag and lift for a dimpled ball as functions of Reynolds number and spin ratio S = r·ω / v.
/// The functional forms follow the wind-tunnel literature (Bearman &amp; Harvey 1976, Smits &amp; Smith 1994,
/// Lyu et al. 2018); the constants are calibrated against TrackMan tour averages (see tools/calibrate).
/// </summary>
public sealed record AeroModel
{
    /// <summary>Drag coefficient of a non-spinning ball above the drag crisis.</summary>
    public double CdSupercritical { get; init; } = 0.1908;

    /// <summary>Drag coefficient below the drag crisis (slow ball).</summary>
    public double CdSubcritical { get; init; } = 0.5038;

    /// <summary>Reynolds number at the middle of the drag crisis.</summary>
    public double ReCritical { get; init; } = 68_093;

    /// <summary>Width of the drag-crisis transition in Reynolds number.</summary>
    public double ReTransitionWidth { get; init; } = 8_000;

    /// <summary>Change in supercritical drag per 100,000 Reynolds above 150,000 (drag eases slightly at very high ball speed).</summary>
    public double CdReSlope { get; init; } = 0.0118;

    /// <summary>Extra drag per unit spin ratio.</summary>
    public double CdSpin { get; init; } = 0.4798;

    /// <summary>Extra drag per unit spin ratio squared.</summary>
    public double CdSpin2 { get; init; } = -0.3953;

    /// <summary>Lift slope at low spin ratio: CL = A·S / (1 + B·S).</summary>
    public double ClA { get; init; } = 2.5839;

    /// <summary>Lift saturation: CL = A·S / (1 + B·S).</summary>
    public double ClB { get; init; } = 5.7793;

    /// <summary>Change in lift per 100,000 Reynolds above 150,000.</summary>
    public double ClReSlope { get; init; } = -0.0867;

    /// <summary>Spin decay constant: dω/dt = −SpinDecay · ω · v / r (Smits &amp; Smith form).</summary>
    public double SpinDecay { get; init; } = 0.8e-5;

    public static AeroModel Default => new();

    public double DragCoefficient(double reynolds, double spinRatio)
    {
        double x = (reynolds - ReCritical) / Math.Max(ReTransitionWidth, 1);
        double crisis = 1.0 / (1.0 + Math.Exp(x)); // 1 below the crisis, 0 above it
        double cdHigh = CdSupercritical + CdReSlope * (reynolds - 150_000) / 100_000;
        double cd0 = cdHigh + (CdSubcritical - cdHigh) * crisis;
        // The quadratic is fitted for S up to ~0.6 (wedges); hold it flat beyond so chips stay sensible.
        double sr = Math.Clamp(spinRatio, 0, 0.6);
        return cd0 + CdSpin * sr + CdSpin2 * sr * sr;
    }

    public double LiftCoefficient(double reynolds, double spinRatio)
    {
        double s = Math.Max(spinRatio, 0);
        double reFactor = Math.Max(0.5, 1.0 + ClReSlope * (reynolds - 150_000) / 100_000);
        return reFactor * ClA * s / (1.0 + ClB * s);
    }
}
