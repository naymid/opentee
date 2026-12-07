using Godot;
using OpenTee.Physics;

namespace OpenTee.Game;

/// <summary>
/// Physics frame: X = toward the target, Y = up, Z = golfer's right.
/// Godot frame used by the game: -Z = toward the target, Y = up, +X = right.
/// </summary>
public static class Coords
{
    public static Vector3 ToGodot(Vec3 p) => new((float)p.Z, (float)p.Y, (float)-p.X);
    public static Vector3 ToGodot(double forward, double up, double right) => new((float)right, (float)up, (float)-forward);
    public static Vec3 ToPhysics(Vector3 g) => new(-g.Z, g.Y, g.X);

    public static readonly Vector3 Forward = new(0, 0, -1);
    public static readonly Vector3 Right = new(1, 0, 0);
}

/// <summary>Display units. Physics is always SI; only the HUD converts.</summary>
public sealed class UnitFormat
{
    public bool Imperial { get; set; } = true;

    public string Dist(double m) => Imperial ? $"{m / 0.9144:0.0}" : $"{m:0.0}";
    public string DistUnit => Imperial ? "yd" : "m";
    public string Height(double m) => Imperial ? $"{m / 0.3048:0}" : $"{m:0.0}";
    public string HeightUnit => Imperial ? "ft" : "m";
    public string Speed(double mps) => Imperial ? $"{mps / 0.44704:0.0}" : $"{mps * 3.6:0.0}";
    public string SpeedUnit => Imperial ? "mph" : "km/h";

    /// <summary>Signed side distance: "12.3 R" / "4.0 L".</summary>
    public string Side(double m)
    {
        double v = Imperial ? m / 0.9144 : m;
        if (System.Math.Abs(v) < 0.05) return "0.0";
        return $"{System.Math.Abs(v):0.0} {(v > 0 ? "R" : "L")}";
    }

    public static string Angle(double deg, bool signedLr = false)
    {
        if (!signedLr) return $"{deg:0.0}";
        if (System.Math.Abs(deg) < 0.05) return "0.0";
        return $"{System.Math.Abs(deg):0.0} {(deg > 0 ? "R" : "L")}";
    }
}
