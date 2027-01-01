using System;
using System.Numerics;
using UAlbion.Api;
using UAlbion.Api.Eventing;
using UAlbion.Core.Events;

namespace UAlbion.Core.Visual;

public class PerspectiveCamera : Component, ICamera
{
    readonly WorldCoordinateSelectEvent _selectEvent = new();
    Matrix4x4 _viewMatrix;
    Matrix4x4 _projectionMatrix;
    Vector3 _position = new(0, 0, 0);
    Vector3 _lookDirection = new(0, -.3f, -1f);
    Vector2 _viewport = Vector2.One;

#pragma warning disable 649
    float _yaw;
    float _pitch;
    bool _useReverseDepth;
    bool _isClipSpaceYInverted;
    bool _depthZeroToOne;
    bool _dirty = true;
    float _fieldOfView;
    float _nearDistance = 10f;
    float _farDistance = 512.0f * 256.0f * 2.0f;
#pragma warning restore 649

    public int Version { get; private set; }
    public Matrix4x4 ViewMatrix { get { Recalculate(); return _viewMatrix; } }
    public Matrix4x4 ProjectionMatrix { get { Recalculate(); return _projectionMatrix; } }
    void Recalculate()
    {
        if (!_dirty)
            return;

        _viewMatrix = CalculateView();
        _projectionMatrix = CalculateProjection();
        Version++;
        _dirty = false;
    }

    public Vector3 LookDirection { get { Recalculate(); return _lookDirection; } }
    public Vector2 Viewport
    {
        get => _viewport;
        set
        {
            if (_viewport == value) return;
            _viewport = value;
            _dirty = true;
        }
    }

    public float FieldOfView { get => _fieldOfView; private set { _fieldOfView = value; _dirty = true; } }
    public float NearDistance { get => _nearDistance; private set { _nearDistance = value; _dirty = true; } }
    public float FarDistance { get => _farDistance; set { _farDistance = value; _dirty = true; } }

    public bool LegacyPitch { get; }
    public float AspectRatio => _viewport.X / _viewport.Y;

    // The lens of the original (MAIN.EXE 0x946b0, called with 111 at 0x1a22e). The view is 360x192 pixels, the status bar
    // is below it. A thing of the size s at the distance d is 443 * s / d pixels wide and 430 * s / d pixels high.
    const float OriginalViewHeight = 192;
    const float OriginalFocalX = 256 * 360 / 208f;
    const float OriginalFocalY = 251 * OriginalViewHeight / 112f;
    const float MaxHorizonShift = OriginalViewHeight / 2 - 3; // 0x94ac2
    float _lensHeight;
    float _horizonShift;
    float _lensScale = 1;

    /// <summary>The height of the visible part of the 3D view in pixels, without the status bar. 0 = don't use the lens of the original</summary>
    public float LensHeight { get => _lensHeight; set { if (_lensHeight != value) { _lensHeight = value; _dirty = true; } } }

    /// <summary>How far the horizon is below the middle of the view, in pixels of the original</summary>
    public float HorizonShift { get => _horizonShift; set { if (_horizonShift != value) { _horizonShift = value; _dirty = true; } } }

    /// <summary>1 = like the original, less = wide angle</summary>
    public float LensScale { get => _lensScale; set { if (_lensScale != value) { _lensScale = value; _dirty = true; } } }

    bool _isFreeLook;
    const float MaxFreePitch = 1.25f;

    /// <summary>Look up and down as far as you like. The original only moves the horizon a bit.</summary>
    public bool IsFreeLook { get => _isFreeLook; set { if (_isFreeLook != value) { _isFreeLook = value; _pitch = 0; _dirty = true; } } }

    bool UseOriginalLens => LegacyPitch && _lensHeight > 0;
    float PixelScale => _lensHeight / OriginalViewHeight;

    /// <summary>Half of the visible width at the distance 1</summary>
    public float TanHalfWidth => _viewport.X / (2 * OriginalFocalX * PixelScale * _lensScale);

    /// <summary>The visible height at the distance 1</summary>
    public float TanHeight => _viewport.Y / (OriginalFocalY * PixelScale * _lensScale);

    /// <summary>Where the horizon is, in pixels from the top of the window</summary>
    public float HorizonY
    {
        get
        {
            if (_isFreeLook) // Only for the picture of the sky and the effects, the camera itself really turns
                return (OriginalViewHeight / 2 + _horizonShift * _lensScale + MathF.Tan(_pitch) * OriginalFocalY * _lensScale) * PixelScale;
            float shift = _horizonShift * _lensScale + MathF.Tan(_pitch) * OriginalFocalY * _lensScale;
            return (OriginalViewHeight / 2 + Math.Clamp(shift, -MaxHorizonShift, MaxHorizonShift)) * PixelScale;
        }
    }
    public float Magnification { get; set; } // Ignored.

    public float Yaw
    {
        get => _yaw;
        set
        {
            if (value > 2 * MathF.PI) value -= 2 * MathF.PI;
            if (value < 0) value += 2 * MathF.PI;
            _yaw = value;
            _dirty = true;
        }
    } // Radians

    public float Pitch // Radians
    {
        get => _pitch;
        set
        {
            _pitch = _isFreeLook ? Math.Clamp(value, -MaxFreePitch, MaxFreePitch) : LegacyPitch
                ? UseOriginalLens
                    ? Math.Clamp(value,
                        MathF.Atan((-MaxHorizonShift - _horizonShift) / OriginalFocalY),
                        MathF.Atan((MaxHorizonShift - _horizonShift) / OriginalFocalY))
                    : Math.Clamp(value, -0.48f, 0.48f)
                : Math.Clamp(value, (float)-Math.PI / 2, (float)Math.PI / 2);

            _dirty = true;
        }
    }

