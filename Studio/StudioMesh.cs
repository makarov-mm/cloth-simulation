using System.Numerics;
using System.Runtime.InteropServices;
using Cloth.Native;

namespace Cloth.Studio;

/// <summary>A static prop built from boxes, spheres and rods: flat-shaded position + normal triangles.</summary>
internal sealed class StudioMesh(int surface) : IDisposable
{
    readonly List<float> vertices = [];
    uint vao, vbo;
    int count;

    /// <summary>Surface id for the prop shader: 0 floor, 1 steel, 2 wood, 3 brass.</summary>
    public int Surface { get; } = surface;

    public void Box(Vector3 center, Vector3 half)
    {
        foreach (Vector3 n in (ReadOnlySpan<Vector3>)[Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ, -Vector3.UnitX, -Vector3.UnitY, -Vector3.UnitZ])
        {
            Vector3 u = MathF.Abs(n.Y) > 0.5f ? Vector3.UnitX : Vector3.UnitY, v = Vector3.Cross(n, u);
            Vector3 p = center + n * half;
            Vector3 a = p + u * half + v * half, b = p - u * half + v * half, c = p - u * half - v * half, d = p + u * half - v * half;
            Triangle(a, b, c, n);
            Triangle(a, c, d, n);
        }
    }

    public void Sphere(Vector3 center, float radius, int rings = 24, int segments = 48)
    {
        Vector3 Normal(int ring, int segment)
        {
            float theta = ring * MathF.PI / rings, phi = segment * 2f * MathF.PI / segments;
            return new(MathF.Sin(theta) * MathF.Cos(phi), MathF.Cos(theta), MathF.Sin(theta) * MathF.Sin(phi));
        }
        for (int j = 0; j < rings; j++)
            for (int i = 0; i < segments; i++)
            {
                Vector3 a = Normal(j, i), b = Normal(j + 1, i), c = Normal(j, i + 1), d = Normal(j + 1, i + 1);
                Vertex(center + a * radius, a);
                Vertex(center + b * radius, b);
                Vertex(center + c * radius, c);
                Vertex(center + c * radius, c);
                Vertex(center + b * radius, b);
                Vertex(center + d * radius, d);
            }
    }

    public void Rod(Vector3 a, Vector3 b, float radius, int segments = 20)
    {
        Vector3 axis = Vector3.Normalize(b - a);
        Vector3 u = Vector3.Normalize(Vector3.Cross(axis, MathF.Abs(axis.Y) > 0.8f ? Vector3.UnitX : Vector3.UnitY));
        Vector3 v = Vector3.Cross(axis, u);
        for (int i = 0; i < segments; i++)
        {
            float t = i * 2f * MathF.PI / segments, q = (i + 1) * 2f * MathF.PI / segments;
            Vector3 n = u * MathF.Cos(t) + v * MathF.Sin(t), m = u * MathF.Cos(q) + v * MathF.Sin(q);
            Vertex(a + n * radius, n);
            Vertex(b + n * radius, n);
            Vertex(a + m * radius, m);
            Vertex(a + m * radius, m);
            Vertex(b + n * radius, n);
            Vertex(b + m * radius, m);
            Triangle(a, a + m * radius, a + n * radius, -axis); // end caps
            Triangle(b, b + n * radius, b + m * radius, axis);
        }
    }

    public void Upload()
    {
        count = vertices.Count / 6;
        vao = Gl.GenVertexArray();
        Gl.BindVertexArray(vao);
        vbo = Gl.GenBuffer();
        Gl.BindBuffer(Gl.ArrayBuffer, vbo);
        Gl.BufferData<float>(Gl.ArrayBuffer, CollectionsMarshal.AsSpan(vertices), Gl.StaticDraw);
        Gl.VertexAttribPointer(0, 3, 6 * sizeof(float), 0);
        Gl.VertexAttribPointer(1, 3, 6 * sizeof(float), 3 * sizeof(float));
        Gl.BindVertexArray(0);
        vertices.Clear();
    }

    public void Draw()
    {
        Gl.BindVertexArray(vao);
        Gl.glDrawArrays(Gl.Triangles, 0, count);
    }

    public void Dispose()
    {
        if (vao != 0)
            Gl.DeleteVertexArray(vao);
        if (vbo != 0)
            Gl.DeleteBuffer(vbo);
        vao = vbo = 0;
    }

    void Vertex(Vector3 p, Vector3 n)
    {
        vertices.Add(p.X);
        vertices.Add(p.Y);
        vertices.Add(p.Z);
        vertices.Add(n.X);
        vertices.Add(n.Y);
        vertices.Add(n.Z);
    }

    void Triangle(Vector3 a, Vector3 b, Vector3 c, Vector3 n)
    {
        Vertex(a, n);
        Vertex(b, n);
        Vertex(c, n);
    }
}
