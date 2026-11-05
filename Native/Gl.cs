using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;

namespace Cloth.Native;

/// <summary>
/// The OpenGL 4.3 core entry points the studio uses. Functions newer than OpenGL 1.1 are resolved
/// through wglGetProcAddress once a context is current and called through unmanaged function
/// pointers, so a call costs no delegate marshalling.
/// </summary>
internal static unsafe class Gl
{
    public const uint DepthBufferBit = 0x0100, ColorBufferBit = 0x4000;
    public const uint Triangles = 0x0004, TriangleStrip = 0x0005;
    public const uint DepthTest = 0x0B71, Blend = 0x0BE2, PolygonOffsetFill = 0x8037;
    public const uint SrcAlpha = 0x0302, OneMinusSrcAlpha = 0x0303;
    public const uint PackAlignment = 0x0D05;
    public const uint UnsignedByte = 0x1401, UnsignedInt = 0x1405, Float = 0x1406;
    public const uint DepthComponent = 0x1902, Rgb = 0x1907, Rgba = 0x1908;
    public const uint Nearest = 0x2600, Linear = 0x2601, LinearMipmapLinear = 0x2703;
    public const uint TextureMagFilter = 0x2800, TextureMinFilter = 0x2801, TextureWrapS = 0x2802, TextureWrapT = 0x2803;
    public const uint Repeat = 0x2901, ClampToEdge = 0x812F;
    public const uint Texture2D = 0x0DE1, Texture0 = 0x84C0;
    public const uint Rgba8 = 0x8058, DepthComponent24 = 0x81A6;
    public const uint ArrayBuffer = 0x8892, ElementArrayBuffer = 0x8893, ShaderStorageBuffer = 0x90D2;
    public const uint StaticDraw = 0x88E4, DynamicDraw = 0x88E8;
    public const uint FragmentShader = 0x8B30, VertexShader = 0x8B31, ComputeShader = 0x91B9;
    public const uint CompileStatus = 0x8B81, LinkStatus = 0x8B82;
    public const uint Framebuffer = 0x8D40, DepthAttachment = 0x8D00, FramebufferComplete = 0x8CD5;
    public const uint VertexAttribArrayBarrierBit = 0x00000001, ShaderStorageBarrierBit = 0x00002000;

    // WGL_ARB_create_context attributes.
    const int ContextMajorVersion = 0x2091, ContextMinorVersion = 0x2092, ContextProfileMask = 0x9126, CoreProfileBit = 0x0001;

    // OpenGL 1.1 exports of opengl32.dll.
    [DllImport("opengl32.dll")] public static extern void glClear(uint mask);
    [DllImport("opengl32.dll")] public static extern void glClearColor(float r, float g, float b, float a);
    [DllImport("opengl32.dll")] public static extern void glViewport(int x, int y, int width, int height);
    [DllImport("opengl32.dll")] public static extern void glEnable(uint capability);
    [DllImport("opengl32.dll")] public static extern void glDisable(uint capability);
    [DllImport("opengl32.dll")] public static extern void glDrawArrays(uint mode, int first, int count);
    [DllImport("opengl32.dll")] public static extern void glDrawElements(uint mode, int count, uint type, nint indices);
    [DllImport("opengl32.dll")] public static extern void glGenTextures(int count, uint* textures);
    [DllImport("opengl32.dll")] public static extern void glDeleteTextures(int count, uint* textures);
    [DllImport("opengl32.dll")] public static extern void glBindTexture(uint target, uint texture);
    [DllImport("opengl32.dll")] public static extern void glTexParameteri(uint target, uint name, int value);
    [DllImport("opengl32.dll")] public static extern void glTexImage2D(uint target, int level, int internalFormat, int width, int height,
                                                                       int border, uint format, uint type, void* pixels);
    [DllImport("opengl32.dll")] public static extern void glBlendFunc(uint source, uint destination);
    [DllImport("opengl32.dll")] public static extern void glDepthMask(byte flag);
    [DllImport("opengl32.dll")] public static extern void glReadPixels(int x, int y, int width, int height, uint format, uint type, void* pixels);
    [DllImport("opengl32.dll")] public static extern void glPixelStorei(uint name, int value);
    [DllImport("opengl32.dll")] public static extern void glPolygonOffset(float factor, float units);
    [DllImport("opengl32.dll")] public static extern void glDrawBuffer(uint buffer);
    [DllImport("opengl32.dll")] public static extern void glReadBuffer(uint buffer);
    [DllImport("opengl32.dll")] public static extern uint glGetError();

