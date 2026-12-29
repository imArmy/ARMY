using System.Numerics;

namespace ARMY.Engine;

/// <summary>Perspective modes owned by the ARMY Native renderer.</summary>
public enum CameraPerspective
{
    FirstPerson,
    ThirdPerson
}

/// <summary>
/// Engine-side camera controller. It is independent of third-party runtime
/// configuration and can be connected to the native frame/input pipeline.
/// </summary>
public sealed class ArmyCameraController
{
    public const float MinimumHorizontalFov = 70f;
    public const float MaximumHorizontalFov = 120f;

    private CameraPerspective _perspective;
    private float _horizontalFovDegrees;

    public CameraPerspective Perspective => _perspective;
    public float HorizontalFovDegrees => _horizontalFovDegrees;
    public float FirstPersonEyeHeight { get; set; } = 1.65f;
    public float ThirdPersonDistance { get; set; } = 4.5f;
    public float ThirdPersonHeight { get; set; } = 1.2f;
    public float ThirdPersonLookHeight { get; set; } = 1.35f;

    public ArmyCameraController(
        CameraPerspective initialPerspective = CameraPerspective.ThirdPerson,
        float horizontalFovDegrees = 90f)
    {
        _perspective = initialPerspective;
        SetHorizontalFov(horizontalFovDegrees);
    }

    public void SetPerspective(CameraPerspective perspective) => _perspective = perspective;

    public CameraPerspective TogglePerspective()
    {
        _perspective = _perspective == CameraPerspective.FirstPerson
            ? CameraPerspective.ThirdPerson
            : CameraPerspective.FirstPerson;
        return _perspective;
    }

    /// <summary>Returns true only when the key was consumed by the camera controller.</summary>
    public bool HandleKey(ConsoleKey key)
    {
        if (key != ConsoleKey.F7) return false;
        TogglePerspective();
        return true;
    }

    public void SetHorizontalFov(float degrees)
    {
        if (!float.IsFinite(degrees))
            throw new ArgumentOutOfRangeException(nameof(degrees), "FOV must be finite.");
        _horizontalFovDegrees = Math.Clamp(degrees, MinimumHorizontalFov, MaximumHorizontalFov);
    }

    /// <summary>
    /// Builds a view matrix from the subject's world position and forward/up axes.
    /// The subject position is the actor/root position, not a precomputed camera position.
    /// </summary>
    public Matrix4x4 CreateViewMatrix(Vector3 subjectPosition, Vector3 forward, Vector3 up)
    {
        forward = NormalizeRequired(forward, nameof(forward));
        up = NormalizeRequired(up, nameof(up));
        if (MathF.Abs(Vector3.Dot(forward, up)) > 0.999f)
            throw new ArgumentException("Forward and up axes cannot be parallel.", nameof(up));

        if (_perspective == CameraPerspective.FirstPerson)
        {
            var eye = subjectPosition + up * FirstPersonEyeHeight;
            return Matrix4x4.CreateLookAt(eye, eye + forward, up);
        }

        if (!float.IsFinite(ThirdPersonDistance) || ThirdPersonDistance <= 0f ||
            !float.IsFinite(ThirdPersonHeight) || !float.IsFinite(ThirdPersonLookHeight))
            throw new InvalidOperationException("Third-person camera offsets must be finite and distance must be positive.");

        var target = subjectPosition + up * ThirdPersonLookHeight;
        var cameraPosition = subjectPosition - forward * ThirdPersonDistance + up * ThirdPersonHeight;
        return Matrix4x4.CreateLookAt(cameraPosition, target, up);
    }

    /// <summary>
    /// Builds a perspective matrix while preserving the configured horizontal FOV
    /// at the requested aspect ratio.
    /// </summary>
    public Matrix4x4 CreateProjectionMatrix(float aspectRatio, float nearPlane = 0.1f, float farPlane = 1000f)
    {
        if (!float.IsFinite(aspectRatio) || aspectRatio <= 0f)
            throw new ArgumentOutOfRangeException(nameof(aspectRatio));
        if (!float.IsFinite(nearPlane) || !float.IsFinite(farPlane) || nearPlane <= 0f || farPlane <= nearPlane)
            throw new ArgumentOutOfRangeException(nameof(nearPlane), "Projection planes must satisfy 0 < near < far.");

        var horizontalRadians = _horizontalFovDegrees * (MathF.PI / 180f);
        var verticalRadians = 2f * MathF.Atan(MathF.Tan(horizontalRadians / 2f) / aspectRatio);
        return Matrix4x4.CreatePerspectiveFieldOfView(verticalRadians, aspectRatio, nearPlane, farPlane);
    }

    private static Vector3 NormalizeRequired(Vector3 value, string parameterName)
    {
        if (!float.IsFinite(value.X) || !float.IsFinite(value.Y) || !float.IsFinite(value.Z) ||
            value.LengthSquared() < 1e-10f)
            throw new ArgumentException("Camera axes must be finite non-zero vectors.", parameterName);
        return Vector3.Normalize(value);
    }
}
