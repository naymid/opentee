using System;

namespace OpenTee.Physics;

/// <summary>
/// Ball launch conditions, SI units. Sign conventions (right-handed golfer view):
/// HLA positive = starts right of target; SpinAxis positive = axis tilted right = ball curves right (fade/slice).
/// </summary>
public sealed record LaunchData
{
    public double BallSpeedMps { get; init; }
    public double VerticalLaunchDeg { get; init; }
    public double HorizontalLaunchDeg { get; init; }
    public double TotalSpinRpm { get; init; }
    public double SpinAxisDeg { get; init; }

    public const double MphToMps = 0.44704;
    public const double YardsToMetres = 0.9144;

    public static LaunchData FromImperial(double ballSpeedMph, double vlaDeg, double hlaDeg, double totalSpinRpm, double spinAxisDeg) => new()
    {
        BallSpeedMps = ballSpeedMph * MphToMps,
        VerticalLaunchDeg = vlaDeg,
        HorizontalLaunchDeg = hlaDeg,
        TotalSpinRpm = totalSpinRpm,
        SpinAxisDeg = spinAxisDeg,
    };

    public double BackSpinRpm => TotalSpinRpm * Math.Cos(SpinAxisDeg * Math.PI / 180);
    public double SideSpinRpm => TotalSpinRpm * Math.Sin(SpinAxisDeg * Math.PI / 180);

    public static LaunchData FromBackAndSideSpin(double ballSpeedMps, double vlaDeg, double hlaDeg, double backSpinRpm, double sideSpinRpm) => new()
    {
        BallSpeedMps = ballSpeedMps,
        VerticalLaunchDeg = vlaDeg,
        HorizontalLaunchDeg = hlaDeg,
        TotalSpinRpm = Math.Sqrt(backSpinRpm * backSpinRpm + sideSpinRpm * sideSpinRpm),
        SpinAxisDeg = Math.Atan2(sideSpinRpm, backSpinRpm) * 180 / Math.PI,
    };

    public Vec3 InitialVelocity()
    {
        double v = BallSpeedMps;
        double vla = VerticalLaunchDeg * Math.PI / 180;
        double hla = HorizontalLaunchDeg * Math.PI / 180;
        return new Vec3(v * Math.Cos(vla), v * Math.Sin(vla), 0).RotateAroundY(hla);
    }

    /// <summary>Spin vector in rad/s. Pure backspin points along the ball's right-hand axis.</summary>
    public Vec3 InitialSpin()
    {
        Vec3 dir = InitialVelocity().Normalized();
        if (dir.LengthSquared < 1e-12) return Vec3.Zero;
        Vec3 right = Vec3.Cross(dir, Vec3.UnitY).Normalized();
        if (right.LengthSquared < 1e-12) right = Vec3.UnitZ;
        Vec3 upPerp = Vec3.Cross(right, dir).Normalized();
        double tilt = SpinAxisDeg * Math.PI / 180;
        Vec3 axis = right * Math.Cos(tilt) - upPerp * Math.Sin(tilt);
        double omega = TotalSpinRpm * 2 * Math.PI / 60;
        return axis * omega;
    }
}