    // Entry points resolved at run time.
    static delegate* unmanaged[Stdcall]<uint, uint> createShader;
    static delegate* unmanaged[Stdcall]<uint, int, byte**, int*, void> shaderSource;
    static delegate* unmanaged[Stdcall]<uint, void> compileShader;
    static delegate* unmanaged[Stdcall]<uint, uint, int*, void> getShaderiv;
    static delegate* unmanaged[Stdcall]<uint, int, int*, byte*, void> getShaderInfoLog;
    static delegate* unmanaged[Stdcall]<uint, void> deleteShader;
    static delegate* unmanaged[Stdcall]<uint> createProgram;
    static delegate* unmanaged[Stdcall]<uint, uint, void> attachShader;
    static delegate* unmanaged[Stdcall]<uint, void> linkProgram;
    static delegate* unmanaged[Stdcall]<uint, uint, int*, void> getProgramiv;
    static delegate* unmanaged[Stdcall]<uint, int, int*, byte*, void> getProgramInfoLog;
    static delegate* unmanaged[Stdcall]<uint, void> useProgram;
    static delegate* unmanaged[Stdcall]<uint, void> deleteProgram;
    static delegate* unmanaged[Stdcall]<uint, byte*, int> getUniformLocation;
    static delegate* unmanaged[Stdcall]<int, int, void> uniform1i;
    static delegate* unmanaged[Stdcall]<int, float, void> uniform1f;
    static delegate* unmanaged[Stdcall]<int, float, float, void> uniform2f;
    static delegate* unmanaged[Stdcall]<int, float, float, float, void> uniform3f;
    static delegate* unmanaged[Stdcall]<int, int, byte, float*, void> uniformMatrix4fv;
    static delegate* unmanaged[Stdcall]<int, uint*, void> genVertexArrays;
    static delegate* unmanaged[Stdcall]<int, uint*, void> deleteVertexArrays;
    static delegate* unmanaged[Stdcall]<uint, void> bindVertexArray;
    static delegate* unmanaged[Stdcall]<int, uint*, void> genBuffers;
    static delegate* unmanaged[Stdcall]<int, uint*, void> deleteBuffers;
    static delegate* unmanaged[Stdcall]<uint, uint, void> bindBuffer;
    static delegate* unmanaged[Stdcall]<uint, uint, uint, void> bindBufferBase;
    static delegate* unmanaged[Stdcall]<uint, nint, void*, uint, void> bufferData;
    static delegate* unmanaged[Stdcall]<uint, int, uint, byte, int, nint, void> vertexAttribPointer;
    static delegate* unmanaged[Stdcall]<uint, void> enableVertexAttribArray;
    static delegate* unmanaged[Stdcall]<uint, void> activeTexture;
    static delegate* unmanaged[Stdcall]<uint, void> generateMipmap;
    static delegate* unmanaged[Stdcall]<int, uint*, void> genFramebuffers;
    static delegate* unmanaged[Stdcall]<int, uint*, void> deleteFramebuffers;
    static delegate* unmanaged[Stdcall]<uint, uint, void> bindFramebuffer;
    static delegate* unmanaged[Stdcall]<uint, uint, uint, uint, int, void> framebufferTexture2D;
    static delegate* unmanaged[Stdcall]<uint, uint> checkFramebufferStatus;
    static delegate* unmanaged[Stdcall]<uint, uint, uint, void> dispatchCompute;
    static delegate* unmanaged[Stdcall]<uint, void> memoryBarrier;
    static delegate* unmanaged[Stdcall]<int, int> swapIntervalExt;
    static delegate* unmanaged[Stdcall]<nint, nint, int*, nint> createContextAttribsArb;

