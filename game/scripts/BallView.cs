using System;
using System.Collections.Generic;
using Godot;
using OpenTee.Physics;

namespace OpenTee.Game;

/// <summary>
/// Plays a computed shot back in real time: moves the ball along the trajectory, draws a camera-facing
/// tracer ribbon, and leaves landing/rest markers for the session dispersion view.
/// </summary>
public partial class BallView : Node3D
{
    public event Action? Finished;

    public ShotResult? Shot { get; private set; }
    public double PlayTime { get; private set; }
    public bool Playing { get; private set; }
    public double Speed { get; set; } = 1.0;
    public Vector3 BallPosition => _ball.Position;
    public Camera3D? ViewCamera { get; set; }

    /// <summary>Current horizontal direction of travel (Godot frame), for the follow camera.</summary>
    public Vector3 TravelDirection { get; private set; } = Coords.Forward;
    public BallPhase Phase { get; private set; } = BallPhase.Rest;

    private MeshInstance3D _ball = null!;
    private MeshInstance3D _shadow = null!;
    private MeshInstance3D _tracerMesh = null!;
    private ImmediateMesh _tracer = null!;
    private Node3D _markers = null!;
    private Vector3[] _path = Array.Empty<Vector3>();
    private double[] _times = Array.Empty<double>();
    private BallPhase[] _phases = Array.Empty<BallPhase>();
    private int _flightEnd;
    private Vector3 _teePos;
    private Color _tracerColor = new(1.0f, 0.25f, 0.12f);
    private StandardMaterial3D _markerCurrent = null!, _markerOld = null!;
    private MeshInstance3D? _lastMarker;
    /// <summary>Range: leave a marker where each ball stopped. Off on a course.</summary>
    public bool RestMarkers { get; set; } = true;
    private readonly Queue<MeshInstance3D> _oldMarkers = new();

