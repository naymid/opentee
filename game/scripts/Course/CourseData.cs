using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text.Json;
using Godot;
using OpenTee.Physics;

namespace OpenTee.Game;

// ---------------------------------------------------------------- course.json model (written by tools/coursebuilder)

public sealed class CourseInfo
{
    public int Format { get; set; }
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Subtitle { get; set; } = "";
    public string Credits { get; set; } = "";
    public double AltitudeM { get; set; }
    public bool SeaLevel { get; set; }
    public GridInfo Height { get; set; } = new();
    public GridInfo Surface { get; set; } = new();
    public GridInfo Stripe { get; set; } = new();
    public AerialInfo Aerial { get; set; } = new();
    public BackdropInfo Backdrop { get; set; } = new();
    public int Par { get; set; }
    public List<HoleInfo> Holes { get; set; } = new();
    public List<double[]> Trees { get; set; } = new();
    public List<BuildingInfo> Buildings { get; set; } = new();
    public List<WaterInfo> Water { get; set; } = new();
    public VegetationInfo Vegetation { get; set; } = new();

    /// <summary>Folder the package lives in (res://courses/&lt;id&gt;).</summary>
    public string Dir { get; set; } = "";
}

public sealed class GridInfo
{
    public string File { get; set; } = "";
    public int Cols { get; set; }
    public int Rows { get; set; }
    public double Res { get; set; }
    /// <summary>Physics X (north) of row 0.</summary>
    public double X0 { get; set; }
    /// <summary>Physics Z (east) of column 0.</summary>
    public double Z0 { get; set; }
    public double Min { get; set; }
    public double Scale { get; set; }
}

public sealed class AerialInfo
{
    public string File { get; set; } = "";
    public double X0 { get; set; }
    public double Z0 { get; set; }
    public double WidthM { get; set; }
    public double HeightM { get; set; }
}

public sealed class BackdropInfo
{
    public string File { get; set; } = "";
    public string Aerial { get; set; } = "";
    public int Cols { get; set; }
    public int Rows { get; set; }
    public double Res { get; set; }
    public double X0 { get; set; }
    public double Z0 { get; set; }
    public double Min { get; set; }
    public double Scale { get; set; }
}

public sealed class HoleInfo
{
    public int Number { get; set; }
    public int Par { get; set; }
    public int? Handicap { get; set; }
    public Dictionary<string, TeeInfo> Tees { get; set; } = new();
    /// <summary>Hole line turning points between tee and green: [X, Z] pairs.</summary>
    public List<double[]> Path { get; set; } = new();
    public GreenInfo Green { get; set; } = new();
    /// <summary>Pin positions [X, Z]; index 0 is the mapped or most central one.</summary>
    public List<double[]> Pins { get; set; } = new();

    public TeeInfo Tee(TeeSet set) => Tees.TryGetValue(set.ToString().ToLowerInvariant(), out var t) ? t : Tees["back"];
}

public sealed class TeeInfo
{
    public double X { get; set; }
    public double Z { get; set; }
    public double Y { get; set; }
    public int Yards { get; set; }
}

public sealed class GreenInfo
{
    public double X { get; set; }
    public double Z { get; set; }
    public List<double[]> Outline { get; set; } = new();
}

public sealed class BuildingInfo
{
    public double H { get; set; }
    public double Base { get; set; }
    public List<double[]> Pts { get; set; } = new();
}

public sealed class WaterInfo
{
    public double Y { get; set; }
    public List<double[]> Pts { get; set; } = new();
}

public sealed class VegetationInfo
{
    public string File { get; set; } = "";
    public int Count { get; set; }
}

public enum TeeSet { Back, Middle, Forward }

/// <summary>One tree or shrub from the package's vegetation file.</summary>
public readonly record struct Plant(float X, float Z, float Size, byte Kind);

// ---------------------------------------------------------------- loading

