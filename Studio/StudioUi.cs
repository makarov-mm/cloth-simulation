using System.Numerics;
using System.Runtime.InteropServices;
using Cloth.Native;

namespace Cloth.Studio;

/// <summary>
/// Immediate-mode overlay: rectangles and text from one atlas that GDI rasterises once from the
/// installed Segoe UI font. Widgets are re-declared every frame; focus and slider drags are kept by
/// index, so the panel must declare its controls in a stable order.
/// </summary>
internal sealed class StudioUi : IDisposable
{
    const int AtlasWidth = 512, AtlasHeight = 256, CellWidth = 32, CellHeight = 40, FontPixels = 26;
    const int FirstGlyph = 32, GlyphCount = 95;
    const int VertexFloats = 8; // position, uv, colour

    public static readonly Vector4 TextColor = new(0.88f, 0.91f, 0.95f, 1f);
    public static readonly Vector4 Muted = new(0.55f, 0.62f, 0.71f, 1f);
    public static readonly Vector4 Accent = new(0.43f, 0.83f, 0.79f, 1f);

    readonly record struct Widget(float X, float Y, float Width, float Height, Action? Click, Action<float>? Change, float Value);

    readonly List<Widget> widgets = [];
    readonly List<float> vertices = [];
    readonly float[] advances = new float[GlyphCount];
    readonly uint atlas, vao, vbo, program;
    readonly int sizeLocation;
    int focus = -1, dragging = -1;
    float mouseX, mouseY;

    /// <summary>Panel scale and left edge, set by the caller before declaring widgets.</summary>
    public float Scale { get; set; } = 1f;
    public float Left { get; set; }

    public StudioUi()
    {
        byte[] pixels = RasteriseFont();
        atlas = Gl.GenTexture();
        Gl.glBindTexture(Gl.Texture2D, atlas);
        Gl.TexImage2D(Gl.Rgba8, AtlasWidth, AtlasHeight, Gl.Rgba, Gl.UnsignedByte, pixels);
        Gl.glTexParameteri(Gl.Texture2D, Gl.TextureMinFilter, (int)Gl.Linear);
        Gl.glTexParameteri(Gl.Texture2D, Gl.TextureMagFilter, (int)Gl.Linear);

        program = Gl.BuildProgram(VertexSource, FragmentSource);
        sizeLocation = Gl.UniformLocation(program, "uSize");
        vao = Gl.GenVertexArray();
        Gl.BindVertexArray(vao);
        vbo = Gl.GenBuffer();
        Gl.BindBuffer(Gl.ArrayBuffer, vbo);
        const int stride = VertexFloats * sizeof(float);
        Gl.VertexAttribPointer(0, 2, stride, 0);
        Gl.VertexAttribPointer(1, 2, stride, 2 * sizeof(float));
        Gl.VertexAttribPointer(2, 4, stride, 4 * sizeof(float));
        Gl.BindVertexArray(0);
    }

    /// <summary>Draws the printable ASCII range into a DIB section and keeps the glyph advances.</summary>
    byte[] RasteriseFont()
    {
        nint dc = Win32.CreateCompatibleDC(0);
        var info = new Win32.BitmapInfo { Size = (uint)Marshal.SizeOf<Win32.BitmapInfo>(), Width = AtlasWidth, Height = -AtlasHeight, Planes = 1, BitCount = 32 };
        nint bitmap = Win32.CreateDIBSection(dc, ref info, 0, out nint bits, 0, 0);
        if (dc == 0 || bitmap == 0 || bits == 0)
            throw new InvalidOperationException("Unable to create the UI font atlas.");
        nint font = Win32.CreateFontW(-FontPixels, 0, 0, 0, 400, 0, 0, 0, 1, 0, 0, 4 /* antialiased */, 0, "Segoe UI");
        nint oldBitmap = Win32.SelectObject(dc, bitmap), oldFont = Win32.SelectObject(dc, font);
        var data = new byte[AtlasWidth * AtlasHeight * 4];
        Marshal.Copy(data, 0, bits, data.Length); // clear
        Win32.SetTextColor(dc, 0xFFFFFF);
        Win32.SetBkColor(dc, 0);
        for (int i = 0; i < GlyphCount; i++)
        {
            string glyph = ((char)(i + FirstGlyph)).ToString();
            Win32.TextOutW(dc, i % 16 * CellWidth, i / 16 * CellHeight, glyph, 1);
            Win32.GetTextExtentPoint32W(dc, glyph, 1, out Win32.Size size);
            advances[i] = size.Width;
        }
        Win32.GdiFlush();
        Marshal.Copy(bits, data, 0, data.Length);
        Win32.SelectObject(dc, oldFont);
        Win32.SelectObject(dc, oldBitmap);
        Win32.DeleteObject(font);
        Win32.DeleteObject(bitmap);
        Win32.DeleteDC(dc);
        // White glyphs with the coverage in alpha; the top-left texels are solid for untextured rectangles.
        for (int i = 0; i < data.Length; i += 4)
        {
            byte coverage = Math.Max(data[i], Math.Max(data[i + 1], data[i + 2]));
            data[i] = data[i + 1] = data[i + 2] = 255;
            data[i + 3] = coverage;
        }
        for (int y = 0; y < 4; y++)
            for (int x = 0; x < 4; x++)
                data[(y * AtlasWidth + x) * 4 + 3] = 255;
        return data;
    }

