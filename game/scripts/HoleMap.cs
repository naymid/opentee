using System;
using System.Collections.Generic;
using Godot;
using OpenTee.Physics;

namespace OpenTee.Game;

/// <summary>
/// Top-down map of the current hole for the bottom-left corner: turned so the tee is at the bottom and the green
/// at the top, drawn from the course's own surface map with hill shading and trees. Over it: the hole line, the
/// pin, every shot played on the hole as a gold ground track, the ball, and the aim line.
/// </summary>
public partial class HoleMap : Control
{
    public static readonly Vector2 MapSize = new(236, 340);
    private const int Supersample = 2;

    private static readonly Color Accent = new(1.0f, 0.77f, 0.18f);
    private static readonly Color Frame = new(0.055f, 0.06f, 0.065f, 0.93f);

    // Map frame: origin at the back tee, U along the hole (tee → green), R to the golfer's right.
    private double _ox, _oz, _ux, _uz, _rx, _rz;
    private double _aMax, _bMin, _scale; // px per metre at MapSize

    private ImageTexture? _tex;
    private int _gen;
    private readonly List<Vector2> _holeLine = new();
    private Vector2 _tee, _pin;
    private readonly List<Vector2[]> _shots = new();
    private Vector2[] _live = Array.Empty<Vector2>();
    private Vector2? _ball, _aim;

    public HoleMap()
    {
        CustomMinimumSize = MapSize;
        MouseFilter = MouseFilterEnum.Ignore;
        ClipContents = true;
    }

    /// <summary>Frames and paints a new hole. Takes a few milliseconds; call once per hole.</summary>
    public void SetHole(CourseGround ground, HoleInfo hole, TeeSet tees, (double X, double Z) pin)
    {
        var back = hole.Tee(TeeSet.Back);
        _ox = back.X; _oz = back.Z;
        double dx = hole.Green.X - _ox, dz = hole.Green.Z - _oz, len = Math.Max(1, Math.Sqrt(dx * dx + dz * dz));
        _ux = dx / len; _uz = dz / len;
        // Physics frame: X north, Z east. Right of "up" is a quarter turn clockwise.
        _rx = -_uz; _rz = _ux;

        double aMin = double.MaxValue, aMax = double.MinValue, bMin = double.MaxValue, bMax = double.MinValue;
        void Grow(double x, double z)
        {
            var (a, b) = ToFrame(x, z);
            aMin = Math.Min(aMin, a); aMax = Math.Max(aMax, a);
            bMin = Math.Min(bMin, b); bMax = Math.Max(bMax, b);
        }
        foreach (var t in hole.Tees.Values) Grow(t.X, t.Z);
        foreach (var p in hole.Path) Grow(p[0], p[1]);
        foreach (var p in hole.Green.Outline) Grow(p[0], p[1]);
        foreach (var p in hole.Pins) Grow(p[0], p[1]);
        Grow(hole.Green.X, hole.Green.Z);
        aMin -= 18; aMax += 28;
        double mid = (bMin + bMax) / 2, half = Math.Max(42, (bMax - bMin) / 2 + 22);
        bMin = mid - half; bMax = mid + half;
        // Fill the panel's shape: widen a long hole, lengthen a wide one, keeping it centred.
        double aw = aMax - aMin, bw = bMax - bMin, want = MapSize.X / MapSize.Y;
        if (bw / aw < want) { double nb = aw * want; bMin -= (nb - bw) / 2; bw = nb; }
        else { double na = bw / want; aMin -= (na - aw) / 2; aMax += (na - aw) / 2; aw = na; }
        _aMax = aMax; _bMin = bMin; _scale = MapSize.Y / aw;

        // Painting takes ~0.1 s, so it runs off the main thread; the overlays show on a blank map until it lands.
        int gen = ++_gen;
        _tex = null;
        System.Threading.Tasks.Task.Run(() =>
        {
            var img = Paint(ground);
            Callable.From(() =>
            {
                if (gen != _gen || !IsInstanceValid(this)) return;
                _tex = ImageTexture.CreateFromImage(img);
                QueueRedraw();
            }).CallDeferred();
        });

        _holeLine.Clear();
        var tee = hole.Tee(tees);
        _tee = ToMap(tee.X, tee.Z);
        _holeLine.Add(_tee);
        foreach (var p in hole.Path) _holeLine.Add(ToMap(p[0], p[1]));
        _holeLine.Add(ToMap(hole.Green.X, hole.Green.Z));
        _pin = ToMap(pin.X, pin.Z);
        _shots.Clear();
        _shotColors.Clear();
        _others.Clear();
        _live = Array.Empty<Vector2>();
        _ball = _tee;
        _aim = null;
        QueueRedraw();
    }

