using System;
using System.Collections.Generic;
using System.Diagnostics;
using Godot;
using OpenTee.Physics;

namespace OpenTee.Game;

/// <summary>
/// Builds a course from its package: GPU-displaced terrain chunks at four detail levels, the aerial-photo
/// backdrop, ocean and ponds, buildings, trees and shrubs, flags and tee markers.
/// </summary>
public partial class CourseWorld : GolfWorld
{
    public CourseInfo Info { get; }
    public CourseGround Course { get; private set; } = null!;
    public override IGround Ground => Course;

    private const int ChunkM = 128;
    private static readonly int[] LodStep = { 1, 2, 4, 8 };
    private readonly List<MeshInstance3D>[] _lods = { new(), new(), new(), new() };
    private Foliage.Built _foliage = null!;
    private readonly List<int> _shrubTotals = new();
    private Node3D _flags = null!, _teeMarkers = null!;
    private NoiseTexture2D _noise = null!;
    private ShaderMaterial _terrain = null!;
    private readonly Dictionary<(int, int, int), ArrayMesh> _meshCache = new();

    public CourseWorld(CourseInfo info) { Info = info; }
    public CourseWorld() { Info = new CourseInfo(); }

    public void Build()
    {
        var sw = Stopwatch.StartNew();
        Course = new CourseGround(Info);
        _noise = MakeNoise();
        BuildEnvironment(0.00022f, new Vector3(-38, 140, 0));
        long tGround = sw.ElapsedMilliseconds;
        BuildTerrain();
        long tTerrain = sw.ElapsedMilliseconds;
        BuildBackdrop();
        BuildWater();
        BuildBuildings();
        BuildFoliage();
        _flags = new Node3D { Name = "Flags" };
        AddChild(_flags);
        _teeMarkers = new Node3D { Name = "TeeMarkers" };
        AddChild(_teeMarkers);
        GD.Print($"Course {Info.Name}: ground {tGround} ms, terrain {tTerrain - tGround} ms, total {sw.ElapsedMilliseconds} ms; " +
                 $"{_foliage.Trees.Count + _foliage.Shrubs.Count} foliage chunks");
    }

    // ---------------------------------------------------------------- coordinates

    /// <summary>Godot (x, z) of height texel (0, 0): physics Z0 east, -X0 north.</summary>
    private Vector2 GridOrigin => new((float)Info.Height.Z0, (float)-Info.Height.X0);

    public Vector3 ToGodot(double x, double z) => Coords.ToGodot(x, Course.HeightAt(x, z), z);

    // ---------------------------------------------------------------- terrain