public static class CourseLibrary
{
    public const string Root = "res://courses";

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        PropertyNameCaseInsensitive = true,
    };

    /// <summary>Every course package shipped with the game, by id.</summary>
    public static List<CourseInfo> List()
    {
        var list = new List<CourseInfo>();
        using var dir = DirAccess.Open(Root);
        if (dir == null) return list;
        foreach (var id in dir.GetDirectories())
        {
            try { list.Add(Load(id)); }
            catch (Exception e) { GD.PushWarning($"Course {id} skipped: {e.Message}"); }
        }
        list.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.Ordinal));
        return list;
    }

    public static CourseInfo Load(string id)
    {
        string dir = $"{Root}/{id}";
        string text = Godot.FileAccess.GetFileAsString($"{dir}/course.json");
        if (string.IsNullOrEmpty(text)) throw new FileNotFoundException($"{dir}/course.json not found");
        var info = JsonSerializer.Deserialize<CourseInfo>(text, Json) ?? throw new InvalidDataException("course.json is empty");
        if (info.Holes.Count == 0) throw new InvalidDataException("course has no holes");
        info.Dir = dir;
        return info;
    }

    public static byte[] ReadGz(CourseInfo c, string file)
    {
        byte[] raw = Godot.FileAccess.GetFileAsBytes($"{c.Dir}/{file}");
        if (raw.Length == 0) throw new FileNotFoundException($"{c.Dir}/{file} missing");
        using var input = new MemoryStream(raw);
        using var gz = new GZipStream(input, CompressionMode.Decompress);
        using var output = new MemoryStream();
        gz.CopyTo(output);
        return output.ToArray();
    }

    /// <summary>Heights in metres from a quantised uint16 grid.</summary>
    public static float[] ReadHeights(CourseInfo c, GridInfo g)
    {
        byte[] b = ReadGz(c, g.File);
        int n = g.Cols * g.Rows;
        if (b.Length != n * 2) throw new InvalidDataException($"{g.File}: {b.Length} bytes, expected {n * 2}");
        var h = new float[n];
        for (int i = 0; i < n; i++)
            h[i] = (float)(g.Min + (b[2 * i] | (b[2 * i + 1] << 8)) * g.Scale);
        return h;
    }

    public static List<Plant> ReadVegetation(CourseInfo c)
    {
        var list = new List<Plant>();
        if (string.IsNullOrEmpty(c.Vegetation.File)) return list;
        byte[] b = ReadGz(c, c.Vegetation.File);
        for (int i = 0; i + 6 <= b.Length; i += 6)
        {
            short x = (short)(b[i] | (b[i + 1] << 8)), z = (short)(b[i + 2] | (b[i + 3] << 8));
            list.Add(new Plant(x / 10f, z / 10f, b[i + 4] / 10f, b[i + 5]));
        }
        return list;
    }
}

// ---------------------------------------------------------------- the physics ground

/// <summary>Look classes in the surface map (low 7 bits). 0-11 are the physics surfaces themselves.</summary>
public static class Look
{
    public const byte Fairway = 0, Tee = 1, FirstCut = 2, Rough = 3, DeepRough = 4, Fringe = 5, Green = 6, Bunker = 7,
        CartPath = 8, Water = 9, Oob = 10, Trees = 11, Road = 12, Scrub = 13, Beach = 14, Hardscape = 15, Ocean = 16, Bare = 17;
    public const byte Outside = 0x80;

    public static Surface ToSurface(byte code)
    {
        byte look = (byte)(code & 0x7F);
        bool outside = (code & Outside) != 0;
        Surface s = look switch
        {
            <= 11 => (Surface)look,
            Road or Hardscape => Surface.CartPath,
            Scrub or Bare => Surface.DeepRough,
            Beach => Surface.Bunker,
            Ocean => Surface.Water,
            _ => Surface.Rough,
        };
        // Outside the course the ball still bounces and rolls on what is really there; whether that is out of
        // bounds or a penalty area is a scoring question (see IsOutOfBounds / IsPenaltyArea).
        if (outside && look is Oob) return Surface.OutOfBounds;
        return s;
    }