    /// <summary>Creates an OpenGL 4.3 core context on the device context and makes it current.</summary>
    public static nint CreateContext(nint dc)
    {
        var descriptor = new Win32.PixelFormatDescriptor
        {
            Size = (ushort)sizeof(Win32.PixelFormatDescriptor),
            Version = 1,
            Flags = Win32.PfdDrawToWindow | Win32.PfdSupportOpenGl | Win32.PfdDoubleBuffer,
            ColorBits = 32,
            DepthBits = 24,
            StencilBits = 8,
        };
        int format = Win32.ChoosePixelFormat(dc, ref descriptor);
        if (format == 0 || !Win32.SetPixelFormat(dc, format, ref descriptor))
            throw new InvalidOperationException("No OpenGL pixel format is available for the window.");

        // A legacy context is needed to reach wglCreateContextAttribsARB.
        nint legacy = Win32.wglCreateContext(dc);
        if (legacy == 0 || !Win32.wglMakeCurrent(dc, legacy))
            throw new InvalidOperationException("Unable to create an OpenGL context.");
        try
        {
            createContextAttribsArb = (delegate* unmanaged[Stdcall]<nint, nint, int*, nint>)Resolve("wglCreateContextAttribsARB");
            int* attributes = stackalloc int[] { ContextMajorVersion, 4, ContextMinorVersion, 3, ContextProfileMask, CoreProfileBit, 0 };
            nint core = createContextAttribsArb == null ? 0 : createContextAttribsArb(dc, 0, attributes);
            if (core == 0 || !Win32.wglMakeCurrent(dc, core))
                throw new InvalidOperationException("OpenGL 4.3 core is required. Update the graphics driver or select a supported GPU.");
            return core;
        }
        finally
        {
            Win32.wglDeleteContext(legacy);
        }
    }

    /// <summary>Resolves every entry point; the context must be current.</summary>
    public static void Load()
    {
        createShader = (delegate* unmanaged[Stdcall]<uint, uint>)Require("glCreateShader");
        shaderSource = (delegate* unmanaged[Stdcall]<uint, int, byte**, int*, void>)Require("glShaderSource");
        compileShader = (delegate* unmanaged[Stdcall]<uint, void>)Require("glCompileShader");
        getShaderiv = (delegate* unmanaged[Stdcall]<uint, uint, int*, void>)Require("glGetShaderiv");
        getShaderInfoLog = (delegate* unmanaged[Stdcall]<uint, int, int*, byte*, void>)Require("glGetShaderInfoLog");
        deleteShader = (delegate* unmanaged[Stdcall]<uint, void>)Require("glDeleteShader");
        createProgram = (delegate* unmanaged[Stdcall]<uint>)Require("glCreateProgram");
        attachShader = (delegate* unmanaged[Stdcall]<uint, uint, void>)Require("glAttachShader");
        linkProgram = (delegate* unmanaged[Stdcall]<uint, void>)Require("glLinkProgram");
        getProgramiv = (delegate* unmanaged[Stdcall]<uint, uint, int*, void>)Require("glGetProgramiv");
        getProgramInfoLog = (delegate* unmanaged[Stdcall]<uint, int, int*, byte*, void>)Require("glGetProgramInfoLog");
        useProgram = (delegate* unmanaged[Stdcall]<uint, void>)Require("glUseProgram");
        deleteProgram = (delegate* unmanaged[Stdcall]<uint, void>)Require("glDeleteProgram");
        getUniformLocation = (delegate* unmanaged[Stdcall]<uint, byte*, int>)Require("glGetUniformLocation");
        uniform1i = (delegate* unmanaged[Stdcall]<int, int, void>)Require("glUniform1i");
        uniform1f = (delegate* unmanaged[Stdcall]<int, float, void>)Require("glUniform1f");
        uniform2f = (delegate* unmanaged[Stdcall]<int, float, float, void>)Require("glUniform2f");
        uniform3f = (delegate* unmanaged[Stdcall]<int, float, float, float, void>)Require("glUniform3f");
        uniformMatrix4fv = (delegate* unmanaged[Stdcall]<int, int, byte, float*, void>)Require("glUniformMatrix4fv");
        genVertexArrays = (delegate* unmanaged[Stdcall]<int, uint*, void>)Require("glGenVertexArrays");
        deleteVertexArrays = (delegate* unmanaged[Stdcall]<int, uint*, void>)Require("glDeleteVertexArrays");
        bindVertexArray = (delegate* unmanaged[Stdcall]<uint, void>)Require("glBindVertexArray");
        genBuffers = (delegate* unmanaged[Stdcall]<int, uint*, void>)Require("glGenBuffers");
        deleteBuffers = (delegate* unmanaged[Stdcall]<int, uint*, void>)Require("glDeleteBuffers");
        bindBuffer = (delegate* unmanaged[Stdcall]<uint, uint, void>)Require("glBindBuffer");
        bindBufferBase = (delegate* unmanaged[Stdcall]<uint, uint, uint, void>)Require("glBindBufferBase");
        bufferData = (delegate* unmanaged[Stdcall]<uint, nint, void*, uint, void>)Require("glBufferData");
        vertexAttribPointer = (delegate* unmanaged[Stdcall]<uint, int, uint, byte, int, nint, void>)Require("glVertexAttribPointer");
        enableVertexAttribArray = (delegate* unmanaged[Stdcall]<uint, void>)Require("glEnableVertexAttribArray");
        activeTexture = (delegate* unmanaged[Stdcall]<uint, void>)Require("glActiveTexture");
        generateMipmap = (delegate* unmanaged[Stdcall]<uint, void>)Require("glGenerateMipmap");
        genFramebuffers = (delegate* unmanaged[Stdcall]<int, uint*, void>)Require("glGenFramebuffers");
        deleteFramebuffers = (delegate* unmanaged[Stdcall]<int, uint*, void>)Require("glDeleteFramebuffers");
        bindFramebuffer = (delegate* unmanaged[Stdcall]<uint, uint, void>)Require("glBindFramebuffer");
        framebufferTexture2D = (delegate* unmanaged[Stdcall]<uint, uint, uint, uint, int, void>)Require("glFramebufferTexture2D");
        checkFramebufferStatus = (delegate* unmanaged[Stdcall]<uint, uint>)Require("glCheckFramebufferStatus");
        dispatchCompute = (delegate* unmanaged[Stdcall]<uint, uint, uint, void>)Require("glDispatchCompute");
        memoryBarrier = (delegate* unmanaged[Stdcall]<uint, void>)Require("glMemoryBarrier");
        swapIntervalExt = (delegate* unmanaged[Stdcall]<int, int>)Resolve("wglSwapIntervalEXT"); // optional
    }

