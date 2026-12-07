using System;
using System.Collections.Generic;
using Godot;

namespace OpenTee.Game;

/// <summary>Builds the driving range scene: terrain, greens, flags, signs, mat, trees and grass.</summary>
public partial class RangeWorld : Node3D
{
    public RangeGround Ground { get; private set; } = null!;
    public DirectionalLight3D Sun { get; private set; } = null!;
    public WorldEnvironment WorldEnv { get; private set; } = null!;

    private MultiMeshInstance3D? _grass;
    private MultiMeshInstance3D? _canopy, _conifers, _trunks;
    private readonly List<Transform3D> _treeCanopy = new(), _treeConifer = new(), _treeTrunk = new();
    private readonly List<Color> _canopyColors = new(), _coniferColors = new();
    private Texture2D _grassTex = null!, _grassNormal = null!, _dirtTex = null!;
    private NoiseTexture2D _noise = null!;
    private ShaderMaterial _turf = null!;

    public void Build()
    {
        Ground = new RangeGround(RangeGround.DefaultGreens());
        _grassTex = GD.Load<Texture2D>("res://assets/textures/Grass004/Grass004_1K-JPG_Color.jpg");
        _grassNormal = GD.Load<Texture2D>("res://assets/textures/Grass004/Grass004_1K-JPG_NormalGL.jpg");
        _dirtTex = GD.Load<Texture2D>("res://assets/textures/Ground037/Ground037_1K-JPG_Color.jpg");
        _noise = new NoiseTexture2D
        {
            Width = 256, Height = 256, Seamless = true, GenerateMipmaps = true,
            Noise = new FastNoiseLite { NoiseType = FastNoiseLite.NoiseTypeEnum.SimplexSmooth, Frequency = 0.02f, FractalOctaves = 4 },
        };

        BuildEnvironment();
        BuildTerrain();
        BuildGreens();
        BuildMat();
        BuildTrees();
        BuildSigns();
    }

    // ---------------------------------------------------------------- environment

