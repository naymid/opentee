using System;
using Godot;
using OpenTee.Physics;

namespace OpenTee.Game;

public enum CameraMode { Auto, Tee, Follow, Landing, Free }

/// <summary>
/// One camera that moves between broadcast-style views. Auto: watch from the tee, cut to a landing view
/// as the ball comes down, then return to the tee. Free: right-drag to look, WASD/QE to fly, wheel for speed.
/// </summary>
public partial class CameraRig : Node3D
{
    public Camera3D Camera { get; private set; } = null!;
    public CameraMode Mode { get; set; } = CameraMode.Auto;
    public BallView Ball { get; set; } = null!;
    public Vector3 TeePosition { get; set; }
    /// <summary>Horizontal unit vector the player is aiming along (Godot frame).</summary>
    public Vector3 AimDir { get; set; } = Coords.Forward;
    /// <summary>Low camera close behind the ball, for putts.</summary>
    public bool Putting { get; set; }
    /// <summary>On a course: how far ahead the target is (m). The tee view then sits higher and frames the
    /// target as well as the ball. 0 keeps the range view.</summary>
    public float ViewDistance { get; set; }
    public Func<double, double, double> GroundHeight { get; set; } = (_, _) => 0;

    private Vector3 _pos, _look;
    private bool _landingCut;
    private Vector3 _landingCamPos;
    private Vector3 _followDir = Coords.Forward;
    private float _restTimer;
    private float _yaw, _pitch, _flySpeed = 25f;
    private bool _dragging;

    public override void _Ready()
    {
        Camera = new Camera3D { Fov = 55, Near = 0.1f, Far = 6000, Current = true };
        AddChild(Camera);
        ResetToTee();
    }

    public void ResetToTee()
    {
        _pos = TeeCamPos();
        _look = TeeLookTarget();
        _landingCut = false;
        Camera.LookAtFromPosition(_pos, _look, Vector3.Up);
    }

    public void OnShotStarted()
    {
        _landingCut = false;
        _restTimer = 0;
        if (Mode is CameraMode.Auto or CameraMode.Tee) { _pos = TeeCamPos(); _look = TeeLookTarget(); }
        // Landing camera: beyond and to the side of the landing spot, looking back up the flight line.
        Vector3 land = Ball.LandingPoint;
        Vector3 dir = new Vector3(land.X - TeePosition.X, 0, land.Z - TeePosition.Z);
        if (dir.LengthSquared() < 1) dir = AimDir;
        dir = dir.Normalized();
        _followDir = dir;
        Vector3 right = dir.Cross(Vector3.Up).Normalized();
        float carry = new Vector2(land.X - TeePosition.X, land.Z - TeePosition.Z).Length();
        float back = Math.Clamp(carry * 0.16f, 10f, 38f);
        Vector3 p = land + dir * back - right * back * 0.55f;
        var ph = Coords.ToPhysics(p);
        p.Y = (float)GroundHeight(ph.X, ph.Z) + Math.Clamp(carry * 0.025f, 2.0f, 7f);
        _landingCamPos = p;
    }

    // Behind the ball at eye height, tilted down so the ball and mat sit above the numbers bar.
    private Vector3 TeeCamPos()
    {
        bool far = !Putting && ViewDistance > 40f;
        Vector3 p = Putting ? TeePosition - AimDir * 2.6f + new Vector3(0, 1.15f, 0)
            : far ? TeePosition - AimDir * 5.2f + new Vector3(0, 2.3f, 0)
            : TeePosition - AimDir * 4.2f + new Vector3(0, 1.5f, 0);
        var ph = Coords.ToPhysics(p);
        p.Y = Math.Max(p.Y, (float)GroundHeight(ph.X, ph.Z) + (Putting ? 0.7f : 1.1f));
        return p;
    }

