using System.Diagnostics;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Cloth.Native;
using Cloth.Simulation;

namespace Cloth.Studio;

/// <summary>The application: window, input, the simulation clock, the panel and the frame loop.</summary>
internal sealed class Studio : IDisposable
{
    const string WindowClassName = "ClothStudioWindow";
    const int InitialWidth = 1440, InitialHeight = 960, MinimumWidth = 960, MinimumHeight = 720;
    const float PickRadius = 45f; // pixels
    const float SlowMotion = 0.25f;

    static Studio? current; // the window procedure is static; one studio exists at a time

    readonly SimulationSettings settings = new();
    readonly ClothSim cloth;
    readonly Camera camera = new();
    readonly FrameClock clock = new();
    nint window, dc, context;
    Renderer? renderer;
    StudioUi? ui;
    GpuCloth? banner;
    Exception? windowError;

    int width = InitialWidth, height = InitialHeight;
    bool running = true, minimized;
    int sceneIndex;
    bool gpuMode, paused, slow, strain, showUi = true, vsync = true, screenshotRequested, propsDirty = true;
    bool? appliedVsync;
    float exposure = 1f, simulationTime, fps, stretch;
    string notice = "";

    // Mouse interaction.
    bool grabbing, orbiting;
    int mouseX, mouseY, lastX, lastY;

    public Studio()
    {
        cloth = new ClothSim(settings);
        SelectScene(0);
    }

    Scene CurrentScene => Scene.All[sceneIndex];
    float UiScale => Math.Min(height / 880f, Math.Min(width / 700f, 1.5f));
    int PanelWidth => showUi ? Math.Min((int)(300f * UiScale), width / 2) : 0;
    int SceneWidth => Math.Max(1, width - PanelWidth);

    public unsafe void Run()
    {
        current = this;
        Win32.SetProcessDpiAwarenessContext(Win32.DpiAwarenessContextPerMonitorAwareV2); // also set by app.manifest; covers `dotnet Cloth.dll`
        nint instance = Win32.GetModuleHandleW(0);
        var windowClass = new Win32.WindowClass
        {
            Size = (uint)Marshal.SizeOf<Win32.WindowClass>(),
            Style = Win32.CsOwnDc | Win32.CsHRedraw | Win32.CsVRedraw,
            WindowProc = (nint)(delegate* unmanaged[Stdcall]<nint, uint, nint, nint, nint>)&WindowProc,
            Instance = instance,
            Cursor = Win32.LoadCursorW(0, Win32.IdcArrow),
            ClassName = WindowClassName,
        };
        if (Win32.RegisterClassExW(ref windowClass) == 0)
            throw new InvalidOperationException("Unable to register the window class.");
        window = Win32.CreateWindowExW(0, WindowClassName, "Cloth Studio | Material & motion", Win32.WsOverlappedWindow | Win32.WsVisible,
                                       Win32.CwUseDefault, Win32.CwUseDefault, InitialWidth, InitialHeight, 0, 0, instance, 0);
        if (window == 0)
            throw new InvalidOperationException("Unable to create the window.");
        dc = Win32.GetDC(window);
        context = Gl.CreateContext(dc);
        Gl.Load();
        if (Win32.GetClientRect(window, out Win32.Rect client))
        {
            width = Math.Max(1, client.Right - client.Left);
            height = Math.Max(1, client.Bottom - client.Top);
        }
        renderer = new Renderer();
        ui = new StudioUi();
        uint error = Gl.glGetError();
        if (error != 0)
            throw new InvalidOperationException($"OpenGL reported error 0x{error:X} while creating the scene.");

        var stopwatch = Stopwatch.StartNew();
        double last = 0, reportedAt = 0;
        int framesSinceReport = 0;
        while (running)
        {
            PumpMessages();
            if (!running)
                break;
            double now = stopwatch.Elapsed.TotalSeconds, elapsed = now - last;
            last = now;
            if (minimized)
            {
                clock.Clear();
                Thread.Sleep(40);
                continue;
            }
            if (appliedVsync != vsync)
            {
                Gl.SwapInterval(vsync ? 1 : 0);
                appliedVsync = vsync;
            }

            Matrix4x4 viewProjection = camera.ViewProjection(SceneWidth / (float)height);
            if (grabbing)
                Grab(viewProjection);
            int ticks = clock.Advance(elapsed, paused ? 0 : slow ? SlowMotion : 1);
            for (int tick = 0; tick < ticks; tick++)
                Tick();
            if (!gpuMode)
                renderer.UploadCloth(cloth);
            if (propsDirty)
            {
                renderer.BuildProps(gpuMode ? Support.Crossbar : CurrentScene.Support, gpuMode ? Obstacle.None : CurrentScene.Obstacle, gpuMode, cloth);
                propsDirty = false;
            }
            renderer.Draw(camera, SceneWidth, height, gpuMode ? banner : null, settings.Material, exposure, strain);

            framesSinceReport++;
            if (now - reportedAt > 0.5)
            {
                fps = (float)(framesSinceReport / (now - reportedAt));
                framesSinceReport = 0;
                reportedAt = now;
                if (!gpuMode)
                    stretch = cloth.MaxStretch();
                Win32.SetWindowTextW(window, $"Cloth Studio | {(gpuMode ? "GPU banner" : CurrentScene.Name)} | {settings.Material.Name} | {fps:0} FPS");
            }
            DrawPanel();
            if (screenshotRequested)
                SaveScreenshot();
            Win32.SwapBuffers(dc);
        }
    }