    private void BuildEnvironment()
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
            TonemapExposure = 1.05f,
            FogEnabled = true,
            FogLightColor = new Color(0.72f, 0.80f, 0.90f),
            FogDensity = 0.00028f,
            FogSkyAffect = 0.0f,
            FogAerialPerspective = 0.6f,
            GlowEnabled = true,
            GlowIntensity = 0.35f,
            GlowBloom = 0.02f,
            AdjustmentEnabled = true,
            AdjustmentSaturation = 1.08f,
            AdjustmentContrast = 1.04f,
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
        // Late-afternoon sun from the golfer's left and a little behind: the range is lit with long side shadows.
        Sun.RotationDegrees = new Vector3(-34, 118, 0);
    }

    // ---------------------------------------------------------------- terrain

    private void BuildTerrain()
    {
        // A non-uniform grid: about 6 m between vertices around the range, 60 m at the 3 km horizon.
        const int n = 257;
        const float extent = 3200f;
        var coord = new float[n];
        for (int i = 0; i < n; i++)
        {
            float u = i / (float)(n - 1) * 2 - 1;
            coord[i] = extent * (0.22f * u + 0.78f * u * u * u);
        }
        const float centreForward = 170f; // the grid is centred down range

        var verts = new Vector3[n * n];
        var normals = new Vector3[n * n];
        for (int j = 0; j < n; j++)
            for (int i = 0; i < n; i++)
            {
                double right = coord[i], fwd = coord[j] + centreForward;
                double h = Ground.HeightAt(fwd, right) - GreenDip(fwd, right);
                verts[j * n + i] = Coords.ToGodot(fwd, h, right);
                normals[j * n + i] = Coords.ToGodot(Ground.NormalAt(fwd, right)).Normalized();
            }

        var idx = new int[(n - 1) * (n - 1) * 6];
        int k = 0;
        for (int j = 0; j < n - 1; j++)
            for (int i = 0; i < n - 1; i++)
            {
                int a = j * n + i, b = a + 1, c = a + n, d = c + 1;
                // Godot faces are clockwise from the front; forward is -Z so rows run away from the camera.
                idx[k++] = a; idx[k++] = c; idx[k++] = b;
                idx[k++] = b; idx[k++] = c; idx[k++] = d;
            }

        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = verts;
        arrays[(int)Mesh.ArrayType.Normal] = normals;
        arrays[(int)Mesh.ArrayType.Index] = idx;
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);

        var mat = _turf = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/turf.gdshader") };
        mat.SetShaderParameter("grass_albedo", _grassTex);
        mat.SetShaderParameter("grass_normal", _grassNormal);
        mat.SetShaderParameter("dirt_albedo", _dirtTex);
        mat.SetShaderParameter("variation", _noise);
        mat.SetShaderParameter("fairway_half_width", (float)RangeGround.FairwayHalfWidth);
        mat.SetShaderParameter("fairway_start", (float)RangeGround.FairwayStart);
        mat.SetShaderParameter("fairway_end", (float)RangeGround.FairwayEnd);
        mesh.SurfaceSetMaterial(0, mat);

        var mi = new MeshInstance3D { Mesh = mesh, Name = "Terrain", CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        AddChild(mi);
        EnsureWinding(mesh, mi);
    }

    /// <summary>
    /// How far to sink terrain vertices under a green's rings. Every vertex within one grid diagonal of the
    /// apron is sunk, so no terrain triangle can poke through the flat rings drawn on top.
    /// </summary>
    private double GreenDip(double f, double r)
    {
        foreach (var g in Ground.Greens)
            if (g.RelativeDistance(f, r, RangeGround.FringeWidth + RangeGround.ApronWidth + 9) < 1) return 0.12;
        return 0;
    }

    /// <summary>Flip the index order if the first triangle faces down (cheap guard against a winding mistake).</summary>
    private static void EnsureWinding(ArrayMesh mesh, MeshInstance3D mi)
    {
        var arr = mesh.SurfaceGetArrays(0);
        var v = (Vector3[])arr[(int)Mesh.ArrayType.Vertex];
        var ix = (int[])arr[(int)Mesh.ArrayType.Index];
        Vector3 p0 = v[ix[0]], p1 = v[ix[1]], p2 = v[ix[2]];
        // Godot treats clockwise (seen from the front) as front-facing: the geometric normal is (p2-p0)x(p1-p0).
        Vector3 nrm = (p2 - p0).Cross(p1 - p0);
        if (nrm.Y >= 0) return;
        for (int t = 0; t < ix.Length; t += 3) (ix[t + 1], ix[t + 2]) = (ix[t + 2], ix[t + 1]);
        arr[(int)Mesh.ArrayType.Index] = ix;
        var mat = mesh.SurfaceGetMaterial(0);
        mesh.ClearSurfaces();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arr);
        mesh.SurfaceSetMaterial(0, mat);
        mi.Mesh = mesh;
    }

    // ---------------------------------------------------------------- greens, flags, signs

    /// <summary>
    /// A flat-shaded patch following the green's outline: a disc (inner &lt; 0) or a ring between two offsets
    /// from the shaped green edge, in metres. It sits a few millimetres above the physics surface.
    /// </summary>
    private ArrayMesh RingMesh(TargetGreen g, double innerExtra, double outerExtra, float lift)
    {
        const int seg = 72;
        int rings = innerExtra < 0 ? 6 : Math.Max(1, (int)Math.Ceiling((outerExtra - innerExtra) / 2.0));
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        Vector3 P(double t, double ang)
        {
            double edge = g.Radius * g.Shape(ang);
            double rr = innerExtra < 0 ? t * edge : edge + innerExtra + t * (outerExtra - innerExtra);
            double f = g.Forward + Math.Cos(ang) * rr;
            double r = g.Right + Math.Sin(ang) * rr;
            return Coords.ToGodot(f, Ground.HeightAt(f, r) + lift, r);
        }
        for (int ring = 0; ring < rings; ring++)
        {
            double r0 = ring / (double)rings, r1 = (ring + 1) / (double)rings;
            for (int s = 0; s < seg; s++)
            {
                double a0 = s * Math.Tau / seg, a1 = (s + 1) * Math.Tau / seg;
                Vector3 p00 = P(r0, a0), p01 = P(r0, a1), p10 = P(r1, a0), p11 = P(r1, a1);
                // Clockwise seen from above = front face in Godot.
                if (innerExtra < 0 && ring == 0) { st.AddVertex(p00); st.AddVertex(p10); st.AddVertex(p11); continue; }
                st.AddVertex(p00); st.AddVertex(p10); st.AddVertex(p01);
                st.AddVertex(p01); st.AddVertex(p10); st.AddVertex(p11);
            }
        }
        st.GenerateNormals();
        return st.Commit();
    }

    private void BuildGreens()
    {
        var shader = GD.Load<Shader>("res://shaders/green.gdshader");
        var green = new ShaderMaterial { Shader = shader };
        green.SetShaderParameter("grass_albedo", _grassTex);
        var fringe = new ShaderMaterial { Shader = shader };
        fringe.SetShaderParameter("grass_albedo", _grassTex);
        fringe.SetShaderParameter("tint", new Color(0.46f, 0.70f, 0.30f));
        fringe.SetShaderParameter("stripe_width", 0.9f);
        var flagShader = GD.Load<Shader>("res://shaders/flag.gdshader");
        var pole = new StandardMaterial3D { AlbedoColor = new Color(0.95f, 0.95f, 0.92f), Roughness = 0.5f };
        var cup = new StandardMaterial3D { AlbedoColor = new Color(0.05f, 0.05f, 0.05f), Roughness = 1f };

        foreach (var g in Ground.Greens)
        {
            // Green, fringe and a turf apron are non-overlapping rings at the physics height (+5 mm), so a
            // ball resting on them shows exactly where it is. The terrain mesh is dipped underneath them.
            const float lift = 0.005f;
            AddChild(new MeshInstance3D { Mesh = RingMesh(g, -1, 0, lift), MaterialOverride = green, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
            AddChild(new MeshInstance3D { Mesh = RingMesh(g, 0, RangeGround.FringeWidth, lift), MaterialOverride = fringe, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
            AddChild(new MeshInstance3D { Mesh = RingMesh(g, RangeGround.FringeWidth, RangeGround.FringeWidth + RangeGround.ApronWidth, lift), MaterialOverride = _turf, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });

            double h = Ground.HeightAt(g.Forward, g.Right);
            Vector3 basePos = Coords.ToGodot(g.Forward, h, g.Right);
            AddChild(new MeshInstance3D
            {
                Mesh = new CylinderMesh { TopRadius = 0.054f, BottomRadius = 0.054f, Height = 0.02f, RadialSegments = 16 },
                MaterialOverride = cup, Position = basePos + new Vector3(0, -0.003f, 0),
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            });
            AddChild(new MeshInstance3D
            {
                Mesh = new CylinderMesh { TopRadius = 0.0125f, BottomRadius = 0.0125f, Height = 2.4f, RadialSegments = 8 },
                MaterialOverride = pole, Position = basePos + new Vector3(0, 1.2f, 0),
            });
            var flagMat = new ShaderMaterial { Shader = flagShader };
            flagMat.SetShaderParameter("color", g.Flag);
            var flag = new MeshInstance3D
            {
                Mesh = new PlaneMesh { Size = new Vector2(0.6f, 0.42f), SubdivideWidth = 10, SubdivideDepth = 2, Orientation = PlaneMesh.OrientationEnum.Z, CenterOffset = new Vector3(0.3f, 0, 0) },
                MaterialOverride = flagMat, Position = basePos + new Vector3(0.012f, 2.17f, 0),
            };
            AddChild(flag);
        }
    }

    private void BuildSigns()
    {
        var board = new StandardMaterial3D { AlbedoColor = new Color(0.08f, 0.22f, 0.13f), Roughness = 0.7f };
        var post = new StandardMaterial3D { AlbedoColor = new Color(0.92f, 0.92f, 0.9f), Roughness = 0.6f };
        foreach (var g in Ground.Greens)
        {
            // Board behind each green, facing the tee.
            double f = g.Forward + g.Radius + 4.5, r = g.Right;
            double h = Ground.HeightAt(f, r);
            Vector3 p = Coords.ToGodot(f, h, r);
            float w = 1.8f + (float)g.Forward * 0.010f, ht = w * 0.5f;
            var root = new Node3D { Position = p };
            AddChild(root);
            root.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(w, ht, 0.12f) }, MaterialOverride = board, Position = new Vector3(0, ht * 0.5f + 0.9f, 0) });
            foreach (float sx in new[] { -w * 0.38f, w * 0.38f })
                root.AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(0.12f, 0.95f, 0.12f) }, MaterialOverride = post, Position = new Vector3(sx, 0.47f, 0) });
            root.AddChild(new Label3D
            {
                Text = g.Label,
                FontSize = 256,
                PixelSize = ht * 0.0028f,
                OutlineSize = 0,
                Modulate = new Color(1, 1, 1),
                Position = new Vector3(0, ht * 0.5f + 0.9f, 0.065f),
                Shaded = false,
                DoubleSided = false,
            });
        }
    }

    private void BuildMat()
    {
        var turf = new StandardMaterial3D
        {
            AlbedoTexture = _grassTex,
            AlbedoColor = new Color(0.32f, 0.55f, 0.36f),
            Uv1Scale = new Vector3(6, 6, 6),
            Roughness = 1f,
        };
        AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(1.5f, 0.03f, 1.5f) }, MaterialOverride = turf, Position = new Vector3(0, 0.0f, 0) });
        var edge = new StandardMaterial3D { AlbedoColor = new Color(0.12f, 0.14f, 0.12f), Roughness = 0.9f };
        AddChild(new MeshInstance3D { Mesh = new BoxMesh { Size = new Vector3(1.6f, 0.025f, 1.6f) }, MaterialOverride = edge, Position = new Vector3(0, -0.004f, 0) });
        // Tee markers either side of the bay.
        var marker = new StandardMaterial3D { AlbedoColor = new Color(0.95f, 0.95f, 0.95f), Roughness = 0.35f };
        foreach (float x in new[] { -2.2f, 2.2f })
            AddChild(new MeshInstance3D { Mesh = new SphereMesh { Radius = 0.06f, Height = 0.12f }, MaterialOverride = marker, Position = new Vector3(x, 0.06f, -0.4f) });
    }

    // ---------------------------------------------------------------- trees and grass

    private void BuildTrees()
    {
        var rnd = new Random(42);
        void Plant(double f, double r)
        {
            double h = Ground.HeightAt(f, r);
            Vector3 p = Coords.ToGodot(f, h, r);
            float scale = 0.75f + (float)rnd.NextDouble() * 0.7f;
            float yaw = (float)(rnd.NextDouble() * Math.Tau);
            bool conifer = rnd.NextDouble() < 0.35;
            float trunkH = conifer ? 3f * scale : 4.5f * scale;
            _treeTrunk.Add(new Transform3D(new Basis(Vector3.Up, yaw).Scaled(new Vector3(scale, trunkH, scale)), p + new Vector3(0, trunkH * 0.5f, 0)));
            if (conifer)
            {
                var c = new Color(0.13f, 0.27f + (float)rnd.NextDouble() * 0.06f, 0.15f);
                _treeConifer.Add(new Transform3D(new Basis(Vector3.Up, yaw).Scaled(new Vector3(scale * 2.6f, scale * 11f, scale * 2.6f)), p + new Vector3(0, trunkH + scale * 4.2f, 0)));
                _coniferColors.Add(c);
            }
            else
            {
                int blobs = 2 + rnd.Next(2);
                for (int b = 0; b < blobs; b++)
                {
                    float s = scale * (3.2f + (float)rnd.NextDouble() * 1.6f);
                    var off = new Vector3((float)(rnd.NextDouble() - 0.5) * 2.4f * scale, trunkH + s * 0.55f + b * 1.3f * scale, (float)(rnd.NextDouble() - 0.5) * 2.4f * scale);
                    _treeCanopy.Add(new Transform3D(new Basis(Vector3.Up, yaw).Scaled(new Vector3(s, s * 0.85f, s)), p + off));
                    float gshift = (float)rnd.NextDouble();
                    _canopyColors.Add(new Color(0.24f + gshift * 0.14f, 0.38f + gshift * 0.10f, 0.12f + gshift * 0.04f));
                }
            }
        }

        // Tree lines down both sides of the range, a dense wall at the back, and scattered clumps on the hills.
        for (double f = -30; f < 400; f += 7 + rnd.NextDouble() * 6)
            foreach (int side in new[] { -1, 1 })
                for (int row = 0; row < 3; row++)
                    if (rnd.NextDouble() < 0.85)
                        Plant(f + rnd.NextDouble() * 5, side * (RangeGround.RangeHalfWidth + 8 + row * 9 + rnd.NextDouble() * 8));
        for (double r = -160; r < 160; r += 6 + rnd.NextDouble() * 5)
            for (int row = 0; row < 3; row++)
                Plant(RangeGround.RangeEnd + 14 + row * 10 + rnd.NextDouble() * 8, r + rnd.NextDouble() * 4);
        for (int i = 0; i < 500; i++)
        {
            double f = -400 + rnd.NextDouble() * 1400, r = (rnd.NextDouble() - 0.5) * 1200;
            if (Math.Abs(r) < RangeGround.RangeHalfWidth + 40 && f > -60 && f < RangeGround.RangeEnd + 60) continue;
            Plant(f, r);
        }

        var foliage = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/foliage.gdshader") };
        foliage.SetShaderParameter("noise_tex", _noise);
        var conMat = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/foliage.gdshader") };
        conMat.SetShaderParameter("noise_tex", _noise);
        conMat.SetShaderParameter("lumpiness", 0.25f);
        var bark = new StandardMaterial3D { AlbedoColor = new Color(0.25f, 0.18f, 0.12f), Roughness = 1f };

        _canopy = MakeMulti(new SphereMesh { Radius = 0.5f, Height = 1f, RadialSegments = 14, Rings = 8 }, foliage, _treeCanopy, _canopyColors, "Canopy");
        _conifers = MakeMulti(new CylinderMesh { TopRadius = 0f, BottomRadius = 0.5f, Height = 1f, RadialSegments = 10, Rings = 3 }, conMat, _treeConifer, _coniferColors, "Conifers");
        _trunks = MakeMulti(new CylinderMesh { TopRadius = 0.12f, BottomRadius = 0.2f, Height = 1f, RadialSegments = 6 }, bark, _treeTrunk, null, "Trunks");
    }

    private MultiMeshInstance3D MakeMulti(Mesh mesh, Material mat, List<Transform3D> xf, List<Color>? colors, string name)
    {
        var mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = colors != null, Mesh = mesh, InstanceCount = xf.Count };
        for (int i = 0; i < xf.Count; i++)
        {
            mm.SetInstanceTransform(i, xf[i]);
            if (colors != null) mm.SetInstanceColor(i, colors[i]);
        }
        var mi = new MultiMeshInstance3D { Multimesh = mm, MaterialOverride = mat, Name = name };
        AddChild(mi);
        return mi;
    }

    /// <summary>Applies preset-dependent detail: grass density, tree count, tree shadows.</summary>
    public void ApplyDetail(int grassInstances, float treeFraction, bool treeShadows)
    {
        foreach (var mi in new[] { _canopy, _conifers, _trunks })
        {
            if (mi == null) continue;
            mi.Multimesh.VisibleInstanceCount = treeFraction >= 1 ? -1 : (int)(mi.Multimesh.InstanceCount * treeFraction);
            mi.CastShadow = treeShadows ? GeometryInstance3D.ShadowCastingSetting.On : GeometryInstance3D.ShadowCastingSetting.Off;
        }

        _grass?.QueueFree();
        _grass = null;
        if (grassInstances <= 0) return;

        var mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, Mesh = GrassClump(), InstanceCount = grassInstances };
        var rnd = new Random(3);
        for (int i = 0; i < grassInstances; i++)
        {
            // Denser near the tee: forward distance follows a squared distribution.
            double u = rnd.NextDouble();
            double f = -14 + u * u * 40;
            double r = (rnd.NextDouble() - 0.5) * (24 + f * 0.8);
            if (Math.Abs(f) < 1.2 && Math.Abs(r) < 1.2) { f += 3; }
            float s = 0.45f + (float)rnd.NextDouble() * 0.45f;
            var basis = new Basis(Vector3.Up, (float)(rnd.NextDouble() * Math.Tau)).Scaled(new Vector3(s, s, s));
            mm.SetInstanceTransform(i, new Transform3D(basis, Coords.ToGodot(f, Ground.HeightAt(f, r), r)));
            float t = 0.85f + (float)rnd.NextDouble() * 0.3f;
            mm.SetInstanceColor(i, new Color(t, t, t * 0.95f));
        }
        var mat = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/grassblade.gdshader") };
        _grass = new MultiMeshInstance3D { Multimesh = mm, MaterialOverride = mat, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, Name = "Grass" };
        _grass.VisibilityRangeEnd = 45;
        AddChild(_grass);
    }

    private static ArrayMesh GrassClump()
    {
        var rnd = new Random(11);
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        for (int b = 0; b < 9; b++)
        {
            float ang = (float)(rnd.NextDouble() * Math.Tau);
            float rad = (float)rnd.NextDouble() * 0.06f;
            var basePos = new Vector3(Mathf.Cos(ang) * rad, 0, Mathf.Sin(ang) * rad);
            float h = 0.05f + (float)rnd.NextDouble() * 0.07f;
            float w = 0.006f + (float)rnd.NextDouble() * 0.004f;
            float yaw = (float)(rnd.NextDouble() * Math.Tau);
            var side = new Vector3(Mathf.Cos(yaw), 0, Mathf.Sin(yaw)) * w;
            var lean = new Vector3(Mathf.Sin(yaw), 0, -Mathf.Cos(yaw)) * h * 0.35f;
            st.SetUV(new Vector2(0, 0)); st.AddVertex(basePos - side);
            st.SetUV(new Vector2(1, 0)); st.AddVertex(basePos + side);
            st.SetUV(new Vector2(0.5f, 1)); st.AddVertex(basePos + lean + new Vector3(0, h, 0));
        }
        st.GenerateNormals();
        return st.Commit();
    }
}
