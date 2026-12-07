using System;
using System.Collections.Generic;
using Godot;

namespace OpenTee.Game;

/// <summary>
/// Card trees for Medium and up: a trunk, a few branches and dozens of alpha-cut leaf cards using the atlases in
/// assets/foliage. Every model is 10 m tall; instances scale it to the tree's height. Card normals point out of
/// the crown so a canopy shades like one soft volume instead of a pile of flat planes.
/// </summary>
public static class TreeModels
{
    public const int BroadleafVariants = 4, PineVariants = 3, FirVariants = 3, PalmVariants = 2, BushVariants = 4;

    private static readonly Dictionary<(Foliage.Kind, int), ArrayMesh> Cache = new();
    private static readonly Dictionary<int, ArrayMesh> Bushes = new();
    private static ShaderMaterial? _leafMat, _needleMat, _bushMat;
    private static StandardMaterial3D? _bark;

    public static int Variants(Foliage.Kind kind) => kind switch
    {
        Foliage.Kind.Conifer => PineVariants,
        Foliage.Kind.Fir => FirVariants,
        Foliage.Kind.Palm => PalmVariants,
        _ => BroadleafVariants,
    };

    public static ArrayMesh Get(Foliage.Kind kind, int variant)
    {
        if (kind == Foliage.Kind.Shrub) kind = Foliage.Kind.Broadleaf;
        if (Cache.TryGetValue((kind, variant), out var m)) return m;
        var b = new Builder(new Random(1000 + (int)kind * 31 + variant));
        switch (kind)
        {
            case Foliage.Kind.Conifer: b.Pine(); break;
            case Foliage.Kind.Fir: b.Fir(); break;
            case Foliage.Kind.Palm: b.Palm(); break;
            default: b.Broadleaf(); break;
        }
        m = b.Commit(kind is Foliage.Kind.Conifer or Foliage.Kind.Fir or Foliage.Kind.Palm ? NeedleMat : LeafMat, Bark);
        Cache[(kind, variant)] = m;
        return m;
    }

    /// <summary>A bush 1 m across and 1 m tall with its base at the origin; instances scale it.</summary>
    public static ArrayMesh GetBush(int variant)
    {
        if (Bushes.TryGetValue(variant, out var m)) return m;
        var b = new Builder(new Random(7000 + variant));
        b.Bush();
        m = b.Commit(BushMat, Bark);
        Bushes[variant] = m;
        return m;
    }

    private static ShaderMaterial LeafMat => _leafMat ??= Leaves("res://assets/foliage/leaves_broad.png");
    // Coastal scrub is greyer and duller than tree leaves.
    private static ShaderMaterial BushMat
    {
        get
        {
            if (_bushMat != null) return _bushMat;
            _bushMat = Leaves("res://assets/foliage/leaves_broad.png");
            _bushMat.SetShaderParameter("desaturate", 0.3f);
            _bushMat.SetShaderParameter("gain", 0.6f);
            return _bushMat;
        }
    }
    private static ShaderMaterial NeedleMat => _needleMat ??= Leaves("res://assets/foliage/needles.png");

    private static ShaderMaterial Leaves(string tex)
    {
        var m = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/tree_leaves.gdshader") };
        m.SetShaderParameter("leaves", GD.Load<Texture2D>(tex));
        return m;
    }

    // Bark: ambientCG Bark012 (CC0) re-coloured to a grey-brown pine bark, mapped triplanar in model space
    // (models are 10 m tall, so one tile is about 1.4 m of trunk).
    private static StandardMaterial3D Bark => _bark ??= new StandardMaterial3D
    {
        AlbedoTexture = GD.Load<Texture2D>("res://assets/textures/Bark012/bark_albedo.png"),
        NormalEnabled = true,
        NormalTexture = GD.Load<Texture2D>("res://assets/textures/Bark012/bark_normal.png"),
        NormalScale = 1.4f,
        Uv1Triplanar = true,
        Uv1Scale = new Vector3(0.7f, 0.35f, 0.7f),
        Roughness = 0.95f,
        TextureFilter = BaseMaterial3D.TextureFilterEnum.LinearWithMipmapsAnisotropic,
    };

    private sealed class Builder
    {
        private readonly Random _r;
        private readonly SurfaceTool _leaf = new(), _wood = new();
        public Builder(Random r)
        {
            _r = r;
            _leaf.Begin(Mesh.PrimitiveType.Triangles);
            _wood.Begin(Mesh.PrimitiveType.Triangles);
        }

