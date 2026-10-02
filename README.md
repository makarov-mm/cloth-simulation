# Cloth — material & motion

A small, interactive cloth studio in C# and raw OpenGL. Pull a gingham sheet, fly a flag in turbulent wind, or drop blue satin over polished metal. Change the material while the simulation runs and watch the folds respond.

**No engine, no NuGet packages, no downloaded textures.** Win32/WGL, OpenGL and the .NET base class library do the work. Fabric maps, wood, metal props, lighting and the interface are generated at runtime. The project remains standalone and MIT-licensed.

![Gingham cotton in the cloth studio](screenshot1.jpg)

## Try it

Requirements: **Windows 10/11**, a **.NET 10 SDK**, and a graphics driver supporting **OpenGL 4.3 core**. The included `global.json` selects a stable .NET 10 SDK. No preview SDK is required.

```powershell
dotnet run --project Cloth.csproj -c Release
```

The simulation starts immediately. Drag the fabric with the left mouse button; orbit with the right button and zoom with the wheel. All main settings are also available in the panel. Press `H` for a clean view and `P` to save a PNG beside the executable.

## Scenes and materials

| Scene | Experiment |
| --- | --- |
| Hanging sheet | Two corner pins, gravity and a gentle breeze. Pull and release a fold. |
| Wind flag | One pinned edge. Compare normal-pressure wind with the simpler force mode. |
| Sphere drape | Drop a sheet over a polished metal sphere. Change contact grip. |
| Wooden crate | Watch fabric settle over sharp edges and form a hanging skirt. |
| Pleated curtain | Multiple top attachments and initial pleats. Compare silk and canvas. |
| Free fall | Release a horizontal sheet above the floor; grab it while it falls. |

| Material | Appearance and behaviour |
| --- | --- |
| Cotton | Red-and-cream gingham, woven bump detail and stitched hems; moderate bending compliance. |
| Silk | Blue satin, directional highlights and soft bending. |
| Canvas | Warm coarse weave and a stiffer bending response. |
| Rubber | Teal, smooth surface with elastic stretch; no woven pattern or stitching. |

![Silk draped over a sphere](Docs/images/silk.jpg)

Rendering uses two-sided fragment lighting, UV-anchored mipmapped fabric textures, weave bump mapping, an approximate satin sheen, tone mapping and exposure. A 2048-pixel depth shadow map with a 5×5 PCF filter replaces the old overlapping projected shadows. Metal supports, brass fittings and procedural wood give the cloth a setting and a sense of scale. These are lightweight raster effects, not path tracing or a measured textile BRDF.

## CPU and GPU

The default **64×64 CPU mesh** supports all six scenes, grabbing, corner pins, tearing, particle self-contact and collisions with the floor, sphere or crate.

`G` selects a separate **320×320 GPU banner**: 102,400 particles, approximately 611,000 constraints, compute-shader integration and a 12-colour graph-coloured XPBD solver. Positions remain on the GPU. It uses the same material renderer and shadow map; initial normals are built before the first aerodynamic step. GPU buffers are allocated on first use and reused on reset.

The banner has its own dimensions and pinning. It does **not** support grabbing, tearing, self-contact, the sphere or crate. The panel identifies those restrictions. Choose a scene or press `G` to return to the CPU.

## Controls

| Input | Action |
| --- | --- |
| Left drag | Grab a cloth particle in a CPU scene |
| Right drag / wheel | Orbit / zoom |
| Panel buttons | Choose scene or material; toggle simulation options |
| Panel sliders | Wind, contact grip and exposure |
| `B` | Pause / resume |
| `R` | Reset the current scene, repairing tears; restore its starting wind and camera |
| `N` | Next CPU scene |
| `Space` / `F` / `C` | Sphere drape / flag / free fall |
| `M` | Next material |
| `W` / `Up` / `Down` | Toggle / increase / decrease wind |
| `A` | Toggle aerodynamic pressure and air drag; off uses a direct wind force |
| `S` / `T` | Toggle CPU self-contact / tearing |
| `1`–`4` | Toggle CPU corner pins: top-left, top-right, bottom-left, bottom-right |
| `X` | Show an approximate stretch heatmap |
| `G` | GPU banner / CPU scenes |
| `H` | Hide / show panel |
| `P` | Save a PNG beside the executable |
| `V` | Toggle VSync |
| `Tab`, `Enter`, `Left` / `Right` | Focus panel controls, activate buttons, adjust a focused slider |