    public Vector3 Position
    {
        get => _position;
        set { _position = value; _dirty = true; }
    }

    public PerspectiveCamera(bool legacyPitch = false)
    {
        On<ScreenCoordinateSelectEvent>(TransformSelect);
        On<BackendChangedEvent>(_ => UpdateBackend());
        On<EngineFlagEvent>(_ => UpdateBackend());
        On<CameraPositionEvent>(e => Position = new Vector3(e.X, e.Y, e.Z));
        On<CameraDirectionEvent>(e =>
        {
            Yaw = ApiUtil.DegToRad(e.Yaw);
            Pitch = ApiUtil.DegToRad(e.Pitch);
        });
        On<CameraPlanesEvent>(e =>
        {
            NearDistance = e.Near; FarDistance = e.Far;
            _dirty = true;
        });

        On<SetFieldOfViewEvent>(e =>
        {
            if (e.Degrees == null)
                Info($"FOV {ApiUtil.RadToDeg(FieldOfView)}");
            else
                FieldOfView = ApiUtil.DegToRad(e.Degrees.Value);
        });

        LegacyPitch = legacyPitch;
        FieldOfView = (float)(Math.PI * (legacyPitch ? 60 : 80) / 180);
    }

    protected override void Subscribed()
    {
        Viewport = Resolve<IGameWindow>().Size;
        _dirty = true;
        base.Subscribed();
    }

    void TransformSelect(ScreenCoordinateSelectEvent e)
    {
        var normalisedScreenPosition = new Vector3(2 * e.Position.X / _viewport.X - 1.0f, -2 * e.Position.Y / _viewport.Y + 1.0f, 0.0f);

        _selectEvent.Origin = UnprojectNormToWorld(normalisedScreenPosition + Vector3.UnitZ);
        _selectEvent.Direction = UnprojectNormToWorld(normalisedScreenPosition) - _selectEvent.Origin;
        _selectEvent.Debug = e.Debug;
        _selectEvent.Selections = e.Selections;
        Raise(_selectEvent);
    }

    void UpdateBackend()
    {
        var engineFlags = ReadVar(V.Core.User.EngineFlags);
        var e = TryResolve<IEngine>();
        if (e != null)
        {
            _useReverseDepth = (engineFlags & EngineFlags.FlipDepthRange) == EngineFlags.FlipDepthRange;
            _depthZeroToOne = e.IsDepthRangeZeroToOne;
            _isClipSpaceYInverted = (engineFlags & EngineFlags.FlipYSpace) == EngineFlags.FlipYSpace
                ? !e.IsClipSpaceYInverted
                : e.IsClipSpaceYInverted;
        }

        _dirty = true;
    }

    Matrix4x4 CalculateOriginalProjection()
    {
        float focalX = OriginalFocalX * PixelScale * _lensScale;
        float focalY = OriginalFocalY * PixelScale * _lensScale;
        var projection = MatrixUtil.CreatePerspective(
            _isClipSpaceYInverted,
            _useReverseDepth,
            _depthZeroToOne,
            2 * MathF.Atan(_viewport.Y / (2 * focalY)),
            focalY * _viewport.X / (focalX * _viewport.Y),
            NearDistance,
            FarDistance);

        float horizon = _isFreeLook ? (OriginalViewHeight / 2 + Math.Clamp(_horizonShift * _lensScale, -MaxHorizonShift, MaxHorizonShift)) * PixelScale : HorizonY;
        float offset = 1 - 2 * horizon / _viewport.Y;
        return projection * new Matrix4x4(
            1, 0, 0, 0,
            0, 1, 0, 0,
            0, 0, 1, 0,
            0, _isClipSpaceYInverted ? -offset : offset, 0, 1);
    }

    Matrix4x4 CalculateProjection() =>
        UseOriginalLens ? CalculateOriginalProjection() :
        LegacyPitch
            ? MatrixUtil.CreateLegacyPerspective(
                _isClipSpaceYInverted,
                _useReverseDepth,
                _depthZeroToOne,
                FieldOfView,
                AspectRatio,
                NearDistance,
                FarDistance,
                Pitch)
            : MatrixUtil.CreatePerspective(
                _isClipSpaceYInverted,
                _useReverseDepth,
                _depthZeroToOne,
                FieldOfView,
                AspectRatio,
                NearDistance,
                FarDistance);

    Matrix4x4 CalculateView()
    {
        Quaternion lookRotation = Quaternion.CreateFromYawPitchRoll(Yaw, LegacyPitch && !_isFreeLook ? 0f : Pitch, 0f);
        _lookDirection = Vector3.Transform(-Vector3.UnitZ, lookRotation);
        return Matrix4x4.CreateLookAt(_position, _position + _lookDirection, Vector3.UnitY);
    }

    public Vector3 ProjectWorldToNorm(Vector3 worldPosition)
    {
        var v = Vector4.Transform(new Vector4(worldPosition, 1.0f), ViewMatrix * ProjectionMatrix);
        return new Vector3(v.X / v.W, v.Y / v.W, v.Z / v.W);
    }

    public Vector3 UnprojectNormToWorld(Vector3 normPosition)
    {
        var v = Vector4.Transform(new Vector4(normPosition, 1.0f), (ViewMatrix * ProjectionMatrix).Inverse());
        return new Vector3(v.X / v.W, v.Y / v.W, v.Z / v.W);
    }
}