    public override void _Ready()
    {
        _ball = new MeshInstance3D
        {
            Mesh = new SphereMesh { Radius = 0.02135f, Height = 0.0427f, RadialSegments = 20, Rings = 12 },
            MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.97f, 0.97f, 0.97f), Roughness = 0.35f, EmissionEnabled = true, Emission = new Color(0.45f, 0.45f, 0.45f) },
            Name = "Ball",
        };
        AddChild(_ball);
        _shadow = new MeshInstance3D
        {
            Mesh = new PlaneMesh { Size = new Vector2(0.06f, 0.06f) },
            MaterialOverride = new StandardMaterial3D
            {
                ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                AlbedoColor = new Color(0, 0, 0, 0.35f),
                Transparency = BaseMaterial3D.TransparencyEnum.Alpha,
                AlbedoTexture = RadialTexture(),
            },
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        AddChild(_shadow);

        _tracer = new ImmediateMesh();
        var tracerMat = new ShaderMaterial { Shader = GD.Load<Shader>("res://shaders/tracer.gdshader") };
        _tracerMesh = new MeshInstance3D { Mesh = _tracer, MaterialOverride = tracerMat, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, Name = "Tracer" };
        AddChild(_tracerMesh);
        _markers = new Node3D { Name = "Markers" };
        AddChild(_markers);

        _markerCurrent = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoColor = new Color(1f, 0.85f, 0.1f), AlbedoTexture = RadialTexture(true), Transparency = BaseMaterial3D.TransparencyEnum.Alpha };
        _markerOld = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoColor = new Color(1f, 1f, 1f, 0.7f), AlbedoTexture = RadialTexture(true), Transparency = BaseMaterial3D.TransparencyEnum.Alpha };
    }

    private static GradientTexture2D RadialTexture(bool ring = false)
    {
        var g = new Gradient();
        if (ring)
        {
            g.Offsets = new[] { 0f, 0.55f, 0.7f, 0.85f, 1f };
            g.Colors = new[] { new Color(1, 1, 1, 1), new Color(1, 1, 1, 1), new Color(1, 1, 1, 0.25f), new Color(1, 1, 1, 0.9f), new Color(1, 1, 1, 0) };
        }
        else
        {
            g.Offsets = new[] { 0f, 1f };
            g.Colors = new[] { new Color(1, 1, 1, 1), new Color(1, 1, 1, 0) };
        }
        return new GradientTexture2D { Gradient = g, Fill = GradientTexture2D.FillEnum.Radial, FillFrom = new Vector2(0.5f, 0.5f), FillTo = new Vector2(1f, 0.5f), Width = 64, Height = 64 };
    }

    public void PlaceOnTee(Vector3 pos)
    {
        _teePos = pos;
        Playing = false;
        Shot = null;
        Phase = BallPhase.Rest;
        _ball.Position = pos;
        _tracer.ClearSurfaces();
        UpdateShadow(pos, 0);
    }

    public void Play(ShotResult shot, Color tracer, double speed = 1.0)
    {
        Shot = shot;
        Speed = speed;
        _tracerColor = tracer;
        int n = shot.Trajectory.Count;
        _path = new Vector3[n];
        _times = new double[n];
        _phases = new BallPhase[n];
        _flightEnd = n - 1;
        for (int i = 0; i < n; i++)
        {
            var p = shot.Trajectory[i];
            _path[i] = Coords.ToGodot(p.Position);
            _times[i] = p.Time;
            _phases[i] = p.Phase;
            if (p.Phase != BallPhase.Flight && _flightEnd == n - 1) _flightEnd = i;
        }
        PlayTime = 0;
        Playing = true;
        Phase = BallPhase.Flight;
        _ball.Position = _path[0];
        _tracer.ClearSurfaces();

        // Previous shot's marker becomes a faded dispersion dot.
        if (_lastMarker != null)
        {
            _lastMarker.MaterialOverride = _markerOld;
            _oldMarkers.Enqueue(_lastMarker);
            while (_oldMarkers.Count > 40) _oldMarkers.Dequeue().QueueFree();
            _lastMarker = null;
        }
    }

    public void ClearMarkers()
    {
        foreach (var m in _oldMarkers) m.QueueFree();
        _oldMarkers.Clear();
        _lastMarker?.QueueFree();
        _lastMarker = null;
    }

    /// <summary>Time from now until the ball first lands (negative after landing).</summary>
    public double TimeToLanding => Shot == null ? -1 : (_times.Length > 0 ? _times[_flightEnd] - PlayTime : -1);

    public Vector3 LandingPoint => _path.Length > 0 ? _path[_flightEnd] : _teePos;
    public Vector3 StartPoint => _path.Length > 0 ? _path[0] : _teePos;
    public Color TracerColor => _tracerColor;
    public bool Landed => Shot != null && PlayTime >= _times[_flightEnd];

    /// <summary>The points the tracer ribbon is drawn through right now, in world space (empty when there is no tracer).</summary>
    public void TracerPoints(List<Vector3> into)
    {
        into.Clear();
        if (Shot == null || _path.Length < 2) return;
        int last = Math.Min(Index(PlayTime), _flightEnd);
        if (last < 1) return;
        int step = Math.Max(1, last / 400);
        for (int i = 0; i <= last; i += step) into.Add(ToGlobal(_path[i]));
        if (last % step != 0) into.Add(ToGlobal(_path[last]));
        if (Phase == BallPhase.Flight) into.Add(ToGlobal(_ball.Position));
    }

    /// <summary>Half-width of the tracer ribbon at a given distance from the camera, in metres.</summary>
    public static float TracerHalfWidth(float dist) => Math.Clamp(dist * 0.0032f, 0.025f, 1.6f);
    public Vector3 RestPoint => _path.Length > 0 ? _path[^1] : _teePos;

    public override void _Process(double delta)
    {
        if (Playing && Shot != null)
        {
            PlayTime += delta * Speed;
            double end = _times[^1];
            if (PlayTime >= end)
            {
                PlayTime = end;
                Playing = false;
                Phase = BallPhase.Rest;
                AddRestMarker();
                Finished?.Invoke();
            }
            int i = Index(PlayTime);
            int j = Math.Min(i + 1, _path.Length - 1);
            double t0 = _times[i], t1 = _times[j];
            float a = t1 > t0 ? (float)((PlayTime - t0) / (t1 - t0)) : 0f;
            Vector3 p = _path[i].Lerp(_path[j], a);
            Vector3 prev = _ball.Position;
            _ball.Position = p;
            Vector3 hv = new(p.X - prev.X, 0, p.Z - prev.Z);
            if (hv.LengthSquared() > 1e-8) TravelDirection = hv.Normalized();
            if (Playing) Phase = _phases[i];
            UpdateShadow(p, i);
        }
        ScaleBallForDistance();
        DrawTracer();
    }

    private int Index(double t)
    {
        int lo = 0, hi = _times.Length - 1;
        while (lo < hi)
        {
            int mid = (lo + hi + 1) >> 1;
            if (_times[mid] <= t) lo = mid; else hi = mid - 1;
        }
        return lo;
    }

    private void UpdateShadow(Vector3 p, int i)
    {
        // Ground height under the ball: the trajectory sample's ground contact is the ball's own Y on the ground.
        float groundY = p.Y;
        if (Shot != null && i < _phases.Length && _phases[i] == BallPhase.Flight)
        {
            var phys = Coords.ToPhysics(p);
            groundY = (float)GroundHeight(phys.X, phys.Z);
        }
        _shadow.Position = new Vector3(p.X, groundY + 0.012f, p.Z);
        float h = Math.Max(0, p.Y - groundY);
        float s = 1f + h * 0.05f;
        _shadow.Scale = new Vector3(s, 1, s);
        ((StandardMaterial3D)_shadow.MaterialOverride).AlbedoColor = new Color(0, 0, 0, Math.Clamp(0.38f - h * 0.012f, 0f, 0.38f));
    }

    public Func<double, double, double> GroundHeight { get; set; } = (_, _) => 0;

    private void ScaleBallForDistance()
    {
        if (ViewCamera == null) return;
        float d = ViewCamera.GlobalPosition.DistanceTo(_ball.GlobalPosition);
        // Keep the ball at least ~7 px across at 1080p so it never vanishes in flight or on the ground.
        float minRadius = d * 0.0034f;
        float s = Math.Max(1f, minRadius / 0.02135f);
        _ball.Scale = new Vector3(s, s, s);
    }

    private void DrawTracer()
    {
        _tracer.ClearSurfaces();
        if (Shot == null || ViewCamera == null || _path.Length < 2) return;
        int last = Math.Min(Index(PlayTime), _flightEnd);
        if (last < 1) return;
        Vector3 cam = ViewCamera.GlobalPosition;
        _tracer.SurfaceBegin(Mesh.PrimitiveType.TriangleStrip);
        int step = Math.Max(1, last / 400);
        for (int i = 0; i <= last; i += step)
            AddRibbonPair(i, cam, last);
        if (last % step != 0) AddRibbonPair(last, cam, last);
        if (Phase == BallPhase.Flight)
        {
            // Extend exactly to the ball.
            AddRibbonPoint(_ball.Position, (_ball.Position - _path[Math.Max(0, last - 1)]).Normalized(), cam, 1f);
        }
        _tracer.SurfaceEnd();
    }

    private void AddRibbonPair(int i, Vector3 cam, int last)
    {
        Vector3 p = _path[i];
        Vector3 tangent = (_path[Math.Min(i + 1, _path.Length - 1)] - _path[Math.Max(i - 1, 0)]).Normalized();
        float age = last > 0 ? i / (float)last : 1f;
        AddRibbonPoint(p, tangent, cam, age);
    }

    private void AddRibbonPoint(Vector3 p, Vector3 tangent, Vector3 cam, float along)
    {
        Vector3 toCam = (cam - p);
        float dist = toCam.Length();
        Vector3 side = tangent.Cross(toCam / Math.Max(dist, 0.001f));
        if (side.LengthSquared() < 1e-8) side = Vector3.Right;
        side = side.Normalized();
        float w = TracerHalfWidth(dist);
        // Fade in from the tee, full strength near the ball.
        float alpha = 0.35f + 0.65f * Mathf.SmoothStep(0f, 0.35f, along);
        _tracer.SurfaceSetColor(new Color(_tracerColor, alpha));
        _tracer.SurfaceSetUV(new Vector2(0, along));
        _tracer.SurfaceAddVertex(p - side * w);
        _tracer.SurfaceSetColor(new Color(_tracerColor, alpha));
        _tracer.SurfaceSetUV(new Vector2(1, along));
        _tracer.SurfaceAddVertex(p + side * w);
    }

    private void AddRestMarker()
    {
        if (Shot == null || !RestMarkers) return;
        var m = new MeshInstance3D
        {
            Mesh = new PlaneMesh { Size = new Vector2(1.4f, 1.4f) },
            MaterialOverride = _markerCurrent,
            Position = _ball.Position + new Vector3(0, 0.02f, 0),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        _markers.AddChild(m);
        _lastMarker = m;
    }
}
