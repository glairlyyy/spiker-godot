using Godot;
using Spiker.Core.Court;

namespace Spiker.Godot;

public enum CameraMode
{
    Broadcast,
    BehindTeamA,
    NetSide,
    FreeOrbit
}

/// <summary>
/// 4-mode match camera controller scaled dynamically to CourtSpec:
/// - FreeOrbit (default): starts at the diagonal broadcast angle; right-click drag to orbit, scroll wheel to zoom
/// - Broadcast: fixed elevated diagonal broadcast view
/// - BehindTeamA: behind Team A's endline looking across the net
/// - NetSide: tight net-level side view to inspect blocks &amp; top-tape clearance
/// </summary>
public partial class MatchCameraController : Node
{
    public CameraMode Mode { get; private set; } = CameraMode.FreeOrbit;

    private Camera3D _cam = null!;
    private CourtSpec _spec = CourtSpec.Default4v4;
    private Vector3 _targetPos;
    private Vector3 _targetLookAt;

    private float _orbitYaw;
    private float _orbitPitch;
    private float _orbitDist;
    private bool _dragging;

    public void Initialize(Camera3D camera, CourtSpec spec)
    {
        _cam = camera;
        _spec = spec;
        InitOrbitFromBroadcastFraming();
        ApplyModeImmediate(CameraMode.FreeOrbit);
    }

    private void InitOrbitFromBroadcastFraming()
    {
        float hw = _spec.HalfWidth;
        float hl = _spec.HalfLength;
        Vector3 lookAt = new Vector3(0f, _spec.NetHeight * 0.45f, 0f);
        Vector3 startPos = new Vector3(hw * 2.25f, hl * 0.80f, hl * 1.38f);
        Vector3 offset = startPos - lookAt;
        _orbitDist = offset.Length();
        _orbitPitch = MathF.Asin(Mathf.Clamp(offset.Y / _orbitDist, -0.99f, 0.99f));
        _orbitYaw = MathF.Atan2(offset.X, offset.Z);
    }

    public CameraMode CycleMode()
    {
        Mode = (CameraMode)(((int)Mode + 1) % 4);
        UpdatePresetTargets();
        return Mode;
    }

    private void ApplyModeImmediate(CameraMode mode)
    {
        Mode = mode;
        UpdatePresetTargets();
        _cam.GlobalPosition = _targetPos;
        _cam.LookAt(_targetLookAt, Vector3.Up);
    }

    private void UpdatePresetTargets()
    {
        float hw = _spec.HalfWidth;
        float hl = _spec.HalfLength;

        switch (Mode)
        {
            case CameraMode.Broadcast:
                _targetPos = new Vector3(hw * 2.25f, hl * 0.80f, hl * 1.38f);
                _targetLookAt = new Vector3(0f, _spec.NetHeight * 0.45f, 0f);
                break;

            case CameraMode.BehindTeamA:
                _targetPos = new Vector3(0f, _spec.NetHeight * 2.15f, -(hl * 1.85f));
                _targetLookAt = new Vector3(0f, _spec.NetHeight * 0.55f, hl * 0.35f);
                break;

            case CameraMode.NetSide:
                _targetPos = new Vector3(hw * 2.05f, _spec.NetHeight + 0.55f, 0.35f);
                _targetLookAt = new Vector3(0f, _spec.NetHeight - 0.10f, 0f);
                break;

            case CameraMode.FreeOrbit:
                _targetLookAt = new Vector3(0f, _spec.NetHeight * 0.45f, 0f);
                UpdateOrbitPosition();
                break;
        }
    }

    private void UpdateOrbitPosition()
    {
        float cosP = MathF.Cos(_orbitPitch);
        _targetPos = _targetLookAt + new Vector3(
            MathF.Sin(_orbitYaw) * cosP * _orbitDist,
            MathF.Sin(_orbitPitch) * _orbitDist,
            MathF.Cos(_orbitYaw) * cosP * _orbitDist
        );
    }

    public override void _UnhandledInput(InputEvent @event)
    {
        if (Mode != CameraMode.FreeOrbit) return;

        if (@event is InputEventMouseButton mb)
        {
            if (mb.ButtonIndex == MouseButton.Right)
                _dragging = mb.Pressed;
            else if (mb.ButtonIndex == MouseButton.WheelUp && mb.Pressed)
            {
                _orbitDist = Mathf.Clamp(_orbitDist - 1.0f, 4.5f, 28f);
                UpdateOrbitPosition();
            }
            else if (mb.ButtonIndex == MouseButton.WheelDown && mb.Pressed)
            {
                _orbitDist = Mathf.Clamp(_orbitDist + 1.0f, 4.5f, 28f);
                UpdateOrbitPosition();
            }
        }
        else if (@event is InputEventMouseMotion mm && _dragging)
        {
            _orbitYaw -= mm.Relative.X * 0.007f;
            _orbitPitch = Mathf.Clamp(_orbitPitch + mm.Relative.Y * 0.006f, 0.08f, 1.38f);
            UpdateOrbitPosition();
        }
    }

    public override void _Process(double delta)
    {
        if (_cam == null) return;
        // Use unscaled visual delta so camera remains silky smooth even during 0.25x Slow-Mo!
        float dt = (float)(delta / Math.Max(0.05, Engine.TimeScale));
        float blend = 1f - MathF.Exp(-dt * 8.5f);
        _cam.GlobalPosition = _cam.GlobalPosition.Lerp(_targetPos, blend);
        _cam.LookAt(_targetLookAt, Vector3.Up);
    }
}