    public void SetBall(double x, double z) { _ball = ToMap(x, z); QueueRedraw(); }

    /// <summary>Aim line from the ball, or null to hide it (while the ball is moving).</summary>
    public void SetAim((double X, double Z)? target)
    {
        _aim = target.HasValue ? ToMap(target.Value.X, target.Value.Z) : null;
        QueueRedraw();
    }

    /// <summary>The shot in the air, as world points (physics X, Z).</summary>
    public void SetLive(IReadOnlyList<Vec3> pts)
    {
        _live = Track(pts);
        QueueRedraw();
    }

    /// <summary>Keeps a finished shot's ground track on the map until the hole changes (in the player's colour when given).</summary>
    public void AddShot(IReadOnlyList<TrajectoryPoint> traj, Color? color = null)
    {
        var pts = new List<Vec3>(traj.Count);
        foreach (var p in traj) pts.Add(p.Position);
        _shots.Add(Track(pts));
        _shotColors.Add(color ?? Accent);
        _live = Array.Empty<Vector2>();
        QueueRedraw();
    }

    /// <summary>Takes the last shot's track off the map (a mulligan).</summary>
    public void RemoveLastShot()
    {
        if (_shots.Count == 0) return;
        _shots.RemoveAt(_shots.Count - 1);
        _shotColors.RemoveAt(_shotColors.Count - 1);
        QueueRedraw();
    }

    /// <summary>Other players' balls on the hole, as coloured dots.</summary>
    public void SetOthers(IReadOnlyList<(double X, double Z, Color Color)> balls)
    {
        _others.Clear();
        foreach (var b in balls) _others.Add((ToMap(b.X, b.Z), b.Color));
        QueueRedraw();
    }

    private readonly List<Color> _shotColors = new();
    private readonly List<(Vector2 At, Color Color)> _others = new();

    private Vector2[] Track(IReadOnlyList<Vec3> pts)
    {
        var o = new List<Vector2>(pts.Count / 4 + 2);
        Vector2 last = new(float.NaN, float.NaN);
        for (int i = 0; i < pts.Count; i++)
        {
            var m = ToMap(pts[i].X, pts[i].Z);
            if (i == 0 || i == pts.Count - 1 || m.DistanceSquaredTo(last) > 2.25f) { o.Add(m); last = m; }
        }
        return o.ToArray();
    }

    private (double a, double b) ToFrame(double x, double z)
    {
        double px = x - _ox, pz = z - _oz;
        return (px * _ux + pz * _uz, px * _rx + pz * _rz);
    }

    private Vector2 ToMap(double x, double z)
    {
        var (a, b) = ToFrame(x, z);
        return new Vector2((float)((b - _bMin) * _scale), (float)((_aMax - a) * _scale));
    }

    // ---------------------------------------------------------------- painting

