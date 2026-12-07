using System;
using OpenTee.Physics;

namespace OpenTee.Input;

/// <summary>Which listener a shot came through.</summary>
public enum InputSource { OpenConnect, E6, FlightRelay, OpenGolfSim, Simulator, Bluetooth }

/// <summary>
/// One shot from any launch monitor, normalised to SI units and one sign convention:
/// positive HLA / spin axis / side spin / path / face = to the right of the target line, seen from behind the ball.
/// </summary>
public sealed record ShotData
{
    public InputSource Source { get; init; }
    public string DeviceId { get; init; } = "";
    public int ShotNumber { get; init; }
    public DateTimeOffset ReceivedAt { get; init; } = DateTimeOffset.UtcNow;

    // Ball
    public double BallSpeedMps { get; init; }
    public double VerticalLaunchDeg { get; init; }
    public double HorizontalLaunchDeg { get; init; }
    public double TotalSpinRpm { get; init; }
    public double SpinAxisDeg { get; init; }
    public double BackSpinRpm => TotalSpinRpm * Math.Cos(SpinAxisDeg * Math.PI / 180);
    public double SideSpinRpm => TotalSpinRpm * Math.Sin(SpinAxisDeg * Math.PI / 180);
    /// <summary>Carry the device itself reported, metres, if any (shown for comparison only).</summary>
    public double? DeviceCarryM { get; init; }
    /// <summary>False when the device says it estimated spin rather than measuring it; null when unknown.</summary>
    public bool? SpinMeasured { get; init; }

    // Club (all optional)
    public double? ClubSpeedMps { get; init; }
    public double? ClubPathDeg { get; init; }
    public double? FaceToTargetDeg { get; init; }
    public double? AttackAngleDeg { get; init; }
    public double? DynamicLoftDeg { get; init; }

    /// <summary>True for a putting stroke (putter selected, or flagged by the device).</summary>
    public bool IsPutt { get; init; }

    public LaunchData ToLaunchData() => new()
    {
        BallSpeedMps = BallSpeedMps,
        VerticalLaunchDeg = VerticalLaunchDeg,
        HorizontalLaunchDeg = HorizontalLaunchDeg,
        TotalSpinRpm = TotalSpinRpm,
        SpinAxisDeg = SpinAxisDeg,
    };

    /// <summary>Rejects values no real golf shot produces (sensor glitches, unit mix-ups).</summary>
    public bool IsPlausible(out string reason)
    {
        if (double.IsNaN(BallSpeedMps) || BallSpeedMps <= 0.2) { reason = "ball speed missing or zero"; return false; }
        if (BallSpeedMps > 100) { reason = $"ball speed {BallSpeedMps:0.0} m/s is above any real shot"; return false; }
        if (VerticalLaunchDeg < -15 || VerticalLaunchDeg > 75) { reason = $"launch angle {VerticalLaunchDeg:0.0}° out of range"; return false; }
        if (Math.Abs(HorizontalLaunchDeg) > 45) { reason = $"direction {HorizontalLaunchDeg:0.0}° out of range"; return false; }
        if (TotalSpinRpm < 0 || TotalSpinRpm > 15000) { reason = $"spin {TotalSpinRpm:0} rpm out of range"; return false; }
        reason = "";
        return true;
    }
}

/// <summary>Launch monitor status flags (from heartbeats and ready messages).</summary>
public sealed record DeviceStatus(InputSource Source, string DeviceId, bool Connected, bool? Ready, bool? BallDetected);

public static class Units
{
    public const double MphToMps = 0.44704;
    public const double KphToMps = 1 / 3.6;
    public const double FpsToMps = 0.3048;
    public const double YardsToM = 0.9144;
    public const double FeetToM = 0.3048;
}
