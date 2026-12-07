using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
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

    /// <summary>Who built the package (their name or GitHub handle); empty for the courses OpenTee ships itself.</summary>
    public string Author { get; set; } = "";

    /// <summary>Folder the package lives in (res://courses/&lt;id&gt;, res://courses/community/&lt;id&gt; or user://courses/&lt;folder&gt;).</summary>
    [System.Text.Json.Serialization.JsonIgnore] public string Dir { get; set; } = "";
    [System.Text.Json.Serialization.JsonIgnore] public CourseSource Source { get; set; }
}

/// <summary>Where a course came from: shipped with OpenTee, contributed and accepted into the game, or installed by the player.</summary>
public enum CourseSource { BuiltIn, Community, Installed }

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
    public const string CommunityRoot = "res://courses/community";
    /// <summary>The player's own courses folder: %APPDATA%\Godot\app_userdata\OpenTee\courses on Windows.</summary>
    public const string UserRoot = "user://courses";
    private const long MaxZipBytes = 1L << 30; // a full 18-hole package is ~7 MB; anything near 1 GB is not a course

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        PropertyNameCaseInsensitive = true,
    };

    /// <summary>Courses found on the last scan that could not be loaded, with the reason (shown in the menu).</summary>
    public static List<string> Problems { get; } = new();

    public static string UserFolder
    {
        get
        {
            string path = ProjectSettings.GlobalizePath(UserRoot);
            Directory.CreateDirectory(path);
            return path;
        }
    }

    /// <summary>Every playable course: shipped, community and the player's own. Zips dropped into the courses folder are unpacked first.</summary>
    public static List<CourseInfo> List()
    {
        Problems.Clear();
        var list = new List<CourseInfo>();
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Scan(string root, CourseSource source)
        {
            using var dir = DirAccess.Open(root);
            if (dir == null) return;
            foreach (var folder in dir.GetDirectories())
            {
                if (source == CourseSource.BuiltIn && folder == "community") continue;
                if (folder.StartsWith('.')) continue;
                try
                {
                    var c = LoadDir($"{root}/{folder}", source);
                    if (!ids.Add(c.Id)) { Problems.Add($"{folder}: a course with the id \"{c.Id}\" is already installed"); continue; }
                    list.Add(c);
                }
                catch (Exception e)
                {
                    Problems.Add($"{folder}: {e.Message}");
                    GD.PushWarning($"Course {folder} skipped: {e.Message}");
                }
            }
        }
        Scan(Root, CourseSource.BuiltIn);
        Scan(CommunityRoot, CourseSource.Community);
        try { UnpackZips(); } catch (Exception e) { Problems.Add($"Unpacking zips: {e.Message}"); }
        Scan(UserRoot, CourseSource.Installed);
        list.Sort((a, b) => a.Source != b.Source ? a.Source.CompareTo(b.Source) : string.Compare(a.Name, b.Name, StringComparison.Ordinal));
        return list;
    }

    /// <summary>A course by its id (or by its folder name).</summary>
    public static CourseInfo Load(string id)
    {
        foreach (var (root, source) in new[] { (Root, CourseSource.BuiltIn), (CommunityRoot, CourseSource.Community), (UserRoot, CourseSource.Installed) })
            if (Godot.FileAccess.FileExists($"{root}/{id}/course.json"))
                return LoadDir($"{root}/{id}", source);
        foreach (var c in List())
            if (string.Equals(c.Id, id, StringComparison.OrdinalIgnoreCase)) return c;
        throw new FileNotFoundException($"No course with the id \"{id}\" (looked in the game and in {UserFolder})");
    }

    private static CourseInfo LoadDir(string dir, CourseSource source)
    {
        string text = Godot.FileAccess.GetFileAsString($"{dir}/course.json");
        if (string.IsNullOrEmpty(text)) throw new FileNotFoundException("no course.json in this folder");
        var info = JsonSerializer.Deserialize<CourseInfo>(text, Json) ?? throw new InvalidDataException("course.json is empty");
        if (info.Format != 1) throw new InvalidDataException($"course format {info.Format} needs a newer OpenTee");
        if (info.Holes.Count == 0) throw new InvalidDataException("course has no holes");
        if (string.IsNullOrWhiteSpace(info.Id) || string.IsNullOrWhiteSpace(info.Name)) throw new InvalidDataException("course.json has no id or name");
        foreach (var f in new[] { info.Height.File, info.Surface.File, info.Aerial.File })
            if (!Godot.FileAccess.FileExists($"{dir}/{f}")) throw new FileNotFoundException($"missing {f}");
        info.Dir = dir;
        info.Source = source;
        return info;
    }

    /// <summary>
    /// Unpacks every .zip in the player's courses folder that hasn't been unpacked yet. A zip may hold the course files
    /// directly or inside one top folder. Entries that would land outside the target folder are refused.
    /// </summary>
    private static void UnpackZips()
    {
        string root = UserFolder;
        foreach (var zipPath in Directory.GetFiles(root, "*.zip"))
        {
            string name = Path.GetFileNameWithoutExtension(zipPath);
            string target = Path.Combine(root, name);
            if (Directory.Exists(target)) continue;
            try
            {
                using var zip = ZipFile.OpenRead(zipPath);
                long total = 0;
                foreach (var e in zip.Entries) total += e.Length;
                if (total > MaxZipBytes) throw new InvalidDataException("zip is too large to be a course");
                // Strip a single top folder ("my_course/course.json" -> "course.json").

                var json = zip.Entries.FirstOrDefault(e => e.Name == "course.json")
                           ?? throw new InvalidDataException("no course.json in the zip");
                string prefix = json.FullName[..^"course.json".Length];
                string full = Path.GetFullPath(target) + Path.DirectorySeparatorChar;
                string tmp = target + ".unpacking";
                if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
                string tmpFull = Path.GetFullPath(tmp) + Path.DirectorySeparatorChar;
                foreach (var e in zip.Entries)
                {
                    if (!e.FullName.StartsWith(prefix, StringComparison.Ordinal) || e.FullName.EndsWith('/')) continue;
                    string rel = e.FullName[prefix.Length..];
                    if (rel.Length == 0) continue;
                    string dest = Path.GetFullPath(Path.Combine(tmp, rel));
                    if (!dest.StartsWith(tmpFull, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException($"unsafe path in zip: {e.FullName}");
                    Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                    e.ExtractToFile(dest, true);
                }
                Directory.Move(tmp, target);
                GD.Print($"Installed course zip {Path.GetFileName(zipPath)} -> {target}");
            }
            catch (Exception e)
            {
                Problems.Add($"{Path.GetFileName(zipPath)}: {e.Message}");
            }
        }
    }

    /// <summary>
    /// A course image. Shipped courses go through Godot's importer (VRAM-compressed, mipmapped); installed courses are
    /// plain files on disk, so they are decoded here and given mipmaps (and compressed where the build supports it).
    /// </summary>
    public static Texture2D? LoadTexture(CourseInfo c, string file, bool mipmaps = true)
    {
        string path = $"{c.Dir}/{file}";
        if (c.Dir.StartsWith("res://") && ResourceLoader.Exists(path)) return GD.Load<Texture2D>(path);
        if (!Godot.FileAccess.FileExists(path)) return null;
        var img = Image.LoadFromFile(ProjectSettings.GlobalizePath(path));
        if (img == null || img.IsEmpty()) return null;
        if (mipmaps)
        {
            img.GenerateMipmaps();
            try { img.Compress(Image.CompressMode.S3Tc); } catch (Exception) { /* uncompressed still works */ }
        }
        return ImageTexture.CreateFromImage(img);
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