    void Tick()
    {
        if (gpuMode)
            banner!.Step(simulationTime, settings);
        else
            for (int s = 0; s < ClothSim.SubSteps; s++)
                cloth.Step(simulationTime + s * ClothSim.Dt);
        simulationTime += (float)FrameClock.TickSeconds;
    }

    // Scenes ---------------------------------------------------------------------------------

    void SelectScene(int index)
    {
        ReleaseMouse();
        sceneIndex = index;
        gpuMode = false;
        paused = false;
        simulationTime = 0f;
        settings.Tearing = false;
        settings.WindOn = CurrentScene.WindOn;
        settings.WindScale = CurrentScene.WindScale;
        CurrentScene.Apply(cloth);
        camera.Set(CurrentScene.Camera);
        notice = CurrentScene.Notice;
        propsDirty = true;
    }

    void ResetScene()
    {
        if (!gpuMode)
        {
            SelectScene(sceneIndex);
            return;
        }
        banner!.Reset();
        simulationTime = 0f;
        paused = false;
    }

    void ToggleGpu()
    {
        if (gpuMode)
        {
            SelectScene(sceneIndex);
            return;
        }
        ReleaseMouse();
        banner ??= new GpuCloth(); // allocated on first use, reused afterwards
        banner.Reset();
        gpuMode = true;
        simulationTime = 0f;
        camera.Set(Scene.BannerView);
        notice = "GPU banner: 320 x 320 particles, live in VRAM.";
        propsDirty = true;
    }

    void ToggleCornerPin(int corner)
    {
        if (gpuMode)
            return;
        ReleaseMouse();
        cloth.TogglePin((corner % 2) * (ClothSim.N - 1), (corner / 2) * (ClothSim.N - 1));
        propsDirty = true;
    }

    // Mouse ----------------------------------------------------------------------------------

    /// <summary>Picks the particle nearest the cursor on the first frame, then drags it at its own depth.</summary>
    void Grab(in Matrix4x4 viewProjection)
    {
        if (cloth.Grabbed < 0)
        {
            float best = PickRadius * PickRadius;
            int nearest = -1;
            for (int k = 0; k < ClothSim.ParticleCount; k++)
            {
                if (!Camera.Project(viewProjection, cloth.Positions[k], SceneWidth, height, out Vector2 pixel))
                    continue;
                float distance2 = Vector2.DistanceSquared(pixel, new Vector2(mouseX, mouseY));
                if (distance2 < best)
                {
                    best = distance2;
                    nearest = k;
                }
            }
            if (nearest < 0)
                return;
            cloth.BeginGrab(nearest);
        }
        cloth.MoveGrab(Camera.Unproject(viewProjection, cloth.Positions[cloth.Grabbed], mouseX, mouseY, SceneWidth, height));
    }