    private Vector3 TeeLookTarget()
    {
        if (Putting) return TeePosition + AimDir * 7f - new Vector3(0, 0.3f, 0);
        if (ViewDistance > 40f)
        {
            // Tilt so the ball sits ~15 degrees below centre (clear of the numbers bar), but never so far
            // down that the target drops more than ~13 degrees above centre out of the upper frame.
            Vector3 cam = TeeCamPos();
            float d = Math.Min(ViewDistance, 230f);
            var tp = TeePosition + AimDir * d;
            var tph = Coords.ToPhysics(tp);
            tp.Y = (float)GroundHeight(tph.X, tph.Z) + 1.0f;
            float ballAng = Mathf.Atan2(TeePosition.Y - cam.Y, new Vector2(TeePosition.X - cam.X, TeePosition.Z - cam.Z).Length());
            float farAng = Mathf.Atan2(tp.Y - cam.Y, d + 5.2f);
            float pitch = Math.Max(ballAng + Mathf.DegToRad(15f), farAng - Mathf.DegToRad(13f));
            pitch = Math.Min(pitch, farAng);
            return cam + (AimDir * Mathf.Cos(pitch) + Vector3.Up * Mathf.Sin(pitch)) * 50f;
        }
        var t = TeePosition + AimDir * 30f;
        var ph = Coords.ToPhysics(t);
        // Look over rising ground ahead rather than into it.
        t.Y = Math.Max(TeePosition.Y, (float)GroundHeight(ph.X, ph.Z) + 1.0f);
        return t;
    }

    public override void _Process(double delta)
    {
        float dt = (float)delta;
        Vector3 ball = Ball.BallPosition;
        Vector3 targetPos = _pos, targetLook = _look;
        float posLerp = 1f, lookLerp = 1f;

        switch (Mode)
        {
            case CameraMode.Free:
                FreeFly(dt);
                return;

            case CameraMode.Tee:
                targetPos = TeeCamPos();
                targetLook = Ball.Shot != null ? Vector3Blend(TeeLookTarget(), ball, 0.85f) : TeeLookTarget();
                posLerp = 1f; lookLerp = Smooth(dt, 6f);
                break;

            case CameraMode.Follow:
                if (Ball.Shot == null) goto case CameraMode.Tee;
                {
                    // Chase the ball from just behind and above it, all the way to where it stops. The heading turns
                    // with a curving ball but ignores a reversal (backspin pulling a wedge back), so the view never flips.
                    Vector3 td = Ball.TravelDirection;
                    if (td.Dot(_followDir) > -0.2f) _followDir = _followDir.Lerp(td, Smooth(dt, 2.5f)).Normalized();
                    Vector3 dir = _followDir;
                    targetPos = ball - dir * 10f + new Vector3(0, 3.0f, 0);
                    var ph = Coords.ToPhysics(targetPos);
                    targetPos.Y = Math.Max(targetPos.Y, (float)GroundHeight(ph.X, ph.Z) + 1.5f);
                    targetLook = ball + dir * 10f + new Vector3(0, 1.4f, 0);
                    posLerp = Smooth(dt, 9f); lookLerp = Smooth(dt, 16f);
                }
                break;

            case CameraMode.Landing:
                if (Ball.Shot == null) goto case CameraMode.Tee;
                targetPos = _landingCamPos;
                targetLook = ball;
                posLerp = 1f; lookLerp = Smooth(dt, 10f);
                break;

            case CameraMode.Auto:
                if (Ball.Shot == null) goto case CameraMode.Tee;
                if (!Ball.Playing) _restTimer += dt;
                bool longShot = (Ball.LandingPoint - TeePosition).Length() > 45f;
                if (longShot && !_landingCut && Ball.TimeToLanding < 1.8 && Ball.Phase == BallPhase.Flight)
                {
                    _landingCut = true;
                    _pos = _landingCamPos;
                    _look = ball;
                }
                if (_landingCut)
                {
                    targetPos = _landingCamPos;
                    targetLook = ball;
                    lookLerp = Smooth(dt, 10f);
                }
                else
                {
                    targetPos = TeeCamPos();
                    targetLook = Vector3Blend(TeeLookTarget(), ball, 0.85f);
                    lookLerp = Smooth(dt, 6f);
                    // Pull the field of view in a little as the ball gets far away.
                }
                break;
        }

        _pos = _pos.Lerp(targetPos, posLerp);
        _look = _look.Lerp(targetLook, lookLerp);
        if ((_look - _pos).LengthSquared() > 1e-4)
            Camera.LookAtFromPosition(_pos, _look, Vector3.Up);

        float wantFov = 55f;
        if (Mode is CameraMode.Auto or CameraMode.Tee && !_landingCut && Ball.Shot != null)
        {
            float d = (ball - _pos).Length();
            wantFov = Math.Clamp(55f - (d - 60f) * 0.06f, 32f, 55f);
        }
        Camera.Fov = Mathf.Lerp(Camera.Fov, wantFov, Smooth(dt, 2f));
    }

