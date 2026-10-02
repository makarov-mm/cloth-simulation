using System;
using System.Collections.Generic;
using System.Numerics;

namespace Cloth;

internal sealed class StudioMesh(int surface) : IDisposable
{
    uint vao, vbo; int count;
    readonly List<float> vertices = new();
    public int Surface = surface;
    void V(Vector3 p, Vector3 n) { vertices.Add(p.X); vertices.Add(p.Y); vertices.Add(p.Z); vertices.Add(n.X); vertices.Add(n.Y); vertices.Add(n.Z); }
    void Tri(Vector3 a, Vector3 b, Vector3 c, Vector3 n) { V(a, n); V(b, n); V(c, n); }
    public void Box(Vector3 center, Vector3 half)
    {
        foreach (var n in new[] { Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ, -Vector3.UnitX, -Vector3.UnitY, -Vector3.UnitZ })
        {
            var u = MathF.Abs(n.Y) > .5f ? Vector3.UnitX : Vector3.UnitY; var v = Vector3.Cross(n, u);
            Vector3 p = center + n * half, a = p + u * half + v * half, b = p - u * half + v * half, c = p - u * half - v * half, d = p + u * half - v * half;
            Tri(a, b, c, n); Tri(a, c, d, n);
        }
    }
    public void Sphere(Vector3 center, float radius, int rings = 24, int segments = 48)
    {
        Vector3 N(int j, int i) { float t = j * MathF.PI / rings, p = i * 2 * MathF.PI / segments; return new(MathF.Sin(t) * MathF.Cos(p), MathF.Cos(t), MathF.Sin(t) * MathF.Sin(p)); }
        for (int j = 0; j < rings; j++) for (int i = 0; i < segments; i++)
        { var a = N(j, i); var b = N(j + 1, i); var c = N(j, i + 1); var d = N(j + 1, i + 1); V(center + a * radius, a); V(center + b * radius, b); V(center + c * radius, c); V(center + c * radius, c); V(center + b * radius, b); V(center + d * radius, d); }
    }
    public void Rod(Vector3 a, Vector3 b, float radius, int segments = 20)
    {
        var axis = Vector3.Normalize(b - a); var u = Vector3.Normalize(Vector3.Cross(axis, MathF.Abs(axis.Y) > .8 ? Vector3.UnitX : Vector3.UnitY)); var v = Vector3.Cross(axis, u);
        for (int i = 0; i < segments; i++)
        {
            float t = i * 2 * MathF.PI / segments, q = (i + 1) * 2 * MathF.PI / segments;
            var n = u * MathF.Cos(t) + v * MathF.Sin(t); var m = u * MathF.Cos(q) + v * MathF.Sin(q);
            V(a + n * radius, n); V(b + n * radius, n); V(a + m * radius, m); V(a + m * radius, m); V(b + n * radius, n); V(b + m * radius, m);
            Tri(a, a + m * radius, a + n * radius, -axis); Tri(b, b + n * radius, b + m * radius, axis);
        }
    }
    public void Upload()
    {
        count = vertices.Count / 6; GL.glGenVertexArrays(1, ref vao); GL.glBindVertexArray(vao); GL.glGenBuffers(1, ref vbo); GL.glBindBuffer(GL.GL_ARRAY_BUFFER, vbo);
        Program.UploadF(GL.GL_ARRAY_BUFFER, vertices.ToArray(), GL.GL_STATIC_DRAW);
        GL.glVertexAttribPointer(0, 3, GL.GL_FLOAT, 0, 24, IntPtr.Zero); GL.glEnableVertexAttribArray(0);
        GL.glVertexAttribPointer(1, 3, GL.GL_FLOAT, 0, 24, (IntPtr)12); GL.glEnableVertexAttribArray(1); vertices.Clear();
    }
    public void Draw() { GL.glBindVertexArray(vao); GL.glDrawArrays(GL.GL_TRIANGLES, 0, count); }
    public void Dispose() { if (vao != 0) GL.glDeleteVertexArrays(1, ref vao); if (vbo != 0) GL.glDeleteBuffers(1, ref vbo); vao = vbo = 0; }
}