    void ReleaseMouse()
    {
        cloth.ReleaseGrab();
        grabbing = orbiting = false;
        ui?.Up();
    }

    // Window procedure -----------------------------------------------------------------------

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    static nint WindowProc(nint hwnd, uint message, nint wParam, nint lParam)
    {
        if (current is { } studio)
        {
            try
            {
                if (studio.HandleMessage(hwnd, message, wParam, lParam, out nint result))
                    return result;
            }
            catch (Exception error)
            {
                studio.windowError ??= error; // surfaced by the frame loop; never thrown across native frames
                studio.running = false;
            }
        }
        return Win32.DefWindowProcW(hwnd, message, wParam, lParam);
    }

    bool HandleMessage(nint hwnd, uint message, nint wParam, nint lParam, out nint result)
    {
        result = 0;
        switch (message)
        {
            case Win32.WmGetMinMaxInfo:
                var limits = Marshal.PtrToStructure<Win32.MinMaxInfo>(lParam);
                limits.MinTrackSize = new Win32.Point { X = MinimumWidth, Y = MinimumHeight };
                Marshal.StructureToPtr(limits, lParam, false);
                return true;
            case Win32.WmSize:
                minimized = wParam == Win32.SizeMinimized;
                width = Math.Max(1, (int)lParam & 0xFFFF);
                height = Math.Max(1, ((int)lParam >> 16) & 0xFFFF);
                return true;
            case Win32.WmKillFocus:
            case Win32.WmCaptureChanged:
                ReleaseMouse();
                return true;
            case Win32.WmLButtonDown:
                mouseX = Win32.LowWord(lParam);
                mouseY = Win32.HighWord(lParam);
                Win32.SetCapture(hwnd);
                if (showUi && mouseX >= SceneWidth)
                    ui?.Down(mouseX, mouseY);
                else
                {
                    grabbing = !gpuMode;
                    ui?.ClearFocus();
                }
                return true;
            case Win32.WmLButtonUp:
                ReleaseMouse();
                Win32.ReleaseCapture();
                return true;
            case Win32.WmRButtonDown:
                if (Win32.LowWord(lParam) >= SceneWidth)
                    return true;
                orbiting = true;
                lastX = Win32.LowWord(lParam);
                lastY = Win32.HighWord(lParam);
                Win32.SetCapture(hwnd);
                return true;
            case Win32.WmRButtonUp:
                orbiting = false;
                Win32.ReleaseCapture();
                return true;
            case Win32.WmMouseMove:
                mouseX = Win32.LowWord(lParam);
                mouseY = Win32.HighWord(lParam);
                ui?.Move(mouseX, mouseY);
                if (orbiting)
                {
                    camera.Orbit(mouseX - lastX, mouseY - lastY);
                    lastX = mouseX;
                    lastY = mouseY;
                }
                return true;
            case Win32.WmMouseWheel:
                camera.Zoom(Win32.HighWord(wParam));
                return true;
            case Win32.WmKeyDown:
                bool repeat = (((long)lParam >> 30) & 1) != 0;
                Key((int)wParam, repeat);
                return true;
            case Win32.WmDestroy:
                running = false;
                Win32.PostQuitMessage(0);
                return true;
        }
        return false;
    }

