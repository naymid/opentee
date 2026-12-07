using System;
using System.Collections.Generic;
using Godot;
using OpenTee.Physics;

namespace OpenTee.Game;

/// <summary>A target green on the range, in physics coordinates (metres).</summary>
public sealed record TargetGreen(double Forward, double Right, double Radius, string Label, Color Flag)
{
    private double[]? _wobble;

    /// <summary>Outline multiplier at an angle (radians, 0 = toward the target, positive = right), so greens aren't circles.</summary>
    public double Shape(double angle)
    {
        if (_wobble == null)
        {
            var rnd = new Random(Label.Length * 7919 + Label[0] * 31 + (int)Radius);
            _wobble = new[] { rnd.NextDouble() * Math.Tau, rnd.NextDouble() * Math.Tau, rnd.NextDouble() * Math.Tau };
        }
        return 1 + 0.07 * Math.Sin(2 * angle + _wobble[0]) + 0.04 * Math.Sin(3 * angle + _wobble[1]) + 0.03 * Math.Sin(5 * angle + _wobble[2]);
    }

    /// <summary>Distance from the centre as a fraction of the shaped outline (plus <paramref name="extra"/> metres): below 1 = inside.</summary>
    public double RelativeDistance(double f, double r, double extra = 0)
    {
        double df = f - Forward, dr = r - Right;
        double d = Math.Sqrt(df * df + dr * dr);
        return d / (Radius * Shape(Math.Atan2(dr, df)) + extra);
    }
}

/// <summary>
/// The range's shape, shared by the physics (ball contact) and the terrain mesh, so the ball always
/// lands on exactly the ground you see. Flat mowed range, domed target greens, rough at the sides,
/// rolling hills and distant ridges outside.
/// </summary>
public sealed class RangeGround : IGround
{
    public const double RangeStart = -40, RangeEnd = 380, RangeHalfWidth = 95;
    public const double FairwayHalfWidth = 70, FairwayStart = -15, FairwayEnd = 330;
    public const double GreenDome = 0.28;
    public const double FringeWidth = 1.2;
    /// <summary>Turf apron drawn around each fringe so the green blends into the terrain mesh.</summary>
    public const double ApronWidth = 8;

    public IReadOnlyList<TargetGreen> Greens { get; }

    private readonly FastNoiseLite _near = new() { NoiseType = FastNoiseLite.NoiseTypeEnum.Simplex, Seed = 7, Frequency = 1f / 170f, FractalOctaves = 3 };
    private readonly FastNoiseLite _far = new() { NoiseType = FastNoiseLite.NoiseTypeEnum.Simplex, Seed = 19, Frequency = 1f / 900f, FractalOctaves = 4 };

    public RangeGround(IReadOnlyList<TargetGreen> greens) => Greens = greens;

    /// <summary>Distance outside the flat range rectangle (0 inside).</summary>
    private static double Outside(double f, double r)
    {
        double dx = Math.Max(Math.Max(RangeStart - f, f - RangeEnd), 0);
        double dz = Math.Max(Math.Abs(r) - RangeHalfWidth, 0);
        return Math.Sqrt(dx * dx + dz * dz);
    }

    private static double Smooth(double a, double b, double x)
    {
        double t = Math.Clamp((x - a) / (b - a), 0, 1);
        return t * t * (3 - 2 * t);
    }

    public double HeightAt(double f, double r)
    {
        double d = Outside(f, r);
        double h = 0;
        if (d > 0)
        {
            double n1 = 0.5 + 0.5 * _near.GetNoise2D((float)f, (float)r);
            double n2 = 0.5 + 0.5 * _far.GetNoise2D((float)f, (float)r);
            h = Smooth(0, 70, d) * (3 + 11 * n1) + Smooth(250, 1800, d) * (35 + 140 * n2 * n2);
        }
        foreach (var g in Greens)
        {
            double q = g.RelativeDistance(f, r);
            q *= q;
            if (q < 1) h += GreenDome * (1 - q) * (1 - q);
        }
        return h;
    }

    public Vec3 NormalAt(double f, double r)
    {
        const double e = 0.25;
        double hx = (HeightAt(f + e, r) - HeightAt(f - e, r)) / (2 * e);
        double hz = (HeightAt(f, r + e) - HeightAt(f, r - e)) / (2 * e);
        double len = Math.Sqrt(hx * hx + 1 + hz * hz);
        return new Vec3(-hx / len, 1 / len, -hz / len);
    }

    public Surface SurfaceAt(double f, double r)
    {
        foreach (var g in Greens)
        {
            if (g.RelativeDistance(f, r) < 1) return Surface.Green;
            if (g.RelativeDistance(f, r, FringeWidth) < 1) return Surface.Fringe;
        }
        if (Math.Abs(r) < FairwayHalfWidth && f > FairwayStart && f < FairwayEnd) return Surface.Fairway;
        return Outside(f, r) > 60 ? Surface.DeepRough : Surface.Rough;
    }

    public static IReadOnlyList<TargetGreen> DefaultGreens()
    {
        const double yd = 0.9144;
        return new[]
        {
            new TargetGreen(50 * yd, -7, 7, "50", new Color(1.00f, 0.84f, 0.10f)),
            new TargetGreen(100 * yd, 11, 9, "100", new Color(0.90f, 0.20f, 0.15f)),
            new TargetGreen(150 * yd, -16, 11, "150", new Color(1.00f, 1.00f, 1.00f)),
            new TargetGreen(200 * yd, 12, 13, "200", new Color(0.20f, 0.45f, 0.95f)),
            new TargetGreen(250 * yd, -6, 15, "250", new Color(0.90f, 0.20f, 0.15f)),
            new TargetGreen(300 * yd, 18, 16, "300", new Color(1.00f, 0.84f, 0.10f)),
        };
    }
}
