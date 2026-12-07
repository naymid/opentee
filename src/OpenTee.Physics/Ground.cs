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