    private void BuildTerrain()
    {
        var h = Info.Height;
        int cols = h.Cols, rows = h.Rows;
        float[] H = Course.Heights;

        var hb = new byte[H.Length * 4];
        Buffer.BlockCopy(H, 0, hb, 0, hb.Length);
        var heightTex = ImageTexture.CreateFromImage(Image.CreateFromData(cols, rows, false, Image.Format.Rf, hb));

        // Normals from the lidar heights (Godot frame: +x east, +z south).
        var nb = new byte[cols * rows * 4];
        float inv2 = 1f / (2f * (float)h.Res);
        for (int r = 0; r < rows; r++)
        {
            int ru = Math.Max(r - 1, 0), rd = Math.Min(r + 1, rows - 1);
            for (int c = 0; c < cols; c++)
            {
                int cl = Math.Max(c - 1, 0), cr = Math.Min(c + 1, cols - 1);
                float dx = (H[r * cols + cr] - H[r * cols + cl]) * inv2;
                float dz = (H[rd * cols + c] - H[ru * cols + c]) * inv2;
                var n = new Vector3(-dx, 1, -dz).Normalized();
                int i = (r * cols + c) * 4;
                nb[i] = (byte)(n.X * 127.5f + 127.5f);
                nb[i + 1] = (byte)(n.Y * 127.5f + 127.5f);
                nb[i + 2] = (byte)(n.Z * 127.5f + 127.5f);
                nb[i + 3] = 255;
            }
        }
        var nImg = Image.CreateFromData(cols, rows, false, Image.Format.Rgba8, nb);
        nImg.GenerateMipmaps();
        var normalTex = ImageTexture.CreateFromImage(nImg);

        // Splat map from the surface map.
        var s = Info.Surface;
        byte[] S = Course.SurfaceMap;
        var sb = new byte[S.Length * 4];
        for (int i = 0; i < S.Length; i++)
        {
            byte code = S[i];
            byte look = (byte)(code & 0x7F);
            bool outside = (code & Look.Outside) != 0;
            byte mow = 0, sand = 0, path = 0, aerial = 0;
            switch (look)
            {
                case Look.FirstCut: mow = 102; break;
                case Look.Fairway: case Look.Tee: mow = 191; break;
                case Look.Fringe: mow = 222; break;
                case Look.Green: mow = 255; break;
                case Look.Bunker: sand = 255; break;
                case Look.CartPath: path = 255; break;
                case Look.Rough: break;
                case Look.Water: aerial = 255; break;
                default: aerial = 255; break;
            }
            if (outside && look != Look.CartPath) aerial = 255;
            int j = i * 4;
            sb[j] = mow; sb[j + 1] = sand; sb[j + 2] = path; sb[j + 3] = aerial;
        }
        // Soften the 0.5 m stair-steps: the shader thresholds each channel near 0.5, so the edge follows the blurred shape.
        BlurChannel(sb, s.Cols, s.Rows, 0, 2);
        BlurChannel(sb, s.Cols, s.Rows, 1, 1);
        BlurChannel(sb, s.Cols, s.Rows, 2, 2);
        BlurChannel(sb, s.Cols, s.Rows, 3, 2);
        var sImg = Image.CreateFromData(s.Cols, s.Rows, false, Image.Format.Rgba8, sb);
        sImg.GenerateMipmaps();
        var splatTex = ImageTexture.CreateFromImage(sImg);

        var st = Info.Stripe;
        var stripeTex = ImageTexture.CreateFromImage(Image.CreateFromData(st.Cols, st.Rows, false, Image.Format.R8, CourseLibrary.ReadGz(Info, st.File)));

        _terrain = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/course_terrain.gdshader") };
        var m = _terrain;
        m.SetShaderParameter("height_tex", heightTex);
        m.SetShaderParameter("normal_tex", normalTex);
        m.SetShaderParameter("splat_tex", splatTex);
        m.SetShaderParameter("stripe_tex", stripeTex);
        m.SetShaderParameter("aerial_tex", LoadTexture(Info.Aerial.File));
        m.SetShaderParameter("grass_albedo", GD.Load<Texture2D>("res://assets/textures/Grass004/Grass004_1K-JPG_Color.jpg"));
        m.SetShaderParameter("grass_normal", GD.Load<Texture2D>("res://assets/textures/Grass004/Grass004_1K-JPG_NormalGL.jpg"));
        m.SetShaderParameter("dirt_albedo", GD.Load<Texture2D>("res://assets/textures/Ground037/Ground037_1K-JPG_Color.jpg"));
        m.SetShaderParameter("variation", _noise);
        m.SetShaderParameter("grid_origin", GridOrigin);
        m.SetShaderParameter("grid_res", (float)h.Res);
        m.SetShaderParameter("grid_size", new Vector2I(cols, rows));
        m.SetShaderParameter("surf_res", (float)s.Res);
        m.SetShaderParameter("surf_size", new Vector2(s.Cols, s.Rows));
        m.SetShaderParameter("stripe_res", (float)st.Res);
        m.SetShaderParameter("stripe_size", new Vector2I(st.Cols, st.Rows));
        m.SetShaderParameter("aerial_size_m", new Vector2((float)Info.Aerial.WidthM, (float)Info.Aerial.HeightM));

        // Chunks: every chunk has one instance per detail level; visibility ranges pick the one drawn.
        var root = new Node3D { Name = "Terrain" };
        AddChild(root);
        int spanX = cols - 1, spanZ = rows - 1; // metres at 1 m resolution
        for (int cz = 0; cz * ChunkM < spanZ; cz++)
            for (int cx = 0; cx * ChunkM < spanX; cx++)
            {
                int c0 = cx * ChunkM, r0 = cz * ChunkM;
                int wM = Math.Min(ChunkM, spanX - c0), hM = Math.Min(ChunkM, spanZ - r0);
                float lo = float.MaxValue, hi = float.MinValue;
                for (int r = r0; r <= r0 + hM; r++)
                    for (int c = c0; c <= c0 + wM; c++)
                    {
                        float v = H[r * cols + c];
                        if (v < lo) lo = v;
                        if (v > hi) hi = v;
                    }
                var pos = new Vector3(GridOrigin.X + c0 * (float)h.Res, 0, GridOrigin.Y + r0 * (float)h.Res);
                for (int l = 0; l < LodStep.Length; l++)
                {
                    var mi = new MeshInstance3D
                    {
                        Mesh = ChunkMesh(wM, hM, LodStep[l]),
                        MaterialOverride = _terrain,
                        Position = pos,
                        CustomAabb = new Aabb(new Vector3(0, lo - 3, 0), new Vector3(wM, hi - lo + 4, hM)),
                        CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                        Name = $"T{l}_{cx}_{cz}",
                    };
                    root.AddChild(mi);
                    _lods[l].Add(mi);
                }
            }
    }