    static void* Resolve(string name)
    {
        nint address = Win32.wglGetProcAddress(name);
        // Some drivers return small sentinels instead of null for unknown names.
        return address is 0 or 1 or 2 or 3 or -1 ? null : (void*)address;
    }

    static void* Require(string name)
    {
        void* address = Resolve(name);
        if (address == null)
            throw new InvalidOperationException($"The OpenGL driver lacks {name}.");
        return address;
    }

    /// <summary>Vertical sync on or off; silently ignored without WGL_EXT_swap_control.</summary>
    public static void SwapInterval(int interval)
    {
        if (swapIntervalExt != null)
            swapIntervalExt(interval);
    }

    // Programs ---------------------------------------------------------------------------------

    public static uint BuildProgram(string vertexSource, string fragmentSource) =>
        LinkProgram([(VertexShader, vertexSource), (FragmentShader, fragmentSource)]);

    public static uint BuildComputeProgram(string source) => LinkProgram([(ComputeShader, source)]);

    static uint LinkProgram(ReadOnlySpan<(uint Type, string Source)> stages)
    {
        uint program = createProgram();
        Span<uint> shaders = stackalloc uint[stages.Length];
        for (int i = 0; i < stages.Length; i++)
        {
            shaders[i] = CompileShader(stages[i].Type, stages[i].Source);
            attachShader(program, shaders[i]);
        }
        linkProgram(program);
        foreach (uint shader in shaders)
            deleteShader(shader);
        int linked = 0;
        getProgramiv(program, LinkStatus, &linked);
        if (linked == 0)
        {
            string log = ReadLog(program, false);
            deleteProgram(program);
            throw new InvalidOperationException("Shader link error: " + log);
        }
        return program;
    }

    static uint CompileShader(uint type, string source)
    {
        uint shader = createShader(type);
        byte[] utf8 = Encoding.UTF8.GetBytes(source + "\0");
        fixed (byte* text = utf8)
        {
            byte* lines = text;
            shaderSource(shader, 1, &lines, null);
        }
        compileShader(shader);
        int compiled = 0;
        getShaderiv(shader, CompileStatus, &compiled);
        if (compiled == 0)
        {
            string log = ReadLog(shader, true);
            deleteShader(shader);
            throw new InvalidOperationException("Shader compile error: " + log);
        }
        return shader;
    }

