using System;
using System.Collections.Generic;
using Godot;
using OpenTee.Physics;

namespace OpenTee.Game;

/// <summary>What the driving range and a course have in common: sky, sun, the physics ground and preset hooks.</summary>
public abstract partial class GolfWorld : Node3D
{
    public abstract IGround Ground { get; }
    public DirectionalLight3D Sun { get; private set; } = null!;
    public WorldEnvironment WorldEnv { get; private set; } = null!;

    /// <summary>Applies the preset's detail level (foliage, draw distances, shadows from scenery).</summary>
    public abstract void ApplyDetail(PresetSpec spec);

    protected void BuildEnvironment(float fogDensity, Vector3 sunRotation, float exposure = 1.05f)
    {
        var sky = new Sky
        {
            SkyMaterial = new PanoramaSkyMaterial { Panorama = GD.Load<Texture2D>("res://assets/sky/sky_2k.hdr"), EnergyMultiplier = 1.0f },
            RadianceSize = Sky.RadianceSizeEnum.Size256,
            ProcessMode = Sky.ProcessModeEnum.Quality,
        };
        var env = new Godot.Environment
        {
            BackgroundMode = Godot.Environment.BGMode.Sky,
            Sky = sky,
            AmbientLightSource = Godot.Environment.AmbientSource.Sky,
            AmbientLightSkyContribution = 1.0f,
            AmbientLightEnergy = 1.0f,
            ReflectedLightSource = Godot.Environment.ReflectionSource.Sky,
            TonemapMode = Godot.Environment.ToneMapper.Agx,
            TonemapExposure = exposure,
            FogEnabled = true,
            FogLightColor = new Color(0.72f, 0.80f, 0.90f),
            FogDensity = fogDensity,
            FogSkyAffect = 0.0f,
            FogAerialPerspective = 0.6f,
            GlowEnabled = true,
            GlowIntensity = 0.35f,
            GlowBloom = 0.02f,
            AdjustmentEnabled = true,
            AdjustmentSaturation = 1.14f,
            AdjustmentContrast = 1.07f,
        };
        WorldEnv = new WorldEnvironment { Environment = env, Name = "WorldEnvironment" };
        AddChild(WorldEnv);

        Sun = new DirectionalLight3D
        {
            Name = "Sun",
            LightEnergy = 1.25f,
            LightColor = new Color(1.0f, 0.96f, 0.90f),
            ShadowEnabled = true,
            DirectionalShadowMode = DirectionalLight3D.ShadowMode.Parallel4Splits,
            DirectionalShadowMaxDistance = 300,
            ShadowBlur = 1.0f,
        };
        AddChild(Sun);
        Sun.RotationDegrees = sunRotation;
    }

    protected static NoiseTexture2D MakeNoise() => new()
    {
        Width = 256, Height = 256, Seamless = true, GenerateMipmaps = true,
        Noise = new FastNoiseLite { NoiseType = FastNoiseLite.NoiseTypeEnum.SimplexSmooth, Frequency = 0.02f, FractalOctaves = 4 },
    };
}

/// <summary>
/// Collects trees and shrubs, then builds them as MultiMesh instances. With a chunk size the instances are split
/// into square chunks so the renderer can drop distant ones by visibility range.
/// </summary>
public sealed class Foliage
{
    public enum Kind : byte { Broadleaf = 0, Conifer = 1, Palm = 2, Shrub = 3, Fir = 4 }

    private sealed class Bucket
    {
        public readonly List<Transform3D> Canopy = new(), Cone = new(), Trunk = new(), Shrub = new();
        public readonly List<Color> CanopyColor = new(), ConeColor = new(), ShrubColor = new();
        public readonly Dictionary<(Kind, int), (List<Transform3D> Xf, List<Color> Tint)> Detail = new();
        public readonly Dictionary<int, (List<Transform3D> Xf, List<Color> Tint)> Bush = new();
    }

    private readonly Dictionary<(int, int), Bucket> _buckets = new();
    private readonly float _chunk;
    private readonly Random _rnd;
    public int TreeCount { get; private set; }
    public int ShrubCount { get; private set; }