    public void Begin()
    {
        vertices.Clear();
        widgets.Clear();
    }

    public void Rect(float x, float y, float width, float height, Vector4 color) =>
        Quad(x, y, width, height, 2f / AtlasWidth, 2f / AtlasHeight, 2f / AtlasWidth, 2f / AtlasHeight, color);

    public void Text(string text, float x, float y, float size = 14f, Vector4? color = null)
    {
        float s = size / FontPixels;
        Vector4 tint = color ?? TextColor;
        foreach (char ch in text)
        {
            int i = ch - FirstGlyph;
            if (i < 0 || i >= GlyphCount)
                i = '?' - FirstGlyph;
            if (ch != ' ')
            {
                float u0 = (i % 16 * CellWidth + 0.5f) / AtlasWidth, v0 = (i / 16 * CellHeight + 0.5f) / AtlasHeight;
                float u1 = (i % 16 * CellWidth + CellWidth - 0.5f) / AtlasWidth, v1 = (i / 16 * CellHeight + CellHeight - 0.5f) / AtlasHeight;
                Quad(x, y, (CellWidth - 1) * s, (CellHeight - 1) * s, u0, v0, u1, v1, tint);
            }
            x += advances[i] * s;
        }
    }

    /// <summary>A muted section label at panel coordinates (unscaled).</summary>
    public void Label(string text, float y) => Text(text, Left + 22f * Scale, y * Scale, 11f * Scale, Muted);

    /// <summary>A button at panel coordinates (unscaled); hover, selection and keyboard focus are drawn.</summary>
    public void Button(string text, float x, float y, float width, bool selected, Action click)
    {
        x = Left + x * Scale;
        y *= Scale;
        width *= Scale;
        float height = 33f * Scale;
        int index = widgets.Count;
        bool hover = mouseX >= x && mouseX < x + width && mouseY >= y && mouseY < y + height;
        Rect(x, y, width, height, selected ? new(0.15f, 0.31f, 0.34f, 1f) : hover ? new(0.15f, 0.19f, 0.24f, 1f) : new(0.10f, 0.13f, 0.17f, 1f));
        if (selected || focus == index)
            Rect(x, y, 2f * Scale, height, Accent);
        if (focus == index)
            Rect(x, y, width, Scale, Accent);
        Text(text, x + 10f * Scale, y + 7f * Scale, 13f * Scale, selected ? Accent : null);
        widgets.Add(new Widget(x, y, width, height, click, null, 0f));
    }

    /// <summary>A 0..1 slider with a title above it, at panel coordinates (unscaled).</summary>
    public void Slider(string title, float y, float value, Action<float> change)
    {
        Text(title, Left + 22f * Scale, y * Scale, 12f * Scale);
        y = (y + 25f) * Scale;
        float x = Left + 22f * Scale, width = 256f * Scale;
        int index = widgets.Count;
        Rect(x, y, width, 3f * Scale, new(0.19f, 0.23f, 0.28f, 1f));
        Rect(x, y, width * value, 3f * Scale, Accent);
        Rect(x + width * value - 3f * Scale, y - 4f * Scale, 6f * Scale, 11f * Scale, Accent);
        if (focus == index)
            Rect(x, y - 8f * Scale, width, Scale, Accent);
        widgets.Add(new Widget(x, y - 10f * Scale, width, 24f * Scale, null, change, value));
    }