        private float R => (float)_r.NextDouble();
        private float Range(float a, float b) => a + (b - a) * R;

        public ArrayMesh Commit(Material leaves, Material bark)
        {
            _wood.GenerateNormals();
            var mesh = _wood.Commit();
            mesh.SurfaceSetMaterial(0, bark);
            _leaf.Commit(mesh);
            mesh.SurfaceSetMaterial(1, leaves);
            return mesh;
        }

        // ------------------------------------------------------------ wood

        /// <summary>A tapered tube from a to b (6 sides, open ends).</summary>
        private void Limb(Vector3 a, Vector3 b, float ra, float rb, int sides = 6)
        {
            var axis = (b - a).Normalized();
            var side = Mathf.Abs(axis.Y) < 0.95f ? axis.Cross(Vector3.Up).Normalized() : axis.Cross(Vector3.Right).Normalized();
            var up = side.Cross(axis).Normalized();
            for (int i = 0; i < sides; i++)
            {
                float a0 = Mathf.Tau * i / sides, a1 = Mathf.Tau * (i + 1) / sides;
                Vector3 d0 = side * Mathf.Cos(a0) + up * Mathf.Sin(a0), d1 = side * Mathf.Cos(a1) + up * Mathf.Sin(a1);
                Vector3 p0 = a + d0 * ra, p1 = a + d1 * ra, q0 = b + d0 * rb, q1 = b + d1 * rb;
                _wood.AddVertex(p0); _wood.AddVertex(q0); _wood.AddVertex(p1);
                _wood.AddVertex(p1); _wood.AddVertex(q0); _wood.AddVertex(q1);
            }
        }

        /// <summary>A trunk from the ground to <paramref name="top"/> in a few bent segments, flared at the root.</summary>
        private void Trunk(Vector3 top, float r0, float r1, int sides = 10)
        {
            // Horizontal rings joined into one tube, so bends leave no cracks between segments.
            int segs = 5;
            var wobble = new Vector3(Range(-1, 1), 0, Range(-1, 1)) * 0.12f;
            Vector3 Centre(float t) => new Vector3(top.X * t * t, top.Y * t, top.Z * t * t) + wobble * Mathf.Sin(t * Mathf.Pi);
            float Radius(float t) => t <= 0 ? r0 * 1.45f : Mathf.Lerp(r0, r1, t) * (1f + 0.35f * Mathf.Exp(-t * 18f));
            for (int i = 0; i < segs; i++)
            {
                float t0 = (float)i / segs, t1 = (float)(i + 1) / segs;
                Vector3 c0 = Centre(t0), c1 = Centre(t1);
                float ra = Radius(t0), rb = Radius(t1);
                for (int k = 0; k < sides; k++)
                {
                    float a0 = Mathf.Tau * k / sides, a1 = Mathf.Tau * (k + 1) / sides;
                    var d0 = new Vector3(Mathf.Cos(a0), 0, Mathf.Sin(a0));
                    var d1 = new Vector3(Mathf.Cos(a1), 0, Mathf.Sin(a1));
                    Vector3 p0 = c0 + d0 * ra, p1 = c0 + d1 * ra, q0 = c1 + d0 * rb, q1 = c1 + d1 * rb;
                    _wood.AddVertex(p0); _wood.AddVertex(q0); _wood.AddVertex(p1);
                    _wood.AddVertex(p1); _wood.AddVertex(q0); _wood.AddVertex(q1);
                }
            }
        }

        // ------------------------------------------------------------ leaves

        /// <summary>
        /// One leaf card: base at <paramref name="root"/>, growing along <paramref name="dir"/>, <paramref name="size"/> metres
        /// square, facing roughly <paramref name="face"/>. <paramref name="cell"/> picks the atlas cell; normals come from
        /// <paramref name="centre"/> (the crown's middle); vertex grey is ambient occlusion.
        /// </summary>
        private void Card(Vector3 root, Vector3 dir, Vector3 face, float size, Vector2 cellMin, Vector2 cellSize, Vector3 centre, float ao)
        {
            dir = dir.Normalized();
            var across = dir.Cross(face).Normalized();
            if (across.LengthSquared() < 1e-4f) across = dir.Cross(Vector3.Right).Normalized();
            var half = across * size * 0.5f;
            Vector3 b0 = root - half, b1 = root + half, t0 = root + dir * size - half, t1 = root + dir * size + half;
            void V(Vector3 p, float u, float v)
            {
                var n = (p - centre).Normalized() + new Vector3(0, 0.45f, 0);
                _leaf.SetNormal(n.Normalized());
                float shade = ao * Mathf.Clamp(0.78f + 0.22f * (p.Y - centre.Y) / 3f, 0.55f, 1.1f);
                _leaf.SetColor(new Color(shade, shade, shade));
                _leaf.SetUV(cellMin + new Vector2(u, 1 - v) * cellSize);
                _leaf.AddVertex(p);
            }
            V(b0, 0, 0); V(t0, 0, 1); V(b1, 1, 0);
            V(b1, 1, 0); V(t0, 0, 1); V(t1, 1, 1);
        }

