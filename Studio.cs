using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Numerics;
using System.Runtime.InteropServices;

namespace Cloth;

internal static partial class Program
{
    static int _scene;
    static bool _selfContact = true, _paused, _strain, _showUi = true, _gpuReady, _sceneDirty = true, _minimized;
    static float _exposure = 1f, _timeScale = 1f, _simTime, _fps, _stretch;
    static readonly Vector3 BoxHalf = new(.5f, .45f, .5f), BoxCenter = new(0, FloorY + .45f, 0);
    static StudioUi _ui;
    static readonly List<StudioMesh> _props = new();
    static readonly string[] SceneNames = ["Hanging sheet", "Wind flag", "Sphere drape", "Wooden crate", "Pleated curtain", "Free fall"];
    static string _notice = "Pull the fabric. Explore its folds.";
    static float UiScale => Math.Min(_h / 880f, Math.Min(_w / 700f, 1.5f));
    static int PanelWidth => _showUi ? Math.Min((int)(300 * UiScale), _w / 2) : 0;
    static int SceneWidth => Math.Max(1, _w - PanelWidth);
    static readonly Dictionary<(uint, string), int> Uniforms = new();
    static int U(uint program, string name) { if (!Uniforms.TryGetValue((program, name), out int loc)) { loc = GL.glGetUniformLocation(program, Ascii(name)); Uniforms[(program, name)] = loc; } return loc; }