    /// <summary>Out of bounds (stroke and distance): marked OOB, or developed land (roads, buildings, car parks) beyond the course.</summary>
    public static bool IsOutOfBounds(byte code)
    {
        byte look = (byte)(code & 0x7F);
        if (look == Oob) return true;
        return (code & Outside) != 0 && look is Road or Hardscape or CartPath;
    }

    /// <summary>Native ground or another course beyond the boundary: a penalty area (one stroke, drop where the ball left the course).</summary>
    public static bool IsPenaltyArea(byte code)
    {
        byte look = (byte)(code & 0x7F);
        return (code & Outside) != 0 && !IsOutOfBounds(code) && look is not (Water or Ocean);
    }

    /// <summary>Somewhere a ball can be dropped: inside the course and not in water.</summary>
    public static bool Playable(byte code)
    {
        byte look = (byte)(code & 0x7F);
        return (code & Outside) == 0 && look is not (Water or Ocean or Oob);
    }

    public static string Name(Surface s) => s switch
    {
        Surface.Fairway => "Fairway",
        Surface.Tee => "Tee",
        Surface.FirstCut => "First cut",
        Surface.Rough => "Rough",
        Surface.DeepRough => "Deep rough",
        Surface.Fringe => "Fringe",
        Surface.Green => "Green",
        Surface.Bunker => "Bunker",
        Surface.CartPath => "Cart path",
        Surface.Water => "Water",
        Surface.OutOfBounds => "Out of bounds",
        Surface.Trees => "Trees",
        _ => s.ToString(),
    };
}

/// <summary>Heightmap and surface map of a course, as the ball physics sees it.</summary>
public sealed class CourseGround : IGround
{
    public CourseInfo Info { get; }
    public float[] Heights { get; }
    public byte[] SurfaceMap { get; }
    private readonly GridInfo _h, _s;

    public CourseGround(CourseInfo info)
    {
        Info = info;
        _h = info.Height;
        _s = info.Surface;
        Heights = CourseLibrary.ReadHeights(info, _h);
        SurfaceMap = CourseLibrary.ReadGz(info, _s.File);
        if (SurfaceMap.Length != _s.Cols * _s.Rows) throw new InvalidDataException("surface map size mismatch");
    }

    public double HeightAt(double x, double z)
    {
        double c = (z - _h.Z0) / _h.Res, r = (_h.X0 - x) / _h.Res;
        c = Math.Clamp(c, 0, _h.Cols - 1.0001);
        r = Math.Clamp(r, 0, _h.Rows - 1.0001);
        int c0 = (int)c, r0 = (int)r;
        double fc = c - c0, fr = r - r0;
        int i = r0 * _h.Cols + c0;
        double top = Heights[i] * (1 - fc) + Heights[i + 1] * fc;
        double bot = Heights[i + _h.Cols] * (1 - fc) + Heights[i + _h.Cols + 1] * fc;
        return top * (1 - fr) + bot * fr;
    }

    public Vec3 NormalAt(double x, double z)
    {
        const double e = 0.5;
        double dx = (HeightAt(x + e, z) - HeightAt(x - e, z)) / (2 * e);
        double dz = (HeightAt(x, z + e) - HeightAt(x, z - e)) / (2 * e);
        return new Vec3(-dx, 1, -dz).Normalized();
    }

    public byte LookAt(double x, double z)
    {
        int c = (int)Math.Round((z - _s.Z0) / _s.Res);
        int r = (int)Math.Round((_s.X0 - x) / _s.Res);
        if (c < 0 || r < 0 || c >= _s.Cols || r >= _s.Rows) return Look.Scrub | Look.Outside;
        return SurfaceMap[r * _s.Cols + c];
    }

    public Surface SurfaceAt(double x, double z) => Look.ToSurface(LookAt(x, z));
}