        private Vector2 BroadCell() => new(_r.Next(2) * 0.5f, _r.Next(2) * 0.5f);
        private Vector2 NeedleCell() => new(_r.Next(2) * 0.5f, 0);

        private Vector3 RandomDir()
        {
            float z = Range(-1, 1), a = R * Mathf.Tau, s = Mathf.Sqrt(1 - z * z);
            return new Vector3(s * Mathf.Cos(a), z, s * Mathf.Sin(a));
        }

        // ------------------------------------------------------------ species

        public void Broadleaf()
        {
            var lean = new Vector3(Range(-0.4f, 0.4f), 0, Range(-0.4f, 0.4f));
            float trunkTop = Range(3.6f, 4.6f);
            var top = new Vector3(0, trunkTop, 0) + lean;
            Trunk(top, 0.32f, 0.2f);
            var centre = new Vector3(lean.X, Range(6.2f, 6.8f), lean.Z);
            var radii = new Vector3(Range(2.8f, 3.6f), Range(2.6f, 3.1f), Range(2.8f, 3.6f));
            int branches = 4 + _r.Next(3);
            var tips = new List<Vector3>();
            for (int i = 0; i < branches; i++)
            {
                float a = Mathf.Tau * (i + R * 0.5f) / branches;
                var tip = centre + new Vector3(Mathf.Cos(a) * radii.X * 0.7f, Range(-0.6f, 1.6f), Mathf.Sin(a) * radii.Z * 0.7f);
                var from = top + new Vector3(0, Range(-0.8f, 0.2f), 0);
                Limb(from, tip, 0.13f, 0.04f, 5);
                tips.Add(tip);
            }
            Limb(top, centre + new Vector3(0, radii.Y * 0.6f, 0), 0.16f, 0.05f, 5);
            // Cards: most on the crown's shell around the branch tips, some inside to fill it.
            int cards = 78;
            for (int i = 0; i < cards; i++)
            {
                var d = RandomDir();
                if (d.Y < -0.55f) d.Y = -0.55f + R * 0.2f;
                float shell = i < 60 ? Range(0.68f, 1.02f) : Range(0.3f, 0.65f);
                var p = centre + new Vector3(d.X * radii.X, d.Y * radii.Y, d.Z * radii.Z) * shell;
                var outward = (p - centre).Normalized();
                var growth = (outward + new Vector3(0, 0.6f, 0) + RandomDir() * 0.5f).Normalized();
                var face = (outward + RandomDir() * 0.7f).Normalized();
                float size = Range(1.9f, 2.7f);
                Card(p - growth * size * 0.45f, growth, face, size, BroadCell(), new Vector2(0.5f, 0.5f), centre, shell > 0.65f ? 1f : 0.7f);
            }
        }

        public void Pine()
        {
            // Coastal pine: a leaning, forked trunk and flat, wind-shaped clumps of needles.
            float leanA = R * Mathf.Tau;
            var leanDir = new Vector3(Mathf.Cos(leanA), 0, Mathf.Sin(leanA));
            var fork = leanDir * Range(0.6f, 1.4f) + new Vector3(0, Range(4.5f, 5.5f), 0);
            Trunk(fork, 0.34f, 0.2f);
            int clumps = 3 + _r.Next(3);
            var centre = fork + new Vector3(0, 2.2f, 0);
            for (int c = 0; c < clumps; c++)
            {
                float a = R * Mathf.Tau;
                var cc = fork + new Vector3(Mathf.Cos(a) * Range(1.2f, 3.4f), Range(1.0f, 4.2f), Mathf.Sin(a) * Range(1.2f, 3.4f));
                Limb(fork, cc, 0.15f, 0.05f, 5);
                var rad = new Vector3(Range(1.8f, 2.6f), Range(0.6f, 0.9f), Range(1.8f, 2.6f));
                for (int i = 0; i < 18; i++)
                {
                    var d = RandomDir();
                    var p = cc + new Vector3(d.X * rad.X, d.Y * rad.Y, d.Z * rad.Z) * Range(0.5f, 1f);
                    var outward = (p - cc).Normalized();
                    var growth = (outward * 0.6f + new Vector3(0, 0.9f, 0) + RandomDir() * 0.3f).Normalized();
                    var face = (outward + new Vector3(0, 0.8f, 0) + RandomDir() * 0.4f).Normalized();
                    float size = Range(1.4f, 2.0f);
                    Card(p - growth * size * 0.4f, growth, face, size, NeedleCell(), new Vector2(0.5f, 1f), centre, 1f);
                }
            }
        }