    static void RunStudio(string[] args)
    {
        string Option(string key, string fallback) { int i = Array.IndexOf(args, key); return i >= 0 && i + 1 < args.Length ? args[i + 1] : fallback; }
        string capture = Option("--capture", null);
        int frameLimit = int.Parse(Option("--frames", "120"), CultureInfo.InvariantCulture);
        _w = Math.Clamp(int.Parse(Option("--width", "1440")), 960, 3840); _h = Math.Clamp(int.Parse(Option("--height", "960")), 720, 2160);
        _matIdx = Math.Clamp(int.Parse(Option("--material", "0")), 0, 3);
        _showUi = Array.IndexOf(args, "--no-ui") < 0;
        SelectScene(Math.Clamp(int.Parse(Option("--scene", "0")), 0, 5));
        Win.SetProcessDpiAwarenessContext((IntPtr)(-4));
        var instance = Win.GetModuleHandleW(IntPtr.Zero); _wndProcRef = WindowProc;
        var wc = new Win.WNDCLASSEX
        {
            cbSize = (uint)Marshal.SizeOf<Win.WNDCLASSEX>(),
            style = Win.CS_OWNDC | Win.CS_HREDRAW | Win.CS_VREDRAW,
            lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_wndProcRef),
            hInstance = instance,
            hCursor = Win.LoadCursorW(IntPtr.Zero, (IntPtr)Win.IDC_ARROW),
            lpszClassName = "ClothStudioWindow"
        };
        if (Win.RegisterClassExW(ref wc) == 0) throw new InvalidOperationException("Unable to register the window.");
        IntPtr hwnd = Win.CreateWindowExW(0, wc.lpszClassName, "Cloth Studio | Material & motion", Win.WS_OVERLAPPEDWINDOW | (capture == null ? Win.WS_VISIBLE : 0),
            Win.CW_USEDEFAULT, Win.CW_USEDEFAULT, _w, _h, IntPtr.Zero, IntPtr.Zero, instance, IntPtr.Zero);
        if (hwnd == IntPtr.Zero) throw new InvalidOperationException("Unable to create the window.");
        var dc = Win.GetDC(hwnd); var context = CreateGLContext(dc);
        try
        {
            GL.Load();
            Console.WriteLine("OpenGL: " + Marshal.PtrToStringAnsi(GL.glGetString(0x1F02)) + " / " + Marshal.PtrToStringAnsi(GL.glGetString(0x1F01)));
            if (Win.GetClientRect(hwnd, out var rect)) { _w = rect.right - rect.left; _h = rect.bottom - rect.top; }
            uint cloth = BuildProgram(StudioMaterials.Vertex, StudioMaterials.ClothFragment);
            uint solid = BuildProgram(StudioMaterials.Vertex, StudioMaterials.SolidFragment);
            uint depth = BuildProgram(ShadowVS, "#version 330 core\nvoid main(){}");
            uint background = BuildProgram(QuadVS, StudioMaterials.Background), quad = MakeQuadVao();
            MakeMeshVao(out uint clothVao, out uint clothVbo);
            uint[] textures = new uint[4]; for (int i = 0; i < 4; i++) textures[i] = StudioMaterials.Upload(i);
            using var floor = new StudioMesh(0); floor.Box(new(0, FloorY - .04f, 0), new(120, .04f, 120)); floor.Upload();
            using var ui = new StudioUi(); _ui = ui;
            uint shadowTexture = 0, shadowFbo = 0;
            GL.glGenTextures(1, ref shadowTexture); GL.glBindTexture(GL.GL_TEXTURE_2D, shadowTexture);
            const int shadowSize = 2048;
            GL.glTexImage2D(GL.GL_TEXTURE_2D, 0, (int)GL.GL_DEPTH_COMPONENT24, shadowSize, shadowSize, 0, GL.GL_DEPTH_COMPONENT, GL.GL_FLOAT, IntPtr.Zero);
            GL.glTexParameteri(GL.GL_TEXTURE_2D, GL.GL_TEXTURE_MIN_FILTER, (int)GL.GL_NEAREST); GL.glTexParameteri(GL.GL_TEXTURE_2D, GL.GL_TEXTURE_MAG_FILTER, (int)GL.GL_NEAREST);
            GL.glTexParameteri(GL.GL_TEXTURE_2D, GL.GL_TEXTURE_WRAP_S, (int)GL.GL_CLAMP_TO_EDGE); GL.glTexParameteri(GL.GL_TEXTURE_2D, GL.GL_TEXTURE_WRAP_T, (int)GL.GL_CLAMP_TO_EDGE);
            GL.glGenFramebuffers(1, ref shadowFbo); GL.glBindFramebuffer(GL.GL_FRAMEBUFFER, shadowFbo);
            GL.glFramebufferTexture2D(GL.GL_FRAMEBUFFER, GL.GL_DEPTH_ATTACHMENT, GL.GL_TEXTURE_2D, shadowTexture, 0);
            GL.glDrawBuffer(0); GL.glReadBuffer(0);
            if (GL.glCheckFramebufferStatus(GL.GL_FRAMEBUFFER) != GL.GL_FRAMEBUFFER_COMPLETE) throw new InvalidOperationException("Shadow framebuffer is incomplete.");
            GL.glBindFramebuffer(GL.GL_FRAMEBUFFER, 0);
            if (Array.IndexOf(args, "--gpu") >= 0) ToggleGpu();
            var lightView = LookAt(new(3.5f, 6.5f, 4.5f), new(0, -.3f, 0), Vector3.UnitY);
            float[] light = Mul(Ortho(-4.2f, 4.2f, -4.2f, 4.2f, .1f, 18f), lightView);
            var clock = Stopwatch.StartNew(); double last = 0, hudLast = 0; int frames = 0, totalFrames = 0; bool appliedVsync = false;
            var timing = new FixedClock();
            void DrawCloth() { if (_gpu) GpuCloth.Draw(); else { GL.glBindVertexArray(clothVao); GL.glDrawElements(GL.GL_TRIANGLES, MeshICount, GL.GL_UNSIGNED_INT, IntPtr.Zero); } }
            void Common(uint p, float[] mvp, Vector3 eye)
            {
                GL.glUseProgram(p); GL.glUniformMatrix4fv(U(p, "uMVP"), 1, 0, mvp); GL.glUniformMatrix4fv(U(p, "uLightMVP"), 1, 0, light);
                GL.glUniform3f(U(p, "uCam"), eye.X, eye.Y, eye.Z); GL.glUniform1f(U(p, "uExposure"), _exposure); GL.glUniform2f(U(p, "uSceneSize"), SceneWidth, _h);
                GL.glActiveTexture(GL.GL_TEXTURE0 + 1); GL.glBindTexture(GL.GL_TEXTURE_2D, shadowTexture); GL.glUniform1i(U(p, "uShadow"), 1); GL.glActiveTexture(GL.GL_TEXTURE0);
            }
            while (_running)
            {
                while (Win.PeekMessageW(out var msg, IntPtr.Zero, 0, 0, Win.PM_REMOVE)) { if (msg.message == Win.WM_QUIT) { _running = false; break; } Win.TranslateMessage(ref msg); Win.DispatchMessageW(ref msg); }
                if (!_running) break;
                double now = clock.Elapsed.TotalSeconds, elapsed = now - last; last = now;
                if (_minimized) { timing.Clear(); System.Threading.Thread.Sleep(40); continue; }
                if (appliedVsync != _vsync || totalFrames == 0) { GL.wglSwapIntervalEXT?.Invoke(capture == null && _vsync ? 1 : 0); appliedVsync = _vsync; }
                var eye = Target + new Vector3(_dist * MathF.Cos(_pitch) * MathF.Sin(_yaw), _dist * MathF.Sin(_pitch), _dist * MathF.Cos(_pitch) * MathF.Cos(_yaw));
                var mvp = Mul(Perspective(.85f, (float)SceneWidth / _h, .05f, 60), LookAt(eye, Target, Vector3.UnitY));
                if (!_gpu) HandleGrab(mvp);
                int ticks = capture != null ? 1 : timing.Advance(elapsed, _paused ? 0 : _timeScale);
                for (int tick = 0; tick < ticks; tick++)
                {
                    if (_gpu) GpuCloth.Step(_simTime, _windScale, _windOn ? 1 : 0, _aero ? 1 : 0, Mat.Struct, Mat.Shear, Mat.Bend, Friction);
                    else for (int s = 0; s < SubSteps; s++) Step(_simTime + s * Dt);
                    _simTime += 1f / 60;
                }
                if (!_gpu) { BuildClothMesh(); if (_topoDirty) { ReuploadClothIndices(clothVao); _topoDirty = false; } UploadCloth(clothVbo); }
                if (_sceneDirty) { BuildProps(); _sceneDirty = false; }
                GL.glBindFramebuffer(GL.GL_FRAMEBUFFER, shadowFbo); GL.glViewport(0, 0, shadowSize, shadowSize); GL.glEnable(GL.GL_DEPTH_TEST); GL.glDepthMask(1); GL.glClear(GL.GL_DEPTH_BUFFER_BIT);
                GL.glEnable(GL.GL_POLYGON_OFFSET_FILL); GL.glPolygonOffset(1.5f, 3); GL.glUseProgram(depth); GL.glUniformMatrix4fv(U(depth, "uMVP"), 1, 0, light);
                DrawCloth(); foreach (var part in _props) part.Draw(); GL.glDisable(GL.GL_POLYGON_OFFSET_FILL);
                GL.glBindFramebuffer(GL.GL_FRAMEBUFFER, 0); GL.glViewport(0, 0, SceneWidth, _h); GL.glClearColor(.04f, .06f, .08f, 1); GL.glClear(GL.GL_COLOR_BUFFER_BIT | GL.GL_DEPTH_BUFFER_BIT);
                GL.glDisable(GL.GL_DEPTH_TEST); GL.glUseProgram(background); GL.glUniform2f(U(background, "uScale"), 1, 1); GL.glBindVertexArray(quad); GL.glDrawArrays(GL.GL_TRIANGLE_STRIP, 0, 4);
                GL.glEnable(GL.GL_DEPTH_TEST); Common(solid, mvp, eye); GL.glUniform1i(U(solid, "uSurface"), 0); floor.Draw();
                foreach (var part in _props) { GL.glUniform1i(U(solid, "uSurface"), part.Surface); part.Draw(); }
                Common(cloth, mvp, eye); GL.glBindTexture(GL.GL_TEXTURE_2D, textures[_matIdx]); GL.glUniform1i(U(cloth, "uFabric"), 0); GL.glUniform1i(U(cloth, "uMaterial"), _matIdx);
                GL.glUniform1i(U(cloth, "uStrain"), _strain ? 1 : 0); GL.glUniform1f(U(cloth, "uWidth"), _gpu ? 3 : W); DrawCloth();
                frames++; totalFrames++;
                if (now - hudLast > .5) { _fps = (float)(frames / (now - hudLast)); frames = 0; hudLast = now; if (!_gpu) _stretch = MaxStretch(); Win.SetWindowTextW(hwnd, $"Cloth Studio | {(_gpu ? "GPU banner" : SceneNames[_scene])} | {Mat.Name} | {_fps:0} FPS"); }
                DrawUi(ui);
                CaptureIfRequested();
                uint error = GL.glGetError(); if (error != 0) throw new InvalidOperationException($"OpenGL error 0x{error:X} on frame {totalFrames}.");
                if (capture != null && totalFrames >= frameLimit)
                {
                    SaveFrame(capture); Console.WriteLine($"Captured {capture}; {_simTime:0.00}s simulated; {(_gpu ? GpuCloth.ParticleCount : N * N)} particles; GL errors: 0"); break;
                }
                Win.SwapBuffers(dc);
            }
            foreach (var part in _props) part.Dispose(); _props.Clear();
            foreach (uint tex in textures) { uint t = tex; GL.glDeleteTextures(1, ref t); }
            GL.glDeleteTextures(1, ref shadowTexture); GL.glDeleteFramebuffers(1, ref shadowFbo);
            GL.glDeleteProgram(cloth); GL.glDeleteProgram(solid); GL.glDeleteProgram(depth); GL.glDeleteProgram(background);
        }
        finally { _ui = null; Win.wglMakeCurrent(IntPtr.Zero, IntPtr.Zero); Win.wglDeleteContext(context); Win.ReleaseDC(hwnd, dc); Win.DestroyWindow(hwnd); }
    }
    static void DrawUi(StudioUi ui)
    {
        ui.Begin(); if (!_showUi) return;
        float s = UiScale; ui.Scale = s; ui.Left = SceneWidth; float x = ui.Left;
        ui.Rect(x, 0, PanelWidth, _h, new(.055f, .075f, .105f, 1)); ui.Rect(x, 0, 1, _h, new(.22f, .29f, .34f, 1));
        ui.Text("CLOTH STUDIO", x + 22 * s, 22 * s, 23 * s); ui.Label("MATERIAL & MOTION", 56);
        ui.Label("01  /  CHOOSE A SCENE", 99);
        for (int i = 0; i < 6; i++) { int scene = i; ui.Button(SceneNames[i], 22 + (i % 2) * 132, 123 + (i / 2) * 40, 124, !_gpu && _scene == i, () => SelectScene(scene)); }
        ui.Label("02  /  FEEL THE MATERIAL", 257);
        for (int i = 0; i < 4; i++) { int material = i; ui.Button(Materials[i].Name, 22 + (i % 2) * 132, 281 + (i / 2) * 40, 124, _matIdx == i, () => _matIdx = material); }
        ui.Slider($"Wind  {(_windOn ? _windScale * 5 : 0):0.0}  (base speed)", 376, _windOn ? Math.Clamp(_windScale / 2, 0, 1) : 0, v => { _windScale = v * 2; _windOn = v > 0; });
        ui.Slider($"Contact grip  {Friction:0.00}", 433, Friction, v => Friction = v);
        ui.Slider($"Exposure  {_exposure:0.00}", 490, (_exposure - .5f) / 1.5f, v => _exposure = .5f + v * 1.5f);
        ui.Button(_aero ? "Air drag: on" : "Air drag: off", 22, 551, 124, _aero, () => _aero = !_aero);
        ui.Button(_strain ? "Strain: on" : "Strain: off", 154, 551, 124, _strain, () => _strain = !_strain);
        ui.Button(_gpu ? "Self-contact: CPU" : _selfContact ? "Self-contact: on" : "Self-contact: off", 22, 591, 124, !_gpu && _selfContact, () => { if (!_gpu) _selfContact = !_selfContact; else _notice = "Self-contact needs a CPU scene."; });
        ui.Button(_gpu ? "Tearing: CPU" : _tearing ? "Tearing: on" : "Tearing: off", 154, 591, 124, !_gpu && _tearing, () => { if (!_gpu) _tearing = !_tearing; else _notice = "Tearing needs a CPU scene."; });
        ui.Button(_paused ? "Resume [B]" : "Pause [B]", 22, 645, 124, _paused, () => _paused = !_paused);
        ui.Button("Reset [R]", 154, 645, 124, false, ResetScene);
        ui.Button(_gpu ? "CPU scenes [G]" : "GPU banner [G]", 22, 685, 124, _gpu, ToggleGpu);
        ui.Button(_timeScale < 1 ? "Speed: 0.25x" : "Speed: 1x", 154, 685, 124, _timeScale < 1, () => _timeScale = _timeScale < 1 ? 1 : .25f);
        ui.Text(_gpu ? "102,400 particles / GPU" : "4,096 particles / CPU", x + 22 * s, 739 * s, 12 * s);
        ui.Text(_gpu ? "Banner only; no grabbing or tearing." : $"Max edge stretch: {_stretch * 100:0.0}%", x + 22 * s, 762 * s, 11 * s, new(.55f, .65f, .72f, 1));
        ui.Text($"{_fps:0} FPS   |   time {_simTime:0.0} s", x + 22 * s, 786 * s, 11 * s, new(.55f, .65f, .72f, 1));
        ui.Text("P: screenshot   H: hide panel", x + 22 * s, 819 * s, 11 * s);
        ui.Text("Tab / Enter / arrows: panel controls", x + 22 * s, 840 * s, 10 * s, new(.55f, .65f, .72f, 1));
        ui.Rect(18 * s, 18 * s, 270 * s, 61 * s, new(.03f, .05f, .08f, .84f)); ui.Text(_gpu ? "High-density banner" : SceneNames[_scene], 30 * s, 27 * s, 18 * s);
        ui.Text(StudioMaterials.Names[_matIdx], 30 * s, 53 * s, 12 * s, new(.64f, .80f, .82f, 1));
        if (SceneWidth > 600 * s) { ui.Rect(18 * s, _h - 66 * s, Math.Min(SceneWidth - 36 * s, 565 * s), 48 * s, new(.03f, .05f, .08f, .80f)); ui.Text(_notice, 30 * s, _h - 60 * s, 12 * s); ui.Text("Drag: fabric   Right drag: orbit   Wheel: zoom   X: strain", 30 * s, _h - 39 * s, 11 * s, new(.6f, .68f, .76f, 1)); }
        ui.Draw(_w, _h);
    }
    static void SelectScene(int scene)
    {
        ReleaseGrab(); _scene = scene; _gpu = false; _drape = false; _simTime = 0; _paused = false; _sceneDirty = true;
        _windOn = scene == 0 || scene == 1 || scene == 4; _windScale = scene == 1 ? 1.65f : scene == 4 ? .18f : .42f; _tearing = false;
        InitCloth();
        if (scene == 1) FlagMode();
        if (scene == 2) DropOntoSphere();
        if (scene == 3 || scene == 5) DropOntoFloor();
        if (scene == 4)
        {
            for (int j = 0; j < N; j++) for (int i = 0; i < N; i++) { int k = Idx(i, j); var p = Pos[k]; p.X *= .88f; p.Z += .05f * MathF.Sin(i / (float)(N - 1) * MathF.PI * 12); Pos[k] = Prev[k] = p; Pinned[k] = false; if (j == 0 && (i % 8 == 0 || i == N - 1)) Pin(i, j); }
        }
        _yaw = scene == 2 || scene == 3 || scene == 5 ? .63f : .3f; _pitch = scene == 2 || scene == 3 || scene == 5 ? .46f : .12f; _dist = scene == 1 ? 4.8f : 4.2f;
        Target = new(0, scene == 2 || scene == 3 || scene == 5 ? -.7f : -.12f, .15f);
        if (scene == 2 || scene == 3) { _dist = 3.1f; Target = new(0, -.8f, 0); }
        BuildTethers();
        _notice = scene == 2 ? "Watch the cloth settle around polished metal." : scene == 3 ? "Try silk, then canvas: compare the folds." : scene == 1 ? "Change the wind. Pull a corner and let go." : "Pull the fabric. Explore its folds.";
    }
    static void ResetScene() { if (_gpu) { GpuCloth.Reset(); _simTime = 0; _paused = false; } else SelectScene(_scene); }
    static void ToggleGpu()
    {
        ReleaseGrab(); _gpu = !_gpu;
        if (_gpu) { if (!_gpuReady) { GpuCloth.Init(); _gpuReady = true; } else GpuCloth.Reset(); _simTime = 0; _dist = 5.4f; Target = new(0, -.15f, 0); _yaw = .35f; _pitch = .12f; _notice = "GPU banner: 320 x 320 particles, live in VRAM."; }
        else SelectScene(_scene);
        _sceneDirty = true;
    }
    static void BuildProps()
    {
        foreach (var p in _props) p.Dispose(); _props.Clear();
        var metal = new StudioMesh(1); var fittings = new StudioMesh(3);
        if (_gpu || _scene == 0 || _scene == 4)
        {
            float wide = _gpu ? 1.57f : 1.15f, top = _gpu ? 1.54f : 1.035f, z = _gpu ? 0 : .7f;
            metal.Rod(new(-wide, top, z), new(wide, top, z), .025f);
            foreach (float side in new[] { -wide, wide }) { metal.Rod(new(side, FloorY, z), new(side, top + .07f, z), .031f); fittings.Box(new(side, FloorY + .025f, z), new(.18f, .025f, .24f)); fittings.Sphere(new(side, top, z), .047f, 10, 20); }
            if (!_gpu) for (int i = 0; i < N; i++) if (Pinned[Idx(i, 0)]) fittings.Sphere(PinPos[Idx(i, 0)], .023f, 8, 12);
        }
        else if (_scene == 1) { metal.Rod(new(-1.035f, FloorY, .7f), new(-1.035f, 1.16f, .7f), .028f); fittings.Box(new(-1.035f, FloorY + .035f, .7f), new(.25f, .035f, .25f)); fittings.Sphere(new(-1.035f, 1.2f, .7f), .055f, 12, 20); }
        else if (_scene == 2) metal.Sphere(SphereC, SphereR, 40, 72);
        else if (_scene == 3) { var wood = new StudioMesh(2); wood.Box(BoxCenter, BoxHalf); wood.Upload(); _props.Add(wood); }
        metal.Upload(); fittings.Upload(); _props.Add(metal); _props.Add(fittings);
    }
    static float MaxStretch() { float max = 0; foreach (var c in Cons) if (c.Type == TStruct) max = Math.Max(max, Vector3.Distance(Pos[c.A], Pos[c.B]) / c.Rest - 1); return max; }
    static Vector3 BoxCorrection(Vector3 p)
    {
        // A grid-scale skin keeps triangles between contact nodes off sharp edges.
        Vector3 q = p - BoxCenter, h = BoxHalf + new Vector3(Spacing); Vector3 d = h - Vector3.Abs(q);
        if (d.X <= 0 || d.Y <= 0 || d.Z <= 0) return Vector3.Zero;
        if (d.X < d.Y && d.X < d.Z) return new((q.X < 0 ? -1 : 1) * d.X, 0, 0);
        if (d.Y < d.Z) return new(0, (q.Y < 0 ? -1 : 1) * d.Y, 0);
        return new(0, 0, (q.Z < 0 ? -1 : 1) * d.Z);
    }
    static void BoxCollide()
    {
        for (int k = 0; k < Pos.Length; k++) if (!Pinned[k]) { var delta = BoxCorrection(Pos[k]); if (delta.LengthSquared() > 0) { Pos[k] += delta; var n = Vector3.Normalize(delta); var velocity = Pos[k] - Prev[k]; Prev[k] += (velocity - n * Vector3.Dot(velocity, n)) * (1 - MathF.Pow(1 - Friction, 1f / (Iters + 1))); } }
    }
    static void ReleaseGrab()
    {
        if (_grabIndex >= 0 && Pinned != null) { Pinned[_grabIndex] = _grabWasPinned; if (_grabWasPinned) PinPos[_grabIndex] = _grabOrigPin; Prev[_grabIndex] = Pos[_grabIndex]; }
        _grabIndex = -1; _grab = _orbit = false; _ui?.Up();
    }
    static IntPtr WindowProc(IntPtr hwnd, uint message, IntPtr w, IntPtr l)
    {
        switch (message)
        {
            case Win.WM_GETMINMAXINFO:
                var limits = Marshal.PtrToStructure<Win.MINMAXINFO>(l);
                limits.minTrackSize.x = 960; limits.minTrackSize.y = 720;
                Marshal.StructureToPtr(limits, l, false); return IntPtr.Zero;
            case Win.WM_SIZE: _minimized = (long)w == 1; _w = Math.Max(1, ((int)(long)l) & 65535); _h = Math.Max(1, ((int)(long)l >> 16) & 65535); return IntPtr.Zero;
            case Win.WM_KILLFOCUS: case Win.WM_CAPTURECHANGED: ReleaseGrab(); return IntPtr.Zero;
            case Win.WM_LBUTTONDOWN:
                _mx = Short(l, 0); _my = Short(l, 16); Win.SetCapture(hwnd);
                if (_showUi && _mx >= SceneWidth) { _ui?.Down(_mx, _my); return IntPtr.Zero; }
                _grab = !_gpu; if (_ui != null) _ui.Focus = -1; return IntPtr.Zero;
            case Win.WM_LBUTTONUP: ReleaseGrab(); Win.ReleaseCapture(); return IntPtr.Zero;
            case Win.WM_RBUTTONDOWN: if (Short(l, 0) >= SceneWidth) return IntPtr.Zero; _orbit = true; _lastX = Short(l, 0); _lastY = Short(l, 16); Win.SetCapture(hwnd); return IntPtr.Zero;
            case Win.WM_RBUTTONUP: _orbit = false; Win.ReleaseCapture(); return IntPtr.Zero;
            case Win.WM_MOUSEMOVE:
                _mx = Short(l, 0); _my = Short(l, 16); _ui?.Move(_mx, _my);
                if (_orbit) { _yaw -= (_mx - _lastX) * .006f; _pitch = Math.Clamp(_pitch + (_my - _lastY) * .006f, -1.35f, 1.4f); _lastX = _mx; _lastY = _my; }
                return IntPtr.Zero;
            case Win.WM_MOUSEWHEEL: _dist = Math.Clamp(_dist * MathF.Exp(-((short)((long)w >> 16)) * .0008f), 1.7f, 12); return IntPtr.Zero;
            case Win.WM_KEYDOWN:
                int key = (int)(long)w; bool repeat = (((long)l >> 30) & 1) != 0;
                if (_showUi && _ui != null && _ui.Key(key)) return IntPtr.Zero;
                if (repeat && key != 38 && key != 40) return IntPtr.Zero;
                switch (key)
                {
                    case 32: SelectScene(2); break;
                    case 67: SelectScene(5); break;
                    case 82: ResetScene(); break;
                    case 70: SelectScene(1); break;
                    case 78: SelectScene((_scene + 1) % 6); break;
                    case 77: _matIdx = (_matIdx + 1) % 4; break;
                    case 71: ToggleGpu(); break;
                    case 65: _aero = !_aero; break;
                    case 87: _windOn = !_windOn; break;
                    case 84: if (!_gpu) _tearing = !_tearing; break;
                    case 83: if (!_gpu) _selfContact = !_selfContact; break;
                    case 88: _strain = !_strain; break;
                    case 66: _paused = !_paused; break;
                    case 72: _showUi = !_showUi; break;
                    case 86: _vsync = !_vsync; break;
                    case 80: _shot = true; break;
                    case 38: _windScale = Math.Min(_windScale + .1f, 2); _windOn = true; break;
                    case 40: _windScale = Math.Max(_windScale - .1f, 0); break;
                    case >= 49 and <= 52: if (!_gpu) { ReleaseGrab(); int k = key - 49; ToggleCornerPin((k % 2) * (N - 1), (k / 2) * (N - 1)); BuildTethers(); _sceneDirty = true; } break;
                }
                return IntPtr.Zero;
            case Win.WM_DESTROY: _running = false; Win.PostQuitMessage(0); return IntPtr.Zero;
        }
        return Win.DefWindowProcW(hwnd, message, w, l);
    }
    static float[] Ortho(float l, float r, float b, float t, float n, float f) => [2 / (r - l), 0, 0, 0, 0, 2 / (t - b), 0, 0, 0, 0, -2 / (f - n), 0, -(r + l) / (r - l), -(t + b) / (t - b), -(f + n) / (f - n), 1];
    static void SaveFrame(string path)
    {
        byte[] pixels = new byte[_w * _h * 3]; var h = GCHandle.Alloc(pixels, GCHandleType.Pinned); GL.glPixelStorei(GL.GL_PACK_ALIGNMENT, 1);
        try { GL.glReadPixels(0, 0, _w, _h, GL.GL_RGB, GL.GL_UNSIGNED_BYTE, h.AddrOfPinnedObject()); } finally { h.Free(); }
        path = Path.GetFullPath(path); Directory.CreateDirectory(Path.GetDirectoryName(path)); Png.WriteRgbBottomUp(path, pixels, _w, _h);
    }
}

// Keep fixed physics ticks independent of display refresh. Limit catch-up after
// a stall; discarded wall time never becomes one unstable, oversized substep.
internal sealed class FixedClock
{
    double accumulated;
    public int Advance(double elapsed, float speed)
    {
        if (speed <= 0) { Clear(); return 0; }
        accumulated += Math.Clamp(elapsed, 0, .1) * speed;
        int ticks = Math.Min(6, (int)Math.Floor((accumulated + 1e-9) * 60)); accumulated -= ticks / 60.0;
        if (accumulated > 1.0 / 60) accumulated = 0; return ticks;
    }
    public void Clear() => accumulated = 0;
}