    void Key(int key, bool repeat)
    {
        if (showUi && ui is not null && ui.Key(key))
            return;
        if (repeat && key is not (Win32.VkUp or Win32.VkDown))
            return;
        switch (key)
        {
            case Win32.VkSpace: SelectScene(2); break;
            case 'F': SelectScene(1); break;
            case 'C': SelectScene(5); break;
            case 'N': SelectScene((sceneIndex + 1) % Scene.All.Length); break;
            case 'R': ResetScene(); break;
            case 'M': settings.Material = Material.All[(settings.Material.Index + 1) % Material.All.Length]; break;
            case 'G': ToggleGpu(); break;
            case 'A': settings.Aerodynamic = !settings.Aerodynamic; break;
            case 'W': settings.WindOn = !settings.WindOn; break;
            case 'T': if (!gpuMode) settings.Tearing = !settings.Tearing; break;
            case 'S': if (!gpuMode) settings.SelfContact = !settings.SelfContact; break;
            case 'X': strain = !strain; break;
            case 'B': paused = !paused; break;
            case 'H': showUi = !showUi; break;
            case 'V': vsync = !vsync; break;
            case 'P': screenshotRequested = true; break;
            case Win32.VkUp:
                settings.WindScale = Math.Min(settings.WindScale + 0.1f, 2f);
                settings.WindOn = true;
                break;
            case Win32.VkDown: settings.WindScale = Math.Max(settings.WindScale - 0.1f, 0f); break;
            case >= '1' and <= '4': ToggleCornerPin(key - '1'); break;
        }
    }

    void PumpMessages()
    {
        while (Win32.PeekMessageW(out Win32.Message message, 0, 0, 0, Win32.PmRemove))
        {
            if (message.Id == Win32.WmQuit)
            {
                running = false;
                return;
            }
            Win32.TranslateMessage(ref message);
            Win32.DispatchMessageW(ref message);
        }
        if (windowError is not null)
            throw new InvalidOperationException("The window procedure failed.", windowError);
    }

    // Panel ----------------------------------------------------------------------------------

