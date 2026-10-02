using System;
using System.Runtime.InteropServices;

namespace Cloth;

internal static class GL
{
    public const uint GL_COLOR_BUFFER_BIT = 0x4000;
    public const uint GL_DEPTH_BUFFER_BIT = 0x0100;
    public const uint GL_DEPTH_TEST = 0x0B71;
    public const uint GL_FLOAT = 0x1406;
    public const uint GL_UNSIGNED_INT = 0x1405;
    public const uint GL_ARRAY_BUFFER = 0x8892;
    public const uint GL_ELEMENT_ARRAY_BUFFER = 0x8893;
    public const uint GL_STATIC_DRAW = 0x88E4;
    public const uint GL_DYNAMIC_DRAW = 0x88E8;
    public const uint GL_VERTEX_SHADER = 0x8B31;
    public const uint GL_FRAGMENT_SHADER = 0x8B30;
    public const uint GL_COMPILE_STATUS = 0x8B81;
    public const uint GL_LINK_STATUS = 0x8B82;
    public const uint GL_TRIANGLES = 0x0004;
    public const uint GL_TRIANGLE_STRIP = 0x0005;
    public const uint GL_TEXTURE_2D = 0x0DE1;
    public const uint GL_TEXTURE0 = 0x84C0;
    public const uint GL_RGB = 0x1907;
    public const uint GL_RGB8 = 0x8051;
    public const uint GL_UNSIGNED_BYTE = 0x1401;
    public const uint GL_TEXTURE_MIN_FILTER = 0x2801;
    public const uint GL_TEXTURE_MAG_FILTER = 0x2800;
    public const uint GL_TEXTURE_WRAP_S = 0x2802;
    public const uint GL_TEXTURE_WRAP_T = 0x2803;
    public const uint GL_LINEAR = 0x2601;
    public const uint GL_LINEAR_MIPMAP_LINEAR = 0x2703;
    public const uint GL_REPEAT = 0x2901;

    // Blending (used for the soft projected floor shadow)
    public const uint GL_BLEND = 0x0BE2;
    public const uint GL_SRC_ALPHA = 0x0302;
    public const uint GL_ONE_MINUS_SRC_ALPHA = 0x0303;

    // Framebuffer readback (used for PNG screenshots)
    public const uint GL_PACK_ALIGNMENT = 0x0D05;

    // Compute / SSBO (OpenGL 4.3+)
    public const uint GL_COMPUTE_SHADER = 0x91B9;
    public const uint GL_SHADER_STORAGE_BUFFER = 0x90D2;
    public const uint GL_SHADER_STORAGE_BARRIER_BIT = 0x00002000;
    public const uint GL_VERTEX_ATTRIB_ARRAY_BARRIER_BIT = 0x00000001;
    public const uint GL_BUFFER_UPDATE_BARRIER_BIT = 0x00000200;

