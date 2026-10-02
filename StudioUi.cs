using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;

namespace Cloth;

// Small immediate overlay. Windows rasterises the installed Segoe UI font once;
// OpenGL draws the resulting atlas. No font files, drawing package or UI engine.
internal sealed class StudioUi : IDisposable
{
    public sealed record Widget(float X, float Y, float W, float H, Action Click, Action<float> Change, float Value);
    public readonly List<Widget> Widgets = new();
    public int Focus = -1;
    int drag = -1;
    public float MX, MY;
    public float Scale = 1, Left;
    readonly List<float> vertices = new();
    readonly float[] advances = new float[96];
    uint atlas, vao, vbo, program;
    const int AW = 512, AH = 256, CW = 32, CH = 40;
    static readonly Vector4 TextColor = new(.88f, .91f, .95f, 1), Muted = new(.55f, .62f, .71f, 1), Accent = new(.43f, .83f, .79f, 1);
    [StructLayout(LayoutKind.Sequential)] struct BitmapInfo { public uint Size; public int Width, Height; public ushort Planes, Bits; public uint Compression, ImageSize; public int XPels, YPels; public uint Used, Important; }
    [StructLayout(LayoutKind.Sequential)] struct Size { public int X, Y; }
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr CreateDIBSection(IntPtr dc, ref BitmapInfo info, uint usage, out IntPtr pixels, IntPtr section, uint offset);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr obj);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern bool GdiFlush();
    [DllImport("gdi32.dll")] static extern uint SetTextColor(IntPtr dc, uint color);
    [DllImport("gdi32.dll")] static extern uint SetBkColor(IntPtr dc, uint color);
    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateFontW(int height, int width, int escapement, int orientation, int weight, uint italic, uint underline, uint strike, uint charset, uint outPrecision, uint clipPrecision, uint quality, uint family, string face);
    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)] static extern bool TextOutW(IntPtr dc, int x, int y, string text, int length);
    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)] static extern bool GetTextExtentPoint32W(IntPtr dc, string text, int length, out Size size);
    public StudioUi()
    {
        var dc = CreateCompatibleDC(IntPtr.Zero); var info = new BitmapInfo { Size = 40, Width = AW, Height = -AH, Planes = 1, Bits = 32 };
        var bitmap = CreateDIBSection(dc, ref info, 0, out var pixels, IntPtr.Zero, 0);
        if (dc == IntPtr.Zero || bitmap == IntPtr.Zero || pixels == IntPtr.Zero) throw new InvalidOperationException("Unable to create the UI font atlas.");
        var font = CreateFontW(-26, 0, 0, 0, 400, 0, 0, 0, 1, 0, 0, 4, 0, "Segoe UI");
        var oldBitmap = SelectObject(dc, bitmap); var oldFont = SelectObject(dc, font);
        byte[] data = new byte[AW * AH * 4]; Marshal.Copy(data, 0, pixels, data.Length);
        SetTextColor(dc, 0xFFFFFF); SetBkColor(dc, 0);
        for (int i = 0; i < 95; i++) { string letter = ((char)(i + 32)).ToString(); TextOutW(dc, i % 16 * CW, i / 16 * CH, letter, 1); GetTextExtentPoint32W(dc, letter, 1, out var size); advances[i] = size.X; }
        GdiFlush(); Marshal.Copy(pixels, data, 0, data.Length);
        SelectObject(dc, oldFont); SelectObject(dc, oldBitmap); DeleteObject(font); DeleteObject(bitmap); DeleteDC(dc);
        for (int i = 0; i < data.Length; i += 4) { byte a = Math.Max(data[i], Math.Max(data[i + 1], data[i + 2])); data[i] = data[i + 1] = data[i + 2] = 255; data[i + 3] = a; }
        for (int y = 0; y < 4; y++) for (int x = 0; x < 4; x++) data[(y * AW + x) * 4 + 3] = 255;
        GL.glGenTextures(1, ref atlas); GL.glBindTexture(GL.GL_TEXTURE_2D, atlas);
        var h = GCHandle.Alloc(data, GCHandleType.Pinned);
        try { GL.glTexImage2D(GL.GL_TEXTURE_2D, 0, (int)GL.GL_RGBA8, AW, AH, 0, GL.GL_RGBA, GL.GL_UNSIGNED_BYTE, h.AddrOfPinnedObject()); } finally { h.Free(); }
        GL.glTexParameteri(GL.GL_TEXTURE_2D, GL.GL_TEXTURE_MIN_FILTER, (int)GL.GL_LINEAR); GL.glTexParameteri(GL.GL_TEXTURE_2D, GL.GL_TEXTURE_MAG_FILTER, (int)GL.GL_LINEAR);
        program = Program.BuildProgram(Vertex, Fragment); GL.glGenVertexArrays(1, ref vao); GL.glBindVertexArray(vao); GL.glGenBuffers(1, ref vbo); GL.glBindBuffer(GL.GL_ARRAY_BUFFER, vbo);
        GL.glVertexAttribPointer(0, 2, GL.GL_FLOAT, 0, 32, IntPtr.Zero); GL.glEnableVertexAttribArray(0);
        GL.glVertexAttribPointer(1, 2, GL.GL_FLOAT, 0, 32, (IntPtr)8); GL.glEnableVertexAttribArray(1);
        GL.glVertexAttribPointer(2, 4, GL.GL_FLOAT, 0, 32, (IntPtr)16); GL.glEnableVertexAttribArray(2);
    }
    public void Begin() { vertices.Clear(); Widgets.Clear(); }
    public void Rect(float x, float y, float w, float h, Vector4 color) => Quad(x, y, w, h, 2f / AW, 2f / AH, 2f / AW, 2f / AH, color);
    void Quad(float x, float y, float w, float h, float u, float v, float ur, float vb, Vector4 c)
    {
        void V(float px, float py, float tx, float ty) { vertices.Add(px); vertices.Add(py); vertices.Add(tx); vertices.Add(ty); vertices.Add(c.X); vertices.Add(c.Y); vertices.Add(c.Z); vertices.Add(c.W); }
        V(x, y, u, v); V(x + w, y, ur, v); V(x, y + h, u, vb); V(x, y + h, u, vb); V(x + w, y, ur, v); V(x + w, y + h, ur, vb);
    }
    public void Text(string text, float x, float y, float size = 14, Vector4? color = null)
    {
        float s = size / 26;
        foreach (char ch in text) { int i = ch - 32; if (i < 0 || i >= 95) i = '?' - 32; if (ch != ' ') Quad(x, y, (CW - 1) * s, (CH - 1) * s, (i % 16 * CW + .5f) / AW, (i / 16 * CH + .5f) / AH, (i % 16 * CW + CW - .5f) / AW, (i / 16 * CH + CH - .5f) / AH, color ?? TextColor); x += advances[i] * s; }
    }
    public void Label(string text, float y) => Text(text, Left + 22 * Scale, y * Scale, 11 * Scale, Muted);
    public void Button(string text, float x, float y, float width, bool selected, Action click)
    {
        x = Left + x * Scale; y *= Scale; width *= Scale; float height = 33 * Scale;
        int index = Widgets.Count; bool hover = MX >= x && MX < x + width && MY >= y && MY < y + height;
        Rect(x, y, width, height, selected ? new(.15f, .31f, .34f, 1) : hover ? new(.15f, .19f, .24f, 1) : new(.10f, .13f, .17f, 1));
        if (selected || Focus == index) { Rect(x, y, 2 * Scale, height, Accent); if (Focus == index) Rect(x, y, width, Scale, Accent); }
        Text(text, x + 10 * Scale, y + 7 * Scale, 13 * Scale, selected ? Accent : null);
        Widgets.Add(new(x, y, width, height, click, null, 0));
    }
    public void Slider(string title, float y, float value, Action<float> change)
    {
        Text(title, Left + 22 * Scale, y * Scale, 12 * Scale); y = (y + 25) * Scale; float x = Left + 22 * Scale, w = 256 * Scale;
        int index = Widgets.Count; Rect(x, y, w, 3 * Scale, new(.19f, .23f, .28f, 1)); Rect(x, y, w * value, 3 * Scale, Accent); Rect(x + w * value - 3 * Scale, y - 4 * Scale, 6 * Scale, 11 * Scale, Accent);
        if (Focus == index) Rect(x, y - 8 * Scale, w, Scale, Accent);
        Widgets.Add(new(x, y - 10 * Scale, w, 24 * Scale, null, change, value));
    }
    public bool Down(float x, float y)
    {
        for (int i = 0; i < Widgets.Count; i++) { var w = Widgets[i]; if (x >= w.X && x <= w.X + w.W && y >= w.Y && y <= w.Y + w.H) { Focus = i; if (w.Change != null) { drag = i; w.Change(Math.Clamp((x - w.X) / w.W, 0, 1)); } else w.Click(); return true; } }
        Focus = -1; return false;
    }
    public void Move(float x, float y) { MX = x; MY = y; if (drag >= 0 && drag < Widgets.Count) { var w = Widgets[drag]; w.Change?.Invoke(Math.Clamp((x - w.X) / w.W, 0, 1)); } }
    public void Up() { drag = -1; }
    public bool Key(int key)
    {
        if (key == 9) { Focus = (Focus + 1) % Math.Max(Widgets.Count, 1); return true; }
        if (Focus < 0 || Focus >= Widgets.Count) return false;
        var w = Widgets[Focus];
        if (key == 13) { w.Click?.Invoke(); return true; }
        if (w.Change != null && (key == 37 || key == 39)) { w.Change(Math.Clamp(w.Value + (key == 39 ? .05f : -.05f), 0, 1)); return true; }
        return false;
    }
    public void Draw(int width, int height)
    {
        GL.glViewport(0, 0, width, height); GL.glDisable(GL.GL_DEPTH_TEST); GL.glEnable(GL.GL_BLEND); GL.glBlendFunc(GL.GL_SRC_ALPHA, GL.GL_ONE_MINUS_SRC_ALPHA);
        GL.glUseProgram(program); GL.glUniform2f(GL.glGetUniformLocation(program, Program.Ascii("uSize")), width, height);
        GL.glActiveTexture(GL.GL_TEXTURE0); GL.glBindTexture(GL.GL_TEXTURE_2D, atlas); GL.glBindVertexArray(vao); GL.glBindBuffer(GL.GL_ARRAY_BUFFER, vbo);
        Program.UploadF(GL.GL_ARRAY_BUFFER, vertices.ToArray(), GL.GL_DYNAMIC_DRAW); GL.glDrawArrays(GL.GL_TRIANGLES, 0, vertices.Count / 8); GL.glDisable(GL.GL_BLEND);
    }
    public void Dispose() { GL.glDeleteTextures(1, ref atlas); GL.glDeleteBuffers(1, ref vbo); GL.glDeleteVertexArrays(1, ref vao); GL.glDeleteProgram(program); }
    const string Vertex = """
        #version 330 core
        layout(location=0) in vec2 aPos;layout(location=1) in vec2 aUV;layout(location=2) in vec4 aColor;
        uniform vec2 uSize;out vec2 uv;out vec4 color;
        void main(){uv=aUV;color=aColor;gl_Position=vec4(aPos.x/uSize.x*2.-1.,1.-aPos.y/uSize.y*2.,0,1);}
        """;
    const string Fragment = """
        #version 330 core
        in vec2 uv;in vec4 color;uniform sampler2D uAtlas;out vec4 FragColor;
        void main(){FragColor=vec4(color.rgb,color.a*texture(uAtlas,uv).a);}
        """;
}