    static string ReadLog(uint handle, bool shader)
    {
        byte* log = stackalloc byte[4096];
        int length = 0;
        if (shader)
            getShaderInfoLog(handle, 4096, &length, log);
        else
            getProgramInfoLog(handle, 4096, &length, log);
        return Encoding.ASCII.GetString(log, Math.Clamp(length, 0, 4096)).Trim();
    }

    public static void UseProgram(uint program) => useProgram(program);
    public static void DeleteProgram(uint program) => deleteProgram(program);

    public static int UniformLocation(uint program, string name)
    {
        byte[] utf8 = Encoding.ASCII.GetBytes(name + "\0");
        fixed (byte* text = utf8)
            return getUniformLocation(program, text);
    }

    public static void Uniform(int location, int value) => uniform1i(location, value);
    public static void Uniform(int location, float value) => uniform1f(location, value);
    public static void Uniform(int location, float x, float y) => uniform2f(location, x, y);
    public static void Uniform(int location, Vector3 value) => uniform3f(location, value.X, value.Y, value.Z);
    public static void Uniform(int location, in Matrix4x4 value)
    {
        fixed (float* m = &value.M11)
            uniformMatrix4fv(location, 1, 0, m);
    }

    // Objects ----------------------------------------------------------------------------------

    public static uint GenVertexArray()
    {
        uint vao = 0;
        genVertexArrays(1, &vao);
        return vao;
    }
    public static void DeleteVertexArray(uint vao) => deleteVertexArrays(1, &vao);
    public static void BindVertexArray(uint vao) => bindVertexArray(vao);

    public static uint GenBuffer()
    {
        uint buffer = 0;
        genBuffers(1, &buffer);
        return buffer;
    }
    public static void DeleteBuffer(uint buffer) => deleteBuffers(1, &buffer);
    public static void BindBuffer(uint target, uint buffer) => bindBuffer(target, buffer);
    public static void BindBufferBase(uint target, uint index, uint buffer) => bindBufferBase(target, index, buffer);

    /// <summary>Uploads the span into the buffer bound to <paramref name="target"/>.</summary>
    public static void BufferData<T>(uint target, ReadOnlySpan<T> data, uint usage) where T : unmanaged
    {
        fixed (T* pointer = data)
            bufferData(target, (nint)data.Length * sizeof(T), pointer, usage);
    }
    public static void BufferData(uint target, nint bytes, uint usage) => bufferData(target, bytes, null, usage);

    public static void VertexAttribPointer(uint index, int size, int stride, int offset)
    {
        vertexAttribPointer(index, size, Float, 0, stride, offset);
        enableVertexAttribArray(index);
    }

    public static uint GenTexture()
    {
        uint texture = 0;
        glGenTextures(1, &texture);
        return texture;
    }
    public static void DeleteTexture(uint texture) => glDeleteTextures(1, &texture);
    public static void ActiveTexture(uint unit) => activeTexture(Texture0 + unit);
    public static void GenerateMipmap() => generateMipmap(Texture2D);
    public static void TexImage2D(uint internalFormat, int width, int height, uint format, uint type, ReadOnlySpan<byte> pixels)
    {
        fixed (byte* data = pixels) // null for an empty span: the texture is allocated but not filled
            glTexImage2D(Texture2D, 0, (int)internalFormat, width, height, 0, format, type, data);
    }

    public static uint GenFramebuffer()
    {
        uint framebuffer = 0;
        genFramebuffers(1, &framebuffer);
        return framebuffer;
    }
    public static void DeleteFramebuffer(uint framebuffer) => deleteFramebuffers(1, &framebuffer);
    public static void BindFramebuffer(uint framebuffer) => bindFramebuffer(Framebuffer, framebuffer);
    public static void FramebufferDepthTexture(uint texture) => framebufferTexture2D(Framebuffer, DepthAttachment, Texture2D, texture, 0);
    public static bool FramebufferIsComplete() => checkFramebufferStatus(Framebuffer) == FramebufferComplete;

    public static void DispatchCompute(uint groups) => dispatchCompute(groups, 1, 1);
    public static void MemoryBarrier(uint barriers) => memoryBarrier(barriers);

    public static void ReadPixels(int width, int height, Span<byte> rgb)
    {
        glPixelStorei(PackAlignment, 1);
        fixed (byte* data = rgb)
            glReadPixels(0, 0, width, height, Rgb, UnsignedByte, data);
    }
}