    private Image Paint(CourseGround g)
    {
        int w = (int)MapSize.X * Supersample, h = (int)MapSize.Y * Supersample;
        double mpp = 1.0 / (_scale * Supersample); // metres per texel
        var px = new byte[w * h * 3];
        // Sun from the upper left of the map, as on a printed course guide.
        double lx = -_rx + _ux, lz = -_rz + _uz, ll = Math.Sqrt(lx * lx + lz * lz);
        lx /= ll; lz /= ll;
        double e = Math.Max(0.5, mpp);
        for (int y = 0; y < h; y++)
        {
            double a = _aMax - (y + 0.5) * mpp;
            for (int x = 0; x < w; x++)
            {
                double b = _bMin + (x + 0.5) * mpp;
                double wx = _ox + _ux * a + _rx * b, wz = _oz + _uz * a + _rz * b;
                byte code = g.LookAt(wx, wz);
                byte look = (byte)(code & 0x7F);
                var c = ColorOf(look);
                if (look is not (Look.Water or Look.Ocean))
                {
                    // Slope toward the sun lights up, away from it shades; 3x exaggerated so gentle ground still reads.
                    double hx = (g.HeightAt(wx + e, wz) - g.HeightAt(wx - e, wz)) / (2 * e);
                    double hz = (g.HeightAt(wx, wz + e) - g.HeightAt(wx, wz - e)) / (2 * e);
                    double shade = Math.Clamp(1 + 3.0 * (hx * lx + hz * lz), 0.62, 1.32);
                    c = new Color((float)(c.R * shade), (float)(c.G * shade), (float)(c.B * shade));
                }
                if ((code & Look.Outside) != 0) c = c.Lerp(Frame, 0.45f);
                int i = (y * w + x) * 3;
                px[i] = (byte)Math.Clamp(c.R * 255, 0, 255);
                px[i + 1] = (byte)Math.Clamp(c.G * 255, 0, 255);
                px[i + 2] = (byte)Math.Clamp(c.B * 255, 0, 255);
            }
        }
        PaintTrees(g, px, w, h, mpp);
        return Image.CreateFromData(w, h, false, Image.Format.Rgb8, px);
    }

    private void PaintTrees(CourseGround g, byte[] px, int w, int h, double mpp)
    {
        var info = g.Info;
        void Dot(double tx, double tz, double heightM)
        {
            var (a, b) = ToFrame(tx, tz);
            double cx = (b - _bMin) / mpp, cy = (_aMax - a) / mpp;
            double r = Math.Clamp(heightM * 0.28, 1.6, 6.0) / mpp;
            if (cx < -r || cy < -r || cx > w + r || cy > h + r) return;
            int x0 = Math.Max(0, (int)(cx - r)), x1 = Math.Min(w - 1, (int)(cx + r));
            int y0 = Math.Max(0, (int)(cy - r)), y1 = Math.Min(h - 1, (int)(cy + r));
            for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                {
                    double ddx = x + 0.5 - cx, ddy = y + 0.5 - cy, d2 = (ddx * ddx + ddy * ddy) / (r * r);
                    if (d2 > 1) continue;
                    // Canopy: dark green, lit on its upper-left edge.
                    float lit = (float)Math.Clamp(0.5 - (ddx + ddy) / (2.8 * r), 0, 1);
                    var c = new Color(0.09f, 0.21f, 0.09f).Lerp(new Color(0.20f, 0.36f, 0.15f), lit);
                    int i = (y * w + x) * 3;
                    px[i] = (byte)(c.R * 255); px[i + 1] = (byte)(c.G * 255); px[i + 2] = (byte)(c.B * 255);
                }
        }
        foreach (var t in info.Trees) Dot(t[0], t[1], t[2]);
        if (_plantsFor != info) { _plants = CourseLibrary.ReadVegetation(info); _plantsFor = info; }
        foreach (var p in _plants)
            if (p.Kind != 3) Dot(p.X, p.Z, p.Size);
    }

    private static CourseInfo? _plantsFor;
    private static List<Plant> _plants = new();