    /// <summary>Mouse press; returns true when a widget took it.</summary>
    public bool Down(float x, float y)
    {
        for (int i = 0; i < widgets.Count; i++)
        {
            Widget w = widgets[i];
            if (x < w.X || x > w.X + w.Width || y < w.Y || y > w.Y + w.Height)
                continue;
            focus = i;
            if (w.Change is not null)
            {
                dragging = i;
                w.Change(Math.Clamp((x - w.X) / w.Width, 0f, 1f));
            }
            else
            {
                w.Click?.Invoke();
            }
            return true;
        }
        focus = -1;
        return false;
    }

    public void Move(float x, float y)
    {
        mouseX = x;
        mouseY = y;
        if (dragging >= 0 && dragging < widgets.Count)
        {
            Widget w = widgets[dragging];
            w.Change?.Invoke(Math.Clamp((x - w.X) / w.Width, 0f, 1f));
        }
    }

    public void Up() => dragging = -1;

    public void ClearFocus() => focus = -1;

    /// <summary>Tab cycles focus, Enter activates, Left/Right adjust a slider; returns true when consumed.</summary>
    public bool Key(int key)
    {
        if (key == Win32.VkTab)
        {
            focus = (focus + 1) % Math.Max(widgets.Count, 1);
            return true;
        }
        if (focus < 0 || focus >= widgets.Count)
            return false;
        Widget w = widgets[focus];
        if (key == Win32.VkReturn && w.Click is not null)
        {
            w.Click();
            return true;
        }
        if (w.Change is not null && key is Win32.VkLeft or Win32.VkRight)
        {
            w.Change(Math.Clamp(w.Value + (key == Win32.VkRight ? 0.05f : -0.05f), 0f, 1f));
            return true;
        }
        return false;
    }

    public void Draw(int width, int height)
    {
        Gl.glViewport(0, 0, width, height);
        Gl.glDisable(Gl.DepthTest);
        Gl.glEnable(Gl.Blend);
        Gl.glBlendFunc(Gl.SrcAlpha, Gl.OneMinusSrcAlpha);
        Gl.UseProgram(program);
        Gl.Uniform(sizeLocation, width, height);
        Gl.ActiveTexture(0);
        Gl.glBindTexture(Gl.Texture2D, atlas);
        Gl.BindVertexArray(vao);
        Gl.BindBuffer(Gl.ArrayBuffer, vbo);
        Gl.BufferData<float>(Gl.ArrayBuffer, CollectionsMarshal.AsSpan(vertices), Gl.DynamicDraw);
        Gl.glDrawArrays(Gl.Triangles, 0, vertices.Count / VertexFloats);
        Gl.BindVertexArray(0);
        Gl.glDisable(Gl.Blend);
    }

    public void Dispose()
    {
        Gl.DeleteTexture(atlas);
        Gl.DeleteBuffer(vbo);
        Gl.DeleteVertexArray(vao);
        Gl.DeleteProgram(program);
    }

    void Quad(float x, float y, float width, float height, float u0, float v0, float u1, float v1, Vector4 c)
    {
        void Vertex(float px, float py, float u, float v)
        {
            vertices.Add(px);
            vertices.Add(py);
            vertices.Add(u);
            vertices.Add(v);
            vertices.Add(c.X);
            vertices.Add(c.Y);
            vertices.Add(c.Z);
            vertices.Add(c.W);
        }
        Vertex(x, y, u0, v0);
        Vertex(x + width, y, u1, v0);
        Vertex(x, y + height, u0, v1);
        Vertex(x, y + height, u0, v1);
        Vertex(x + width, y, u1, v0);
        Vertex(x + width, y + height, u1, v1);
    }

    const string VertexSource = """
        #version 330 core
        layout(location = 0) in vec2 aPos;
        layout(location = 1) in vec2 aUV;
        layout(location = 2) in vec4 aColor;
        uniform vec2 uSize;
        out vec2 uv;
        out vec4 color;
        void main() {
            uv = aUV; color = aColor;
            gl_Position = vec4(aPos.x / uSize.x * 2.0 - 1.0, 1.0 - aPos.y / uSize.y * 2.0, 0.0, 1.0);
        }
        """;

    const string FragmentSource = """
        #version 330 core
        in vec2 uv;
        in vec4 color;
        uniform sampler2D uAtlas;
        out vec4 FragColor;
        void main() { FragColor = vec4(color.rgb, color.a * texture(uAtlas, uv).a); }
        """;
}