    void DrawPanel()
    {
        StudioUi panel = ui!;
        panel.Begin();
        if (!showUi)
            return;
        float s = UiScale;
        panel.Scale = s;
        panel.Left = SceneWidth;
        float x = panel.Left;
        panel.Rect(x, 0, PanelWidth, height, new Vector4(0.055f, 0.075f, 0.105f, 1f));
        panel.Rect(x, 0, 1, height, new Vector4(0.22f, 0.29f, 0.34f, 1f));
        panel.Text("CLOTH STUDIO", x + 22 * s, 22 * s, 23 * s);
        panel.Label("MATERIAL & MOTION", 56);

        panel.Label("01  /  CHOOSE A SCENE", 99);
        for (int i = 0; i < Scene.All.Length; i++)
        {
            int scene = i;
            panel.Button(Scene.All[i].Name, 22 + i % 2 * 132, 123 + i / 2 * 40, 124, !gpuMode && sceneIndex == i, () => SelectScene(scene));
        }
        panel.Label("02  /  FEEL THE MATERIAL", 257);
        for (int i = 0; i < Material.All.Length; i++)
        {
            Material material = Material.All[i];
            panel.Button(material.Name, 22 + i % 2 * 132, 281 + i / 2 * 40, 124, settings.Material == material, () => settings.Material = material);
        }
        panel.Slider($"Wind  {(settings.WindOn ? settings.WindScale * 5 : 0):0.0}  (base speed)", 376,
                     settings.WindOn ? Math.Clamp(settings.WindScale / 2f, 0f, 1f) : 0f,
                     v => { settings.WindScale = v * 2f; settings.WindOn = v > 0f; });
        panel.Slider($"Contact grip  {settings.Friction:0.00}", 433, settings.Friction, v => settings.Friction = v);
        panel.Slider($"Exposure  {exposure:0.00}", 490, (exposure - 0.5f) / 1.5f, v => exposure = 0.5f + v * 1.5f);

        panel.Button(settings.Aerodynamic ? "Air drag: on" : "Air drag: off", 22, 551, 124, settings.Aerodynamic, () => settings.Aerodynamic = !settings.Aerodynamic);
        panel.Button(strain ? "Strain: on" : "Strain: off", 154, 551, 124, strain, () => strain = !strain);
        panel.Button(gpuMode ? "Self-contact: CPU" : settings.SelfContact ? "Self-contact: on" : "Self-contact: off", 22, 591, 124,
                     !gpuMode && settings.SelfContact, () => CpuOnly(() => settings.SelfContact = !settings.SelfContact, "Self-contact needs a CPU scene."));
        panel.Button(gpuMode ? "Tearing: CPU" : settings.Tearing ? "Tearing: on" : "Tearing: off", 154, 591, 124,
                     !gpuMode && settings.Tearing, () => CpuOnly(() => settings.Tearing = !settings.Tearing, "Tearing needs a CPU scene."));
        panel.Button(paused ? "Resume [B]" : "Pause [B]", 22, 645, 124, paused, () => paused = !paused);
        panel.Button("Reset [R]", 154, 645, 124, false, ResetScene);
        panel.Button(gpuMode ? "CPU scenes [G]" : "GPU banner [G]", 22, 685, 124, gpuMode, ToggleGpu);
        panel.Button(slow ? "Speed: 0.25x" : "Speed: 1x", 154, 685, 124, slow, () => slow = !slow);

        panel.Text(gpuMode ? $"{GpuCloth.ParticleCount:N0} particles / GPU" : $"{ClothSim.ParticleCount:N0} particles / CPU", x + 22 * s, 739 * s, 12 * s);
        panel.Text(gpuMode ? "Banner only; no grabbing or tearing." : $"Max edge stretch: {stretch * 100:0.0}%", x + 22 * s, 762 * s, 11 * s, StudioUi.Muted);
        panel.Text($"{fps:0} FPS   |   time {simulationTime:0.0} s", x + 22 * s, 786 * s, 11 * s, StudioUi.Muted);
        panel.Text("P: screenshot   H: hide panel", x + 22 * s, 819 * s, 11 * s);
        panel.Text("Tab / Enter / arrows: panel controls", x + 22 * s, 840 * s, 10 * s, StudioUi.Muted);

        // Scene caption and the notice strip over the viewport.
        panel.Rect(18 * s, 18 * s, 270 * s, 61 * s, new Vector4(0.03f, 0.05f, 0.08f, 0.84f));
        panel.Text(gpuMode ? "High-density banner" : CurrentScene.Name, 30 * s, 27 * s, 18 * s);
        panel.Text(settings.Material.Caption, 30 * s, 53 * s, 12 * s, new Vector4(0.64f, 0.80f, 0.82f, 1f));
        if (SceneWidth > 600 * s)
        {
            panel.Rect(18 * s, height - 66 * s, Math.Min(SceneWidth - 36 * s, 565 * s), 48 * s, new Vector4(0.03f, 0.05f, 0.08f, 0.80f));
            panel.Text(notice, 30 * s, height - 60 * s, 12 * s);
            panel.Text("Drag: fabric   Right drag: orbit   Wheel: zoom   X: strain", 30 * s, height - 39 * s, 11 * s, new Vector4(0.6f, 0.68f, 0.76f, 1f));
        }
        panel.Draw(width, height);
    }

    void CpuOnly(Action action, string reason)
    {
        if (gpuMode)
            notice = reason;
        else
            action();
    }

    /// <summary>Reads the frame just rendered and writes it as a PNG beside the executable.</summary>
    void SaveScreenshot()
    {
        screenshotRequested = false;
        var pixels = new byte[width * height * 3];
        Gl.ReadPixels(width, height, pixels);
        string name = $"screenshot_{DateTime.Now:yyyyMMdd_HHmmss}.png";
        try
        {
            Png.WriteRgbBottomUp(Path.Combine(AppContext.BaseDirectory, name), pixels, width, height);
            notice = "Saved: " + name;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            notice = "Screenshot failed: choose a writable application folder.";
        }
    }

    public void Dispose()
    {
        if (context != 0)
        {
            banner?.Dispose();
            ui?.Dispose();
            renderer?.Dispose();
            Win32.wglMakeCurrent(0, 0);
            Win32.wglDeleteContext(context);
        }
        if (window != 0)
        {
            Win32.ReleaseDC(window, dc);
            Win32.DestroyWindow(window);
        }
        current = null;
    }
}