    public Foliage(float chunkSize = 0, int seed = 42)
    {
        _chunk = chunkSize;
        _rnd = new Random(seed);
    }

    private Bucket At(Vector3 p)
    {
        var key = _chunk > 0 ? ((int)Math.Floor(p.X / _chunk), (int)Math.Floor(p.Z / _chunk)) : (0, 0);
        if (!_buckets.TryGetValue(key, out var b)) _buckets[key] = b = new Bucket();
        return b;
    }

    private float R => (float)_rnd.NextDouble();

    /// <summary>Plants a tree of roughly <paramref name="height"/> metres with its base at <paramref name="p"/> (Godot frame).</summary>
    public void Tree(Vector3 p, float height, Kind kind)
    {
        var b = At(p);
        TreeCount++;
        float s = height / 10f;
        float yaw = R * Mathf.Tau;
        bool cone = kind == Kind.Fir || (kind == Kind.Conifer && R < 0.4f);
        if (_chunk > 0) AddDetail(b, p, s, yaw, cone ? Kind.Fir : kind);
        switch (cone ? Kind.Fir : kind)
        {
            case Kind.Fir:
            {
                float trunkH = 2.6f * s;
                b.Trunk.Add(new Transform3D(new Basis(Vector3.Up, yaw).Scaled(new Vector3(s, trunkH, s)), p + new Vector3(0, trunkH * 0.5f, 0)));
                b.Cone.Add(new Transform3D(new Basis(Vector3.Up, yaw).Scaled(new Vector3(s * 3.4f, height - trunkH * 0.6f, s * 3.4f)), p + new Vector3(0, trunkH * 0.4f + (height - trunkH * 0.6f) * 0.5f, 0)));
                b.ConeColor.Add(new Color(0.12f, 0.25f + R * 0.06f, 0.15f));
                break;
            }
            case Kind.Conifer:
            {
                // Coastal pine: a leaning trunk with a few flat, dark clumps.
                float trunkH = height * 0.55f;
                b.Trunk.Add(new Transform3D(new Basis(Vector3.Up, yaw).Rotated(new Vector3(Mathf.Cos(yaw), 0, Mathf.Sin(yaw)), (R - 0.5f) * 0.25f).Scaled(new Vector3(s * 1.2f, trunkH, s * 1.2f)), p + new Vector3(0, trunkH * 0.5f, 0)));
                int clumps = 3 + _rnd.Next(3);
                for (int i = 0; i < clumps; i++)
                {
                    float w = s * (3.2f + R * 2.4f);
                    var off = new Vector3((R - 0.5f) * 4.5f * s, trunkH + (R * 0.7f) * height * 0.45f, (R - 0.5f) * 4.5f * s);
                    b.Canopy.Add(new Transform3D(new Basis(Vector3.Up, R * Mathf.Tau).Scaled(new Vector3(w, w * 0.45f, w)), p + off));
                    float g = R;
                    b.CanopyColor.Add(new Color(0.13f + g * 0.05f, 0.24f + g * 0.06f, 0.14f + g * 0.03f));
                }
                break;
            }
            case Kind.Palm:
            {
                float trunkH = height * 0.88f;
                b.Trunk.Add(new Transform3D(new Basis(Vector3.Up, yaw).Scaled(new Vector3(s * 0.9f, trunkH, s * 0.9f)), p + new Vector3(0, trunkH * 0.5f, 0)));
                float w = s * 4.5f;
                b.Canopy.Add(new Transform3D(new Basis(Vector3.Up, yaw).Scaled(new Vector3(w, w * 0.35f, w)), p + new Vector3(0, trunkH + w * 0.1f, 0)));
                b.CanopyColor.Add(new Color(0.26f, 0.36f, 0.14f));
                break;
            }
            default:
            {
                float trunkH = height * 0.42f;
                b.Trunk.Add(new Transform3D(new Basis(Vector3.Up, yaw).Scaled(new Vector3(s, trunkH, s)), p + new Vector3(0, trunkH * 0.5f, 0)));
                int blobs = 2 + _rnd.Next(2);
                for (int i = 0; i < blobs; i++)
                {
                    float w = s * (3.2f + R * 1.6f);
                    var off = new Vector3((R - 0.5f) * 2.4f * s, trunkH + w * 0.55f + i * 1.3f * s, (R - 0.5f) * 2.4f * s);
                    b.Canopy.Add(new Transform3D(new Basis(Vector3.Up, yaw).Scaled(new Vector3(w, w * 0.85f, w)), p + off));
                    float g = R;
                    b.CanopyColor.Add(new Color(0.24f + g * 0.14f, 0.38f + g * 0.10f, 0.12f + g * 0.04f));
                }
                break;
            }
        }
    }