    /// <summary>Separable box blur of one channel of an RGBA8 buffer, radius in texels.</summary>
    private static void BlurChannel(byte[] rgba, int w, int h, int ch, int radius)
    {
        var tmp = new byte[w * h];
        int n = 2 * radius + 1;
        for (int y = 0; y < h; y++)
        {
            int row = y * w, sum = 0;
            for (int k = -radius; k <= radius; k++) sum += rgba[(row + Math.Clamp(k, 0, w - 1)) * 4 + ch];
            for (int x = 0; x < w; x++)
            {
                tmp[row + x] = (byte)(sum / n);
                sum += rgba[(row + Math.Min(x + radius + 1, w - 1)) * 4 + ch] - rgba[(row + Math.Max(x - radius, 0)) * 4 + ch];
            }
        }
        for (int x = 0; x < w; x++)
        {
            int sum = 0;
            for (int k = -radius; k <= radius; k++) sum += tmp[Math.Clamp(k, 0, h - 1) * w + x];
            for (int y = 0; y < h; y++)
            {
                rgba[(y * w + x) * 4 + ch] = (byte)(sum / n);
                sum += tmp[Math.Min(y + radius + 1, h - 1) * w + x] - tmp[Math.Max(y - radius, 0) * w + x];
            }
        }
    }

    /// <summary>A flat grid of <paramref name="wM"/> x <paramref name="hM"/> metres at one vertex per <paramref name="step"/> m, with a skirt.</summary>
    private ArrayMesh ChunkMesh(int wM, int hM, int step)
    {
        int nx = (wM + step - 1) / step, nz = (hM + step - 1) / step;
        if (_meshCache.TryGetValue((nx, nz, step), out var cached)) return cached;
        int vx = nx + 1, vz = nz + 1;
        var verts = new List<Vector3>(vx * vz + 2 * (vx + vz));
        var colors = new List<Color>(verts.Capacity);
        var idx = new List<int>(nx * nz * 6 + (vx + vz) * 12);
        for (int j = 0; j < vz; j++)
            for (int i = 0; i < vx; i++)
            {
                verts.Add(new Vector3(Math.Min(i * step, wM), 0, Math.Min(j * step, hM)));
                colors.Add(new Color(0, 0, 0));
            }
        for (int j = 0; j < nz; j++)
            for (int i = 0; i < nx; i++)
            {
                int a = j * vx + i, b = a + 1, c = a + vx, d = c + 1;
                idx.Add(a); idx.Add(b); idx.Add(c);
                idx.Add(b); idx.Add(d); idx.Add(c);
            }
        // Skirt: the perimeter again, pushed down in the shader, joined to the edge from both sides.
        var ring = new List<int>();
        for (int i = 0; i < vx; i++) ring.Add(i);
        for (int j = 1; j < vz; j++) ring.Add(j * vx + nx);
        for (int i = nx - 1; i >= 0; i--) ring.Add(nz * vx + i);
        for (int j = nz - 1; j > 0; j--) ring.Add(j * vx);
        int baseSkirt = verts.Count;
        foreach (int e in ring) { verts.Add(verts[e]); colors.Add(new Color(1, 0, 0)); }
        for (int k = 0; k < ring.Count; k++)
        {
            int k2 = (k + 1) % ring.Count;
            int e0 = ring[k], e1 = ring[k2], s0 = baseSkirt + k, s1 = baseSkirt + k2;
            idx.Add(e0); idx.Add(s0); idx.Add(e1);
            idx.Add(e1); idx.Add(s0); idx.Add(s1);
            idx.Add(e0); idx.Add(e1); idx.Add(s0);
            idx.Add(e1); idx.Add(s1); idx.Add(s0);
        }
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = verts.ToArray();
        var normals = new Vector3[verts.Count];
        Array.Fill(normals, Vector3.Up);
        arrays[(int)Mesh.ArrayType.Normal] = normals;
        arrays[(int)Mesh.ArrayType.Color] = colors.ToArray();
        arrays[(int)Mesh.ArrayType.Index] = idx.ToArray();
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        _meshCache[(nx, nz, step)] = mesh;
        return mesh;
    }