    private static Vector3 Vector3Blend(Vector3 a, Vector3 b, float t) => a.Lerp(b, t);
    private static float Smooth(float dt, float rate) => 1f - Mathf.Exp(-rate * dt);

    /// <summary>True for a couple of seconds after the ball stops, so Auto can return to the tee.</summary>
    public bool RestedLongEnough => _restTimer > 2.5f;

    // ---------------------------------------------------------------- free camera

    public void EnterFree()
    {
        Mode = CameraMode.Free;
        Vector3 e = Camera.GlobalBasis.GetEuler();
        _pitch = e.X; _yaw = e.Y;
        _pos = Camera.GlobalPosition;
    }

    private void FreeFly(float dt)
    {
        Vector3 move = Vector3.Zero;
        if (Godot.Input.IsKeyPressed(Key.W)) move.Z -= 1;
        if (Godot.Input.IsKeyPressed(Key.S)) move.Z += 1;
        if (Godot.Input.IsKeyPressed(Key.A)) move.X -= 1;
        if (Godot.Input.IsKeyPressed(Key.D)) move.X += 1;
        if (Godot.Input.IsKeyPressed(Key.E)) move.Y += 1;
        if (Godot.Input.IsKeyPressed(Key.Q)) move.Y -= 1;
        float boost = Godot.Input.IsKeyPressed(Key.Shift) ? 4f : 1f;
        var basis = Basis.FromEuler(new Vector3(_pitch, _yaw, 0));
        _pos += basis * move * _flySpeed * boost * dt;
        var ph = Coords.ToPhysics(_pos);
        _pos.Y = Math.Max(_pos.Y, (float)GroundHeight(ph.X, ph.Z) + 0.3f);
        Camera.GlobalTransform = new Transform3D(basis, _pos);
    }

    public override void _UnhandledInput(InputEvent e)
    {
        if (Mode != CameraMode.Free) return;
        if (e is InputEventMouseButton mb)
        {
            if (mb.ButtonIndex == MouseButton.Right) _dragging = mb.Pressed;
            if (mb.Pressed && mb.ButtonIndex == MouseButton.WheelUp) _flySpeed = Math.Min(_flySpeed * 1.2f, 400f);
            if (mb.Pressed && mb.ButtonIndex == MouseButton.WheelDown) _flySpeed = Math.Max(_flySpeed / 1.2f, 2f);
        }
        else if (e is InputEventMouseMotion mm && _dragging)
        {
            _yaw -= mm.Relative.X * 0.004f;
            _pitch = Math.Clamp(_pitch - mm.Relative.Y * 0.004f, -1.45f, 1.45f);
        }
    }

    /// <summary>Scripted flyover for the benchmark: an orbit high over the range.</summary>
    public void FlyoverPose(float t)
    {
        float a = t * 0.35f;
        var centre = TeePosition + AimDir * 160f;
        var cph = Coords.ToPhysics(centre);
        centre.Y = (float)GroundHeight(cph.X, cph.Z);
        _pos = centre + new Vector3(Mathf.Sin(a) * 190f, 45f + Mathf.Sin(t * 0.5f) * 15f, Mathf.Cos(a) * 190f);
        Camera.LookAtFromPosition(_pos, centre + new Vector3(0, 5, 0), Vector3.Up);
        _look = centre;
    }
}
