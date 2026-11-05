using System.Numerics;

namespace Cloth.Studio;

/// <summary>
/// Orbit camera. Matrices use System.Numerics' row-vector layout, which is byte-for-byte the
/// column-major layout OpenGL expects, so they upload without a transpose; the projection factories
/// below produce OpenGL's −1..1 clip depth rather than the 0..1 of the built-in ones.
/// </summary>
internal sealed class Camera
{
    public const float FieldOfView = 0.85f, Near = 0.05f, Far = 60f;
    public const float MinDistance = 1.7f, MaxDistance = 12f, MinPitch = -1.35f, MaxPitch = 1.4f;
    const float OrbitSpeed = 0.006f, ZoomSpeed = 0.0008f;

    public float Yaw, Pitch, Distance;
    public Vector3 Target;

    public void Set(CameraPose pose) => (Yaw, Pitch, Distance, Target) = (pose.Yaw, pose.Pitch, pose.Distance, pose.Target);

    public Vector3 Eye => Target + new Vector3(
        Distance * MathF.Cos(Pitch) * MathF.Sin(Yaw),
        Distance * MathF.Sin(Pitch),
        Distance * MathF.Cos(Pitch) * MathF.Cos(Yaw));

    public void Orbit(int dx, int dy)
    {
        Yaw -= dx * OrbitSpeed;
        Pitch = Math.Clamp(Pitch + dy * OrbitSpeed, MinPitch, MaxPitch);
    }

    public void Zoom(int wheelDelta) =>
        Distance = Math.Clamp(Distance * MathF.Exp(-wheelDelta * ZoomSpeed), MinDistance, MaxDistance);

    public Matrix4x4 View() => Matrix4x4.CreateLookAt(Eye, Target, Vector3.UnitY);

    public Matrix4x4 ViewProjection(float aspect) => View() * Perspective(FieldOfView, aspect, Near, Far);

    public static Matrix4x4 Perspective(float fieldOfView, float aspect, float near, float far)
    {
        float f = 1f / MathF.Tan(fieldOfView * 0.5f);
        return new Matrix4x4(
            f / aspect, 0f, 0f, 0f,
            0f, f, 0f, 0f,
            0f, 0f, (far + near) / (near - far), -1f,
            0f, 0f, 2f * far * near / (near - far), 0f);
    }

    public static Matrix4x4 Orthographic(float left, float right, float bottom, float top, float near, float far) =>
        new(2f / (right - left), 0f, 0f, 0f,
            0f, 2f / (top - bottom), 0f, 0f,
            0f, 0f, -2f / (far - near), 0f,
            -(right + left) / (right - left), -(top + bottom) / (top - bottom), -(far + near) / (far - near), 1f);

    /// <summary>Projects a world point to pixels; false when it is behind the camera.</summary>
    public static bool Project(in Matrix4x4 viewProjection, Vector3 world, int width, int height, out Vector2 pixel)
    {
        Vector4 clip = Vector4.Transform(new Vector4(world, 1f), viewProjection);
        if (clip.W <= 0f)
        {
            pixel = default;
            return false;
        }
        pixel = new Vector2((clip.X / clip.W * 0.5f + 0.5f) * width, (1f - (clip.Y / clip.W * 0.5f + 0.5f)) * height);
        return true;
    }

    /// <summary>The world point under a pixel at the depth of a reference point.</summary>
    public static Vector3 Unproject(in Matrix4x4 viewProjection, Vector3 reference, float pixelX, float pixelY, int width, int height)
    {
        Vector4 clip = Vector4.Transform(new Vector4(reference, 1f), viewProjection);
        if (clip.W <= 0f || !Matrix4x4.Invert(viewProjection, out Matrix4x4 inverse))
            return reference;
        var ndc = new Vector4(pixelX / width * 2f - 1f, 1f - pixelY / height * 2f, clip.Z / clip.W, 1f);
        Vector4 world = Vector4.Transform(ndc, inverse);
        return new Vector3(world.X, world.Y, world.Z) / world.W;
    }
}