    private Texture2D LoadTexture(string file) => CourseLibrary.LoadTexture(Info, file) ?? throw new System.IO.FileNotFoundException($"{Info.Dir}/{file} missing");

    // ---------------------------------------------------------------- backdrop, water, buildings

    private void BuildBackdrop()
    {
        var b = Info.Backdrop;
        if (string.IsNullOrEmpty(b.File)) return;
        float[] BH = CourseLibrary.ReadHeights(Info, new GridInfo { File = b.File, Cols = b.Cols, Rows = b.Rows, Min = b.Min, Scale = b.Scale });
        double BackH(double x, double z)
        {
            double c = Math.Clamp((z - b.Z0) / b.Res, 0, b.Cols - 1.001), r = Math.Clamp((b.X0 - x) / b.Res, 0, b.Rows - 1.001);
            int c0 = (int)c, r0 = (int)r;
            double fc = c - c0, fr = r - r0;
            int i = r0 * b.Cols + c0;
            return (BH[i] * (1 - fc) + BH[i + 1] * fc) * (1 - fr) + (BH[i + b.Cols] * (1 - fc) + BH[i + b.Cols + 1] * fc) * fr;
        }
        var h = Info.Height;
        double dx0 = h.X0 - (h.Rows - 1) * h.Res, dx1 = h.X0, dz0 = h.Z0, dz1 = h.Z0 + (h.Cols - 1) * h.Res;
        bool Inside(double x, double z, double m) => x > dx0 + m && x < dx1 - m && z > dz0 + m && z < dz1 - m;

        const double step = 20;
        double half = b.X0;
        int n = (int)(2 * half / step) + 1;
        var verts = new Vector3[n * n];
        for (int j = 0; j < n; j++)
            for (int i = 0; i < n; i++)
            {
                double x = half - j * step, z = -half + i * step;
                double y = Inside(x, z, 0) ? Course.HeightAt(x, z) - 1.0 : BackH(x, z);
                verts[j * n + i] = Coords.ToGodot(x, y, z);
            }
        var idx = new List<int>();
        for (int j = 0; j < n - 1; j++)
            for (int i = 0; i < n - 1; i++)
            {
                int a = j * n + i, bb = a + 1, c = a + n, d = c + 1;
                bool allIn = true;
                foreach (int v in new[] { a, bb, c, d })
                {
                    var p = Coords.ToPhysics(verts[v]);
                    if (!Inside(p.X, p.Z, 25)) { allIn = false; break; }
                }
                if (allIn) continue;
                // Rows run south (+z in Godot), columns east (+x): a,b,c is clockwise from above.
                idx.Add(a); idx.Add(bb); idx.Add(c);
                idx.Add(bb); idx.Add(d); idx.Add(c);
            }
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        foreach (var v in verts) st.AddVertex(v);
        foreach (int i in idx) st.AddIndex(i);
        st.GenerateNormals();
        var mat = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/backdrop.gdshader") };
        mat.SetShaderParameter("aerial_tex", LoadTexture(b.Aerial));
        mat.SetShaderParameter("origin", new Vector2((float)-half, (float)-half));
        mat.SetShaderParameter("size_m", new Vector2((float)(2 * half), (float)(2 * half)));
        mat.SetShaderParameter("gain", 0.95f);
        AddChild(new MeshInstance3D { Mesh = st.Commit(), MaterialOverride = mat, Name = "Backdrop", CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
    }

    private void BuildWater()
    {
        var mat = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/water.gdshader") };
        mat.SetShaderParameter("noise_tex", _noise);
        if (Info.SeaLevel)
        {
            AddChild(new MeshInstance3D
            {
                Mesh = new PlaneMesh { Size = new Vector2(40000, 40000) },
                MaterialOverride = mat, Position = new Vector3(0, 0, 0), Name = "Ocean",
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            });
        }
        foreach (var w in Info.Water)
        {
            var poly = new Vector2[w.Pts.Count];
            for (int i = 0; i < poly.Length; i++) poly[i] = new Vector2((float)w.Pts[i][1], (float)-w.Pts[i][0]);
            int[] tris = Geometry2D.TriangulatePolygon(poly);
            if (tris.Length == 0) continue;
            var st = new SurfaceTool();
            st.Begin(Mesh.PrimitiveType.Triangles);
            st.SetNormal(Vector3.Up);
            foreach (int t in tris) st.AddVertex(new Vector3(poly[t].X, (float)w.Y, poly[t].Y));
            AddChild(new MeshInstance3D { Mesh = st.Commit(), MaterialOverride = mat, Name = "Pond", CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
        }
    }

    private void BuildBuildings()
    {
        if (Info.Buildings.Count == 0) return;
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        var rnd = new Random(5);
        foreach (var b in Info.Buildings)
        {
            int n = b.Pts.Count;
            if (n < 3) continue;
            float y0 = (float)b.Base - 0.5f, y1 = (float)(b.Base + b.H);
            float shade = 0.72f + (float)rnd.NextDouble() * 0.2f;
            var wall = new Color(shade, shade * 0.97f, shade * 0.92f);
            var roof = new Color(0.30f, 0.30f, 0.31f) * (0.8f + (float)rnd.NextDouble() * 0.4f);
            var poly = new Vector2[n];
            for (int i = 0; i < n; i++) poly[i] = new Vector2((float)b.Pts[i][1], (float)-b.Pts[i][0]);
            for (int i = 0; i < n; i++)
            {
                Vector2 p0 = poly[i], p1 = poly[(i + 1) % n];
                Vector3 a = new(p0.X, y0, p0.Y), bb = new(p1.X, y0, p1.Y), c = new(p0.X, y1, p0.Y), d = new(p1.X, y1, p1.Y);
                st.SetColor(wall);
                st.AddVertex(a); st.AddVertex(c); st.AddVertex(bb);
                st.AddVertex(bb); st.AddVertex(c); st.AddVertex(d);
            }
            int[] tris = Geometry2D.TriangulatePolygon(poly);
            st.SetColor(roof);
            for (int t = 0; t < tris.Length; t++) st.AddVertex(new Vector3(poly[tris[t]].X, y1, poly[tris[t]].Y));
        }
        st.GenerateNormals();
        var mat = new StandardMaterial3D { VertexColorUseAsAlbedo = true, Roughness = 0.85f, CullMode = BaseMaterial3D.CullModeEnum.Disabled };
        AddChild(new MeshInstance3D { Mesh = st.Commit(), MaterialOverride = mat, Name = "Buildings" });
    }

    // ---------------------------------------------------------------- foliage

    private void BuildFoliage()
    {
        var f = new Foliage(ChunkM, 9);
        foreach (var t in Info.Trees)
        {
            if (t.Length < 4) continue;
            f.Tree(ToGodot(t[0], t[1]), (float)t[2], (Foliage.Kind)(int)t[3]);
        }
        foreach (var p in CourseLibrary.ReadVegetation(Info))
        {
            var g = ToGodot(p.X, p.Z);
            if (p.Kind == 3) f.Shrub(g, p.Size);
            else f.Tree(g, p.Size, (Foliage.Kind)p.Kind);
        }
        _foliage = f.Build(this, _noise);
        foreach (var mi in _foliage.Shrubs) _shrubTotals.Add(mi.Multimesh.InstanceCount);
        GD.Print($"Foliage: {f.TreeCount} trees, {f.ShrubCount} shrubs");
    }

    public override void ApplyDetail(PresetSpec spec)
    {
        ApplyGrass(spec.Preset);
        // treeNear: full-detail trees; beyond it the low-poly copies take over until treeRange (0 = no limit).
        (float[] lod, float shrubRange, float shrubFraction, float treeNear, float treeRange, bool terrainShadows, float bushNear) = spec.Preset switch
        {
            QualityPreset.Low => (new[] { 120f, 300f, 700f }, 150f, 0.35f, 180f, 900f, false, 0f),
            QualityPreset.Medium => (new[] { 170f, 400f, 900f }, 230f, 0.6f, 170f, 1500f, true, 60f),
            QualityPreset.High => (new[] { 240f, 560f, 1200f }, 330f, 1f, 420f, 0f, true, 110f),
            _ => (new[] { 320f, 750f, 1600f }, 450f, 1f, 650f, 0f, true, 160f),
        };
        for (int l = 0; l < _lods.Length; l++)
            foreach (var mi in _lods[l])
            {
                mi.VisibilityRangeBegin = l == 0 ? 0 : lod[l - 1];
                mi.VisibilityRangeEnd = l < lod.Length ? lod[l] : 0;
                // No margins: Godot uses them as hysteresis, which can leave a chunk with neither level drawn.
                mi.VisibilityRangeBeginMargin = 0;
                mi.VisibilityRangeEndMargin = 0;
                mi.CastShadow = terrainShadows && l <= 1 ? GeometryInstance3D.ShadowCastingSetting.On : GeometryInstance3D.ShadowCastingSetting.Off;
            }
        // Low keeps the simple trees up close; Medium and up draw card trees there instead.
        bool cards = spec.Preset >= QualityPreset.Medium;
        foreach (var mi in _foliage.TreesDetail)
        {
            mi.Visible = cards;
            mi.VisibilityRangeEnd = treeNear;
            mi.VisibilityRangeEndMargin = 0;
            mi.CastShadow = spec.TreeShadows ? GeometryInstance3D.ShadowCastingSetting.On : GeometryInstance3D.ShadowCastingSetting.Off;
        }
        foreach (var mi in _foliage.Trees)
        {
            mi.Visible = !cards;
            mi.VisibilityRangeEnd = treeNear;
            mi.VisibilityRangeEndMargin = 0;
            mi.CastShadow = spec.TreeShadows ? GeometryInstance3D.ShadowCastingSetting.On : GeometryInstance3D.ShadowCastingSetting.Off;
        }
        foreach (var mi in _foliage.TreesFar)
        {
            mi.VisibilityRangeBegin = treeNear;
            mi.VisibilityRangeBeginMargin = 0;
            mi.VisibilityRangeEnd = treeRange;
            mi.CastShadow = spec.TreeShadows ? GeometryInstance3D.ShadowCastingSetting.On : GeometryInstance3D.ShadowCastingSetting.Off;
        }
        for (int i = 0; i < _foliage.Shrubs.Count; i++)
        {
            var mi = _foliage.Shrubs[i];
            mi.VisibilityRangeEnd = shrubRange;
            // With leaf-card bushes up close, the smooth blobs only fill in beyond them.
            mi.VisibilityRangeBegin = bushNear;
            mi.VisibilityRangeBeginMargin = 0;
            mi.Multimesh.VisibleInstanceCount = shrubFraction >= 1 ? -1 : (int)(_shrubTotals[i] * shrubFraction);
            mi.CastShadow = spec.Preset >= QualityPreset.High ? GeometryInstance3D.ShadowCastingSetting.On : GeometryInstance3D.ShadowCastingSetting.Off;
        }
        foreach (var mi in _foliage.ShrubsDetail)
        {
            mi.Visible = bushNear > 0;
            mi.VisibilityRangeEnd = bushNear;
            mi.VisibilityRangeEndMargin = 0;
            mi.Multimesh.VisibleInstanceCount = shrubFraction >= 1 ? -1 : (int)(mi.Multimesh.InstanceCount * shrubFraction);
            mi.CastShadow = spec.Preset >= QualityPreset.High ? GeometryInstance3D.ShadowCastingSetting.On : GeometryInstance3D.ShadowCastingSetting.Off;
        }
    }

    // ---------------------------------------------------------------- grass blades

    private MultiMeshInstance3D? _grass;

    /// <summary>Blade grass in a patch that follows the camera: none on Low, wider and denser on higher presets.</summary>
    private void ApplyGrass(QualityPreset preset)
    {
        _grass?.QueueFree();
        _grass = null;
        (float radius, float spacing) = preset switch
        {
            QualityPreset.Low => (0f, 0f),
            QualityPreset.Medium => (14f, 0.30f),
            QualityPreset.High => (28f, 0.19f),
            _ => (40f, 0.15f),
        };
        if (radius <= 0) return;
        int n = (int)(2 * radius / spacing);
        var mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = true, Mesh = CourseGrassClump(), InstanceCount = n * n };
        var rnd = new Random(5);
        int k = 0;
        for (int i = 0; i < n; i++)
            for (int j = 0; j < n; j++)
            {
                float x = -radius + (i + (float)rnd.NextDouble()) * spacing;
                float z = -radius + (j + (float)rnd.NextDouble()) * spacing;
                float s = 0.8f + (float)rnd.NextDouble() * 0.5f;
                var basis = new Basis(Vector3.Up, (float)(rnd.NextDouble() * Math.Tau)).Scaled(new Vector3(s, s * (0.8f + (float)rnd.NextDouble() * 0.5f), s));
                mm.SetInstanceTransform(k, new Transform3D(basis, new Vector3(x, 0, z)));
                float t = 0.88f + (float)rnd.NextDouble() * 0.24f;
                mm.SetInstanceColor(k++, new Color(t, t, t * (0.92f + (float)rnd.NextDouble() * 0.1f)));
            }
        var mat = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/course_grass.gdshader") };
        foreach (var name in new[] { "height_tex", "splat_tex", "variation", "grid_origin", "grid_res", "grid_size", "surf_res", "surf_size", "aerial_tex", "aerial_size_m" })
            mat.SetShaderParameter(name, _terrain.GetShaderParameter(name));
        mat.SetShaderParameter("radius", radius);
        _grass = new MultiMeshInstance3D
        {
            Multimesh = mm, MaterialOverride = mat, Name = "Grass",
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            CustomAabb = new Aabb(new Vector3(-1e5f, -1e4f, -1e5f), new Vector3(2e5f, 2e4f, 2e5f)),
        };
        AddChild(_grass);
    }

    /// <summary>One tuft: a dozen bent blades, 9–18 cm tall before the shader scales them by cut.</summary>
    private static ArrayMesh CourseGrassClump()
    {
        var rnd = new Random(17);
        var st = new SurfaceTool();
        st.Begin(Mesh.PrimitiveType.Triangles);
        for (int b = 0; b < 12; b++)
        {
            float ang = (float)(rnd.NextDouble() * Math.Tau);
            float rad = (float)Math.Sqrt(rnd.NextDouble()) * 0.07f;
            var p0 = new Vector3(Mathf.Cos(ang) * rad, 0, Mathf.Sin(ang) * rad);
            float h = 0.09f + (float)rnd.NextDouble() * 0.09f;
            float w = 0.0045f + (float)rnd.NextDouble() * 0.0035f;
            float yaw = (float)(rnd.NextDouble() * Math.Tau);
            var side = new Vector3(Mathf.Cos(yaw), 0, Mathf.Sin(yaw)) * w;
            var bend = new Vector3(Mathf.Sin(yaw), 0, -Mathf.Cos(yaw)) * h * (0.15f + (float)rnd.NextDouble() * 0.35f);
            var p1 = p0 + new Vector3(0, h * 0.55f, 0) + bend * 0.3f;
            var p2 = p0 + new Vector3(0, h, 0) + bend;
            void V(Vector3 v, float u, float t) { st.SetUV(new Vector2(u, t)); st.AddVertex(v); }
            V(p0 - side, 0, 0); V(p0 + side, 1, 0); V(p1 + side * 0.7f, 1, 0.55f);
            V(p0 - side, 0, 0); V(p1 + side * 0.7f, 1, 0.55f); V(p1 - side * 0.7f, 0, 0.55f);
            V(p1 - side * 0.7f, 0, 0.55f); V(p1 + side * 0.7f, 1, 0.55f); V(p2, 0.5f, 1);
        }
        st.GenerateNormals();
        return st.Commit();
    }

    // ---------------------------------------------------------------- flags and tee markers

    /// <summary>Puts a cup and flag on every green at the given pin positions (physics X, Z).</summary>
    public void SetPins(IReadOnlyList<(double X, double Z)> pins, int currentHole)
    {
        foreach (var c in _flags.GetChildren()) c.QueueFree();
        var flagShader = GD.Load<Shader>("res://shaders/flag.gdshader");
        var pole = new StandardMaterial3D { AlbedoColor = new Color(0.95f, 0.95f, 0.92f), Roughness = 0.5f };
        var cup = new StandardMaterial3D { AlbedoColor = new Color(0.03f, 0.03f, 0.03f), Roughness = 1f };
        for (int i = 0; i < pins.Count; i++)
        {
            Vector3 p = ToGodot(pins[i].X, pins[i].Z);
            _flags.AddChild(new MeshInstance3D
            {
                Mesh = new CylinderMesh { TopRadius = 0.054f, BottomRadius = 0.054f, Height = 0.02f, RadialSegments = 18 },
                MaterialOverride = cup, Position = p + new Vector3(0, -0.006f, 0), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
            });
            _flags.AddChild(new MeshInstance3D
            {
                Mesh = new CylinderMesh { TopRadius = 0.0125f, BottomRadius = 0.0125f, Height = 2.4f, RadialSegments = 8 },
                MaterialOverride = pole, Position = p + new Vector3(0, 1.2f, 0),
            });
            var flagMat = new ShaderMaterial { Shader = flagShader };
            flagMat.SetShaderParameter("color", i == currentHole ? new Color(0.95f, 0.15f, 0.12f) : new Color(0.98f, 0.85f, 0.15f));
            _flags.AddChild(new MeshInstance3D
            {
                Mesh = new PlaneMesh { Size = new Vector2(0.6f, 0.42f), SubdivideWidth = 10, SubdivideDepth = 2, Orientation = PlaneMesh.OrientationEnum.Z, CenterOffset = new Vector3(0.3f, 0, 0) },
                MaterialOverride = flagMat, Position = p + new Vector3(0.012f, 2.17f, 0),
            });
        }
    }

    /// <summary>Two tee markers either side of the tee spot, square to the aim line.</summary>
    public void ShowTeeMarkers(Vector3 tee, Vector3 aimDir, TeeSet set)
    {
        foreach (var c in _teeMarkers.GetChildren()) c.QueueFree();
        var color = set switch { TeeSet.Back => new Color(0.08f, 0.08f, 0.09f), TeeSet.Middle => new Color(0.95f, 0.95f, 0.95f), _ => new Color(0.85f, 0.12f, 0.12f) };
        var mat = new StandardMaterial3D { AlbedoColor = color, Roughness = 0.35f };
        Vector3 right = aimDir.Cross(Vector3.Up).Normalized();
        foreach (float side in new[] { -2.6f, 2.6f })
        {
            var p = tee + right * side + aimDir * 0.6f;
            var ph = Coords.ToPhysics(p);
            p.Y = (float)Course.HeightAt(ph.X, ph.Z) + 0.07f;
            _teeMarkers.AddChild(new MeshInstance3D { Mesh = new SphereMesh { Radius = 0.08f, Height = 0.16f }, MaterialOverride = mat, Position = p });
        }
    }
}