    /// <summary>Card-tree instance (Medium and up): one of the species' model variants, scaled to the tree.</summary>
    private void AddDetail(Bucket b, Vector3 p, float s, float yaw, Kind kind)
    {
        if (kind == Kind.Shrub) kind = Kind.Broadleaf;
        var key = (kind, _rnd.Next(TreeModels.Variants(kind)));
        if (!b.Detail.TryGetValue(key, out var list)) b.Detail[key] = list = (new List<Transform3D>(), new List<Color>());
        float w = s * (0.85f + R * 0.3f);
        list.Xf.Add(new Transform3D(new Basis(Vector3.Up, yaw).Scaled(new Vector3(w, s, w)), p));
        float v = 0.82f + R * 0.3f;
        list.Tint.Add(new Color(v * (0.92f + R * 0.16f), v, v * (0.85f + R * 0.2f)));
    }

    /// <summary>A low bush about <paramref name="width"/> metres across.</summary>
    public void Shrub(Vector3 p, float width)
    {
        var b = At(p);
        ShrubCount++;
        float h = width * (0.45f + R * 0.3f);
        b.Shrub.Add(new Transform3D(new Basis(Vector3.Up, R * Mathf.Tau).Scaled(new Vector3(width, h, width * (0.8f + R * 0.4f))), p + new Vector3(0, h * 0.35f, 0)));
        float g = R;
        b.ShrubColor.Add(new Color(0.17f + g * 0.08f, 0.24f + g * 0.07f, 0.11f + g * 0.03f));
        if (_chunk <= 0) return;
        // Leaf-card bush for Medium and up, same footprint, base on the ground.
        int v = _rnd.Next(TreeModels.BushVariants);
        if (!b.Bush.TryGetValue(v, out var list)) b.Bush[v] = list = (new List<Transform3D>(), new List<Color>());
        list.Xf.Add(new Transform3D(new Basis(Vector3.Up, R * Mathf.Tau).Scaled(new Vector3(width, h * 1.3f, width * (0.8f + R * 0.4f))), p - new Vector3(0, 0.05f, 0)));
        // Coastal scrub runs grey-green to olive.
        float t = 0.85f + g * 0.35f;
        list.Tint.Add(new Color(t * (1.0f + R * 0.25f), t, t * (0.8f + R * 0.2f)));
    }

    public sealed class Built
    {
        public readonly List<MultiMeshInstance3D> Trees = new(), Shrubs = new();
        /// <summary>Low-poly copies of the trees for distant chunks (chunked builds only).</summary>
        public readonly List<MultiMeshInstance3D> TreesFar = new();
        /// <summary>Card trees with leaf textures for Medium and up (chunked builds only).</summary>
        public readonly List<MultiMeshInstance3D> TreesDetail = new();
        /// <summary>Leaf-card bushes for Medium and up (chunked builds only).</summary>
        public readonly List<MultiMeshInstance3D> ShrubsDetail = new();
    }