    private static Color ColorOf(byte look) => look switch
    {
        Look.Fairway => new Color(0.37f, 0.63f, 0.23f),
        Look.Tee => new Color(0.42f, 0.69f, 0.27f),
        Look.FirstCut => new Color(0.31f, 0.54f, 0.20f),
        Look.Rough => new Color(0.24f, 0.42f, 0.16f),
        Look.DeepRough => new Color(0.20f, 0.35f, 0.14f),
        Look.Fringe => new Color(0.44f, 0.72f, 0.30f),
        Look.Green => new Color(0.53f, 0.81f, 0.36f),
        Look.Bunker => new Color(0.90f, 0.84f, 0.64f),
        Look.CartPath => new Color(0.60f, 0.60f, 0.56f),
        Look.Water => new Color(0.20f, 0.45f, 0.66f),
        Look.Ocean => new Color(0.15f, 0.36f, 0.55f),
        Look.Trees => new Color(0.13f, 0.27f, 0.11f),
        Look.Road or Look.Hardscape => new Color(0.46f, 0.46f, 0.44f),
        Look.Scrub => new Color(0.31f, 0.34f, 0.21f),
        Look.Beach => new Color(0.82f, 0.76f, 0.60f),
        Look.Bare => new Color(0.45f, 0.40f, 0.30f),
        _ => new Color(0.24f, 0.29f, 0.20f),
    };

    // ---------------------------------------------------------------- overlays

    public override void _Draw()
    {
        var size = MapSize;
        DrawRect(new Rect2(Vector2.Zero, size), Frame);
        if (_tex != null) DrawTextureRect(_tex, new Rect2(Vector2.Zero, size), false);

        // Hole line from the tee to the middle of the green.
        for (int i = 0; i + 1 < _holeLine.Count; i++)
            DrawDashedLine(_holeLine[i], _holeLine[i + 1], new Color(1, 1, 1, 0.35f), 1.2f, 5f, true, true);
        DrawRect(new Rect2(_tee - new Vector2(3, 3), new Vector2(6, 6)), new Color(1, 1, 1, 0.9f));

        // Every shot on this hole, oldest first.
        for (int i = 0; i < _shots.Count; i++) Track(_shots[i], 0.9f, _shotColors[i]);
        if (_live.Length > 1) Track(_live, 1f, Accent);

        if (_ball.HasValue && _aim.HasValue)
        {
            DrawDashedLine(_ball.Value, _aim.Value, new Color(1, 1, 1, 0.85f), 1.4f, 4f, true, true);
            DrawArc(_aim.Value, 4f, 0, Mathf.Tau, 20, new Color(1, 1, 1, 0.85f), 1.4f, true);
        }

        // Pin: a short flag on its pole.
        var pole = _pin - new Vector2(0, 15);
        DrawLine(_pin, pole, Colors.White, 1.6f, true);
        DrawColoredPolygon(new[] { pole, pole + new Vector2(9, 3.5f), pole + new Vector2(0, 7) }, Accent);
        DrawCircle(_pin, 2.4f, Colors.White);

        foreach (var (at, color) in _others)
        {
            DrawCircle(at, 4.2f, new Color(0, 0, 0, 0.6f));
            DrawCircle(at, 3.0f, color);
        }

        if (_ball.HasValue)
        {
            DrawCircle(_ball.Value, 4.6f, new Color(0, 0, 0, 0.6f));
            DrawCircle(_ball.Value, 3.4f, Colors.White);
        }

        // Frame: a gold rule on the left, as on the launch panel.
        DrawRect(new Rect2(Vector2.Zero, size), new Color(1, 1, 1, 0.12f), false, 1f);
        DrawRect(new Rect2(0, 0, 3, size.Y), Accent);
    }

    private void Track(Vector2[] pts, float alpha, Color color)
    {
        if (pts.Length < 2) return;
        DrawPolyline(pts, new Color(0, 0, 0, 0.45f * alpha), 3.6f, true);
        DrawPolyline(pts, new Color(color, alpha), 2f, true);
        DrawCircle(pts[^1], 2.2f, new Color(color, alpha));
    }
}