    [DllImport("opengl32.dll")] public static extern void glClear(uint mask);
    [DllImport("opengl32.dll")] public static extern void glClearColor(float r, float g, float b, float a);
    [DllImport("opengl32.dll")] public static extern void glViewport(int x, int y, int w, int h);
    [DllImport("opengl32.dll")] public static extern void glEnable(uint cap);
    [DllImport("opengl32.dll")] public static extern void glDisable(uint cap);
    [DllImport("opengl32.dll")] public static extern void glDrawArrays(uint mode, int first, int count);
    [DllImport("opengl32.dll")] public static extern void glDrawElements(uint mode, int count, uint type, IntPtr indices);
    [DllImport("opengl32.dll")] public static extern void glGenTextures(int n, ref uint textures);
    [DllImport("opengl32.dll")] public static extern void glBindTexture(uint target, uint tex);
    [DllImport("opengl32.dll")] public static extern void glTexParameteri(uint target, uint pname, int param);
    [DllImport("opengl32.dll")] public static extern void glTexImage2D(uint target, int level, int internalFormat, int width, int height, int border, uint format, uint type, IntPtr pixels);
    [DllImport("opengl32.dll")] public static extern void glBlendFunc(uint sfactor, uint dfactor);
    [DllImport("opengl32.dll")] public static extern void glDepthMask(byte flag);
    [DllImport("opengl32.dll")] public static extern void glReadPixels(int x, int y, int w, int h, uint format, uint type, IntPtr pixels);
    [DllImport("opengl32.dll")] public static extern void glPixelStorei(uint pname, int param);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)] public delegate uint GlCreateShaderD(uint type);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] public delegate void GlShaderSourceD(uint s, int c, IntPtr[] str, IntPtr len);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] public delegate void GlCompileShaderD(uint s);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] public delegate void GlGetShaderivD(uint s, uint p, ref int v);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] public delegate void GlGetShaderInfoLogD(uint s, int max, ref int len, byte[] log);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] public delegate uint GlCreateProgramD();
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] public delegate void GlAttachShaderD(uint p, uint s);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] public delegate void GlLinkProgramD(uint p);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] public delegate void GlGetProgramivD(uint p, uint pn, ref int v);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] public delegate void GlGetProgramInfoLogD(uint p, int max, ref int len, byte[] log);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] public delegate void GlUseProgramD(uint p);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] public delegate void GlDeleteShaderD(uint s);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] public delegate int GlGetUniformLocationD(uint p, byte[] name);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] public delegate void GlUniform2fD(int loc, float a, float b);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] public delegate void GlUniform3fD(int loc, float a, float b, float c);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] public delegate void GlUniformMatrix4fvD(int loc, int count, byte transpose, float[] value);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] public delegate void GlGenD(int n, ref uint id);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] public delegate void GlBindVertexArrayD(uint a);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] public delegate void GlBindBufferD(uint t, uint b);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] public delegate void GlBufferDataD(uint t, IntPtr size, IntPtr data, uint usage);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] public delegate void GlVertexAttribPointerD(uint i, int size, uint type, byte norm, int stride, IntPtr ptr);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] public delegate void GlEnableVertexAttribArrayD(uint i);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] public delegate void GlActiveTextureD(uint tex);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] public delegate void GlUniform1iD(int loc, int v);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] public delegate void GlGenerateMipmapD(uint target);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] public delegate int WglSwapIntervalEXTD(int interval);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] public delegate IntPtr WglCreateContextAttribsARB(IntPtr hdc, IntPtr share, int[] attribs);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] public delegate void GlDispatchComputeD(uint x, uint y, uint z);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] public delegate void GlMemoryBarrierD(uint barriers);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] public delegate void GlBindBufferBaseD(uint target, uint index, uint buffer);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] public delegate void GlUniform1fD(int loc, float v);

    public static GlCreateShaderD glCreateShader;
    public static GlShaderSourceD glShaderSource;
    public static GlCompileShaderD glCompileShader;
    public static GlGetShaderivD glGetShaderiv;
    public static GlGetShaderInfoLogD glGetShaderInfoLog;
    public static GlCreateProgramD glCreateProgram;
    public static GlAttachShaderD glAttachShader;
    public static GlLinkProgramD glLinkProgram;
    public static GlGetProgramivD glGetProgramiv;
    public static GlGetProgramInfoLogD glGetProgramInfoLog;
    public static GlUseProgramD glUseProgram;
    public static GlDeleteShaderD glDeleteShader;
    public static GlGetUniformLocationD glGetUniformLocation;
    public static GlUniform2fD glUniform2f;
    public static GlUniform3fD glUniform3f;
    public static GlUniformMatrix4fvD glUniformMatrix4fv;
    public static GlGenD glGenVertexArrays;
    public static GlGenD glGenBuffers;
    public static GlBindVertexArrayD glBindVertexArray;
    public static GlBindBufferD glBindBuffer;
    public static GlBufferDataD glBufferData;
    public static GlVertexAttribPointerD glVertexAttribPointer;
    public static GlEnableVertexAttribArrayD glEnableVertexAttribArray;
    public static GlActiveTextureD glActiveTexture;
    public static GlUniform1iD glUniform1i;
    public static GlGenerateMipmapD glGenerateMipmap;
    public static WglSwapIntervalEXTD wglSwapIntervalEXT;
    public static GlDispatchComputeD glDispatchCompute;
    public static GlMemoryBarrierD glMemoryBarrier;
    public static GlBindBufferBaseD glBindBufferBase;
    public static GlUniform1fD glUniform1f;

    public const uint GL_FRAMEBUFFER = 0x8D40, GL_DEPTH_ATTACHMENT = 0x8D00, GL_FRAMEBUFFER_COMPLETE = 0x8CD5;
    public const uint GL_DEPTH_COMPONENT = 0x1902, GL_DEPTH_COMPONENT24 = 0x81A6, GL_CLAMP_TO_EDGE = 0x812F;
    public const uint GL_RGBA = 0x1908, GL_RGBA8 = 0x8058, GL_NEAREST = 0x2600;
    public const uint GL_POLYGON_OFFSET_FILL = 0x8037;
    [DllImport("opengl32.dll")] public static extern uint glGetError();
    [DllImport("opengl32.dll")] public static extern IntPtr glGetString(uint name);
    [DllImport("opengl32.dll")] public static extern void glDrawBuffer(uint buffer);
    [DllImport("opengl32.dll")] public static extern void glReadBuffer(uint buffer);
    [DllImport("opengl32.dll")] public static extern void glPolygonOffset(float factor, float units);
    [DllImport("opengl32.dll")] public static extern void glDeleteTextures(int count, ref uint texture);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] public delegate void GlFramebufferTexture2DD(uint target, uint attachment, uint textureTarget, uint texture, int level);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] public delegate uint GlCheckFramebufferStatusD(uint target);
    public static GlGenD glGenFramebuffers, glDeleteBuffers, glDeleteVertexArrays, glDeleteFramebuffers;
    public static GlBindBufferD glBindFramebuffer;
    public static GlFramebufferTexture2DD glFramebufferTexture2D;
    public static GlCheckFramebufferStatusD glCheckFramebufferStatus;
    public static GlDeleteShaderD glDeleteProgram;

    static T Get<T>(string name) where T : Delegate
    {
        IntPtr p = Win.wglGetProcAddress(name);
        long v = p;

        if (p == IntPtr.Zero || v == 1 || v == 2 || v == 3 || v == -1)
        {
            throw new Exception($"Failed to load GL function: {name}");
        }

        return Marshal.GetDelegateForFunctionPointer<T>(p);
    }

    public static void Load()
    {
        glCreateShader = Get<GlCreateShaderD>("glCreateShader");
        glShaderSource = Get<GlShaderSourceD>("glShaderSource");
        glCompileShader = Get<GlCompileShaderD>("glCompileShader");
        glGetShaderiv = Get<GlGetShaderivD>("glGetShaderiv");
        glGetShaderInfoLog = Get<GlGetShaderInfoLogD>("glGetShaderInfoLog");
        glCreateProgram = Get<GlCreateProgramD>("glCreateProgram");
        glAttachShader = Get<GlAttachShaderD>("glAttachShader");
        glLinkProgram = Get<GlLinkProgramD>("glLinkProgram");
        glGetProgramiv = Get<GlGetProgramivD>("glGetProgramiv");
        glGetProgramInfoLog = Get<GlGetProgramInfoLogD>("glGetProgramInfoLog");
        glUseProgram = Get<GlUseProgramD>("glUseProgram");
        glDeleteShader = Get<GlDeleteShaderD>("glDeleteShader");
        glGetUniformLocation = Get<GlGetUniformLocationD>("glGetUniformLocation");
        glUniform2f = Get<GlUniform2fD>("glUniform2f");
        glUniform3f = Get<GlUniform3fD>("glUniform3f");
        glUniformMatrix4fv = Get<GlUniformMatrix4fvD>("glUniformMatrix4fv");
        glGenVertexArrays = Get<GlGenD>("glGenVertexArrays");
        glGenBuffers = Get<GlGenD>("glGenBuffers");
        glBindVertexArray = Get<GlBindVertexArrayD>("glBindVertexArray");
        glBindBuffer = Get<GlBindBufferD>("glBindBuffer");
        glBufferData = Get<GlBufferDataD>("glBufferData");
        glVertexAttribPointer = Get<GlVertexAttribPointerD>("glVertexAttribPointer");
        glEnableVertexAttribArray = Get<GlEnableVertexAttribArrayD>("glEnableVertexAttribArray");
        glActiveTexture = Get<GlActiveTextureD>("glActiveTexture");
        glUniform1i = Get<GlUniform1iD>("glUniform1i");
        glGenerateMipmap = Get<GlGenerateMipmapD>("glGenerateMipmap");
        glDispatchCompute = Get<GlDispatchComputeD>("glDispatchCompute");
        glMemoryBarrier = Get<GlMemoryBarrierD>("glMemoryBarrier");
        glBindBufferBase = Get<GlBindBufferBaseD>("glBindBufferBase");
        glUniform1f = Get<GlUniform1fD>("glUniform1f");

        glGenFramebuffers = Get<GlGenD>("glGenFramebuffers");
        glDeleteFramebuffers = Get<GlGenD>("glDeleteFramebuffers");
        glDeleteBuffers = Get<GlGenD>("glDeleteBuffers");
        glDeleteVertexArrays = Get<GlGenD>("glDeleteVertexArrays");
        glDeleteProgram = Get<GlDeleteShaderD>("glDeleteProgram");
        glBindFramebuffer = Get<GlBindBufferD>("glBindFramebuffer");
        glFramebufferTexture2D = Get<GlFramebufferTexture2DD>("glFramebufferTexture2D");
        glCheckFramebufferStatus = Get<GlCheckFramebufferStatusD>("glCheckFramebufferStatus");
        IntPtr swap = Win.wglGetProcAddress("wglSwapIntervalEXT");

        if (swap != IntPtr.Zero && (long)swap > 3)
        {
            wglSwapIntervalEXT = Marshal.GetDelegateForFunctionPointer<WglSwapIntervalEXTD>(swap);
        }
    }
}