    /// <summary>Creates the MultiMesh nodes under <paramref name="parent"/>.</summary>
    public Built Build(Node parent, Texture2D noise)
    {
        var foliage = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/foliage.gdshader") };
        foliage.SetShaderParameter("noise_tex", noise);
        var conMat = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/foliage.gdshader") };
        conMat.SetShaderParameter("noise_tex", noise);
        conMat.SetShaderParameter("lumpiness", 0.25f);
        var bark = new StandardMaterial3D { AlbedoColor = new Color(0.25f, 0.18f, 0.12f), Roughness = 1f };
        var canopyMesh = new SphereMesh { Radius = 0.5f, Height = 1f, RadialSegments = 12, Rings = 7 };
        var coneMesh = new CylinderMesh { TopRadius = 0f, BottomRadius = 0.5f, Height = 1f, RadialSegments = 9, Rings = 3 };
        var trunkMesh = new CylinderMesh { TopRadius = 0.12f, BottomRadius = 0.2f, Height = 1f, RadialSegments = 6, Rings = 1 };
        var shrubMesh = new SphereMesh { Radius = 0.5f, Height = 1f, RadialSegments = 8, Rings = 4 };
        var canopyFar = new SphereMesh { Radius = 0.5f, Height = 1f, RadialSegments = 6, Rings = 3 };
        var coneFar = new CylinderMesh { TopRadius = 0f, BottomRadius = 0.5f, Height = 1f, RadialSegments = 5, Rings = 0 };
        var trunkFar = new CylinderMesh { TopRadius = 0.12f, BottomRadius = 0.2f, Height = 1f, RadialSegments = 3, Rings = 0, CapTop = false, CapBottom = false };

        var built = new Built();
        foreach (var ((cx, cz), b) in _buckets)
        {
            string tag = _chunk > 0 ? $"_{cx}_{cz}" : "";
            Add(built.Trees, Make(canopyMesh, foliage, b.Canopy, b.CanopyColor, "Canopy" + tag));
            Add(built.Trees, Make(coneMesh, conMat, b.Cone, b.ConeColor, "Conifers" + tag));
            Add(built.Trees, Make(trunkMesh, bark, b.Trunk, null, "Trunks" + tag));
            Add(built.Shrubs, Make(shrubMesh, foliage, b.Shrub, b.ShrubColor, "Shrubs" + tag));
            if (_chunk <= 0) continue;
            foreach (var ((kind, variant), list) in b.Detail)
                Add(built.TreesDetail, Make(TreeModels.Get(kind, variant), null, list.Xf, list.Tint, $"Trees{kind}{variant}" + tag));
            foreach (var (variant, list) in b.Bush)
                Add(built.ShrubsDetail, Make(TreeModels.GetBush(variant), null, list.Xf, list.Tint, $"Bushes{variant}" + tag));
            Add(built.TreesFar, Make(canopyFar, foliage, b.Canopy, b.CanopyColor, "CanopyFar" + tag));
            Add(built.TreesFar, Make(coneFar, conMat, b.Cone, b.ConeColor, "ConifersFar" + tag));
            Add(built.TreesFar, Make(trunkFar, bark, b.Trunk, null, "TrunksFar" + tag));
        }
        foreach (var mi in built.TreesFar) parent.AddChild(mi);
        foreach (var mi in built.TreesDetail) parent.AddChild(mi);
        foreach (var mi in built.ShrubsDetail) parent.AddChild(mi);
        foreach (var mi in built.Trees) parent.AddChild(mi);
        foreach (var mi in built.Shrubs) parent.AddChild(mi);
        return built;

        static void Add(List<MultiMeshInstance3D> list, MultiMeshInstance3D? mi) { if (mi != null) list.Add(mi); }
    }

    private static MultiMeshInstance3D? Make(Mesh mesh, Material? mat, List<Transform3D> xf, List<Color>? colors, string name)
    {
        if (xf.Count == 0) return null;
        var mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = colors != null, Mesh = mesh, InstanceCount = xf.Count };
        for (int i = 0; i < xf.Count; i++)
        {
            mm.SetInstanceTransform(i, xf[i]);
            if (colors != null) mm.SetInstanceColor(i, colors[i]);
        }
        return new MultiMeshInstance3D { Multimesh = mm, MaterialOverride = mat, Name = name };
    }
}