The panel also offers quarter-speed playback. Losing focus or mouse capture releases a drag, preventing a stuck grab. The minimum window size is 960×720 to keep the panel usable. A writable application folder is needed for screenshots.

## Simulation notes

Verlet integration advances a grid of particles. Structural, shear and two-edge bending-distance constraints are solved with XPBD:

```text
alphaTilde = compliance / dt²
dLambda = (-C - alphaTilde × lambda) / (wa + wb + alphaTilde)
```

Compliance is selected from the material table. XPBD reduces timestep and iteration sensitivity; finite solver convergence still affects stretch. The cloth is a visual real-time model, not a calibrated textile engineering solver. Bending-distance constraints approximate bending rather than modelling a full shell.

Physics runs from a wall-clock accumulator: **120 CPU substeps or 240 GPU substeps per simulated second**, independent of render FPS under normal load. Catch-up is bounded after a stall; on an overloaded machine simulation time can fall behind wall time instead of taking a large unstable step. Pausing clears accumulated time.

CPU materials use slack upper-distance constraints to permanent pins to reduce excessive extension near the attachments. These constraints allow folds; rubber has a larger elastic allowance. They are disabled while tearing is enabled and do not reconnect torn topology.

Wind combines a steady breeze, gusts and a finite-difference curl of a noise potential. Aerodynamic mode applies a quadratic normal-pressure term from relative air velocity. CPU normals are area-weighted over surviving triangles so removed faces do not contribute after a tear. GPU aerodynamic normals come from the preceding completed mesh build.

Self-contact is particle-based, and obstacle contact projects nodes out of the surface. The crate includes a grid-sized contact skin to keep triangles from cutting through sharp edges. This is discrete collision handling: very forceful dragging can still produce intersections. Tearing removes overstretched constraints and their affected quads; it is a deliberately coarse fracture model.

The stretch heatmap estimates extension in the UV directions from the rendered surface. It is **not stress in physical units**. The CPU panel separately reports the maximum structural-edge extension relative to its rest length.

## Verification and screenshots

Run the dependency-free regression checks without opening a window:

```powershell
dotnet run -c Release -- --self-test
```

For console output from the built Windows application, invoke its DLL:

```powershell
dotnet bin/Release/net10.0/Cloth.dll --self-test
```

A deterministic capture mode renders through the real OpenGL pipeline into a hidden window. It requires a working Windows graphics session and GPU; it is not a software/headless renderer.

```powershell
dotnet bin/Release/net10.0/Cloth.dll --capture cotton.png --frames 180
dotnet bin/Release/net10.0/Cloth.dll --capture silk.png --scene 2 --material 1 --frames 240
dotnet bin/Release/net10.0/Cloth.dll --capture banner.png --gpu --frames 180
```

`--scene` is 0–5 in panel order; `--material` is 0–3 in table order. `--no-ui` hides the overlay. `--width` and `--height` specify the initial outer window dimensions, so the captured client area is slightly smaller. Each captured frame advances 1/60 simulated second. Capture-mode FPS is not a benchmark of interactive performance.

The latest change and validation notes are in [Docs/CHANGES-2026-10-02.txt](Docs/CHANGES-2026-10-02.txt).

## Source map

| File | Responsibility |
| --- | --- |
| `Program.cs` | CPU XPBD, wind, contact, topology, picking and GL setup helpers |
| `ClothTethers.cs` | Unilateral pin-distance constraints |
| `GpuCloth.cs` | Compute solver, GPU mesh, initialisation and reset |
| `Studio.cs` | Scene setup, fixed clock, render passes, panel and input routing |
| `StudioMaterials.cs` | Procedural fabric maps and lighting shaders |
| `StudioMesh.cs` | Procedural supports and obstacle meshes |
| `StudioUi.cs` | OpenGL overlay and a GDI atlas of the installed Segoe UI font |
| `SelfTests.cs` | Dependency-free regression checks |
| `GL.cs`, `Win.cs` | Native API bindings |
| `Png.cs` | Dependency-free PNG encoder |

## License and support

MIT. Copyright Mykhailo Makarov; see [LICENSE](LICENSE).

[![GitHub Sponsors](https://img.shields.io/github/sponsors/makarov-mm?style=flat&logo=github)](https://github.com/sponsors/makarov-mm)