        public void Fir()
        {
            float h = 10f;
            Trunk(new Vector3(0, h, 0), 0.26f, 0.04f, 8);
            var centre = new Vector3(0, h * 0.45f, 0);
            for (float y = 1.4f; y < h - 0.3f; y += Range(0.45f, 0.7f))
            {
                float t = y / h;
                float len = Mathf.Lerp(3.0f, 0.6f, t) * Range(0.85f, 1.1f);
                int n = 8 + _r.Next(3);
                float a0 = R * Mathf.Tau;
                for (int i = 0; i < n; i++)
                {
                    float a = a0 + Mathf.Tau * i / n + Range(-0.2f, 0.2f);
                    var outward = new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a));
                    var growth = (outward + new Vector3(0, Range(-0.35f, -0.05f), 0)).Normalized();
                    var face = (new Vector3(0, 1, 0) + outward * 0.4f).Normalized();
                    Card(new Vector3(0, y, 0) - growth * 0.15f, growth, face, len, NeedleCell(), new Vector2(0.5f, 1f), centre, Mathf.Lerp(0.7f, 1f, t));
                    // A second, steeper card fills the gap under each branch so the tier reads solid.
                    if (i % 2 == 0)
                    {
                        var g2 = (outward + new Vector3(0, -0.6f, 0)).Normalized();
                        Card(new Vector3(0, y, 0), g2, (outward + Vector3.Up).Normalized(), len * 0.8f, NeedleCell(), new Vector2(0.5f, 1f), centre, Mathf.Lerp(0.6f, 0.9f, t));
                    }
                }
            }
        }

        public void Bush()
        {
            // A low dome of leafy twig cards around a few stems.
            var centre = new Vector3(Range(-0.05f, 0.05f), 0.42f, Range(-0.05f, 0.05f));
            for (int i = 0; i < 3; i++)
                Limb(new Vector3(Range(-0.1f, 0.1f), 0, Range(-0.1f, 0.1f)), centre + RandomDir() * 0.25f, 0.025f, 0.01f, 4);
            int cards = 22;
            for (int i = 0; i < cards; i++)
            {
                var d = RandomDir();
                if (d.Y < -0.2f) d.Y = -0.2f + R * 0.3f;
                float shell = i < 16 ? Range(0.6f, 0.95f) : Range(0.2f, 0.55f);
                var p = centre + new Vector3(d.X * 0.5f, d.Y * 0.48f, d.Z * 0.5f) * shell;
                var outward = (p - centre).Normalized();
                var growth = (outward + new Vector3(0, 0.7f, 0) + RandomDir() * 0.4f).Normalized();
                var face = (outward + RandomDir() * 0.6f).Normalized();
                float size = Range(0.5f, 0.72f);
                Card(p - growth * size * 0.45f, growth, face, size, BroadCell(), new Vector2(0.5f, 0.5f), centre, Mathf.Lerp(0.6f, 1f, Mathf.Clamp(p.Y / 0.8f, 0, 1)));
            }
        }

        public void Palm()
        {
            var bend = new Vector3(Range(-0.8f, 0.8f), 0, Range(-0.8f, 0.8f));
            var mid = new Vector3(bend.X * 0.4f, 4.5f, bend.Z * 0.4f);
            var top = new Vector3(bend.X, 8.8f, bend.Z);
            Limb(Vector3.Zero, mid, 0.24f, 0.2f, 7);
            Limb(mid, top, 0.2f, 0.17f, 7);
            int fronds = 13;
            for (int i = 0; i < fronds; i++)
            {
                float a = Mathf.Tau * i / fronds + Range(-0.15f, 0.15f);
                var outward = new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a));
                var growth = (outward + new Vector3(0, Range(-0.5f, 0.45f), 0)).Normalized();
                var face = (Vector3.Up + outward * 0.2f).Normalized();
                Card(top, growth, face, Range(3.2f, 4.0f), NeedleCell(), new Vector2(0.5f, 1f), top, 1f);
            }
        }
    }
}
