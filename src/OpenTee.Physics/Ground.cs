using System;

namespace OpenTee.Physics;

/// <summary>
/// What the ball can land on. A course implements this from its heightmap and surface map;
/// the range uses <see cref="FlatGround"/>. Coordinates are in the physics frame (metres).
/// </summary>
public interface IGround
{
    double HeightAt(double x, double z);
    Vec3 NormalAt(double x, double z);
    Surface SurfaceAt(double x, double z);
}

public sealed class FlatGround : IGround
{
    private readonly double _height;
    private readonly Surface _surface;

    public FlatGround(double height = 0, Surface surface = Surface.Fairway)
    {
        _height = height;
        _surface = surface;
    }

    public double HeightAt(double x, double z) => _height;
    public Vec3 NormalAt(double x, double z) => Vec3.UnitY;
    public Surface SurfaceAt(double x, double z) => _surface;
}

/// <summary>A constant slope, for tests and putting practice. Rises by <paramref name="riseX"/> per metre in X and <paramref name="riseZ"/> per metre in Z.</summary>
public sealed class PlaneGround : IGround
{
    private readonly double _h0, _riseX, _riseZ;
    private readonly Surface _surface;
    private readonly Vec3 _normal;

    public PlaneGround(double riseX, double riseZ, Surface surface = Surface.Green, double h0 = 0)
    {
        _h0 = h0; _riseX = riseX; _riseZ = riseZ; _surface = surface;
        _normal = new Vec3(-riseX, 1, -riseZ).Normalized();
    }

    public double HeightAt(double x, double z) => _h0 + _riseX * x + _riseZ * z;
    public Vec3 NormalAt(double x, double z) => _normal;
    public Surface SurfaceAt(double x, double z) => _surface;
}

/// <summary>
/// Shows a world ground in a shot's own frame, so a shot aimed in any direction can be simulated with the
/// simulator's fixed "+X is forward" convention. The shot frame's origin is <c>(OriginX, OriginZ)</c> in the world and
/// its +X points <see cref="AimDeg"/> degrees from world +X toward world +Z (clockwise seen from above).
/// </summary>
public sealed class AimedGround : IGround
{
    public IGround World { get; }
    public double OriginX { get; }
    public double OriginZ { get; }
    public double AimDeg { get; }
    private readonly double _c, _s;

    public AimedGround(IGround world, double originX, double originZ, double aimDeg)
    {
        World = world;
        OriginX = originX;
        OriginZ = originZ;
        AimDeg = aimDeg;
        double a = aimDeg * Math.PI / 180.0;
        _c = Math.Cos(a);
        _s = Math.Sin(a);
    }

    /// <summary>Shot-frame point to world point (height unchanged).</summary>
    public Vec3 ToWorld(Vec3 p) => new(OriginX + p.X * _c - p.Z * _s, p.Y, OriginZ + p.X * _s + p.Z * _c);

    /// <summary>World point to shot-frame point.</summary>
    public Vec3 ToLocal(Vec3 w)
    {
        double dx = w.X - OriginX, dz = w.Z - OriginZ;
        return new Vec3(dx * _c + dz * _s, w.Y, -dx * _s + dz * _c);
    }

    /// <summary>Rotates a world direction (such as a wind vector) into the shot frame.</summary>
    public Vec3 DirectionToLocal(Vec3 d) => new(d.X * _c + d.Z * _s, d.Y, -d.X * _s + d.Z * _c);

    public double HeightAt(double x, double z)
    {
        var w = ToWorld(new Vec3(x, 0, z));
        return World.HeightAt(w.X, w.Z);
    }

    public Vec3 NormalAt(double x, double z)
    {
        var w = ToWorld(new Vec3(x, 0, z));
        return DirectionToLocal(World.NormalAt(w.X, w.Z));
    }

    public Surface SurfaceAt(double x, double z)
    {
        var w = ToWorld(new Vec3(x, 0, z));
        return World.SurfaceAt(w.X, w.Z);
    }

    /// <summary>Moves a result computed in the shot frame into the world frame. Distances and sides stay shot-relative.</summary>
    public ShotResult ToWorld(ShotResult r)
    {
        var pts = new TrajectoryPoint[r.Trajectory.Count];
        for (int i = 0; i < pts.Length; i++)
        {
            var p = r.Trajectory[i];
            pts[i] = p with { Position = ToWorld(p.Position) };
        }
        return r with { Trajectory = pts, Start = ToWorld(r.Start), LandingPoint = ToWorld(r.LandingPoint), RestPoint = ToWorld(r.RestPoint) };
    }
}
