using System.Numerics;
using Cloth.Native;
using Cloth.Simulation;

namespace Cloth.Studio;

/// <summary>
/// Owns the GL resources of the scene and draws a frame: a depth pass into the 2048² shadow map,
/// then the backdrop, floor, props and cloth with the material shaders.
/// </summary>
internal sealed class Renderer : IDisposable
{
    const int ShadowSize = 2048;
    static readonly Vector3 LightPosition = new(3.5f, 6.5f, 4.5f), LightTarget = new(0f, -0.3f, 0f);

    readonly uint clothProgram, solidProgram, depthProgram, backgroundProgram;
    readonly uint quadVao, quadVbo, clothVao, clothVbo, clothEbo, shadowTexture, shadowFbo;
    readonly uint[] fabricTextures = new uint[Material.All.Length];
    readonly StudioMesh floor = new(0);
    readonly List<StudioMesh> props = [];
    readonly Matrix4x4 lightViewProjection;
    readonly ProgramUniforms cloth, solid;
    readonly int depthMvp, clothFabric, clothMaterial, clothStrain, clothWidth, solidSurface;
    int clothIndexCount;

    /// <summary>Locations shared by the two lit shaders.</summary>
    readonly record struct ProgramUniforms(int Mvp, int LightMvp, int Camera, int Exposure, int SceneSize, int Shadow)
    {
        public static ProgramUniforms Of(uint program) => new(
            Gl.UniformLocation(program, "uMVP"), Gl.UniformLocation(program, "uLightMVP"), Gl.UniformLocation(program, "uCam"),
            Gl.UniformLocation(program, "uExposure"), Gl.UniformLocation(program, "uSceneSize"), Gl.UniformLocation(program, "uShadow"));
    }

    public Renderer()
    {
        clothProgram = Gl.BuildProgram(StudioMaterials.Vertex, StudioMaterials.ClothFragment);
        solidProgram = Gl.BuildProgram(StudioMaterials.Vertex, StudioMaterials.SolidFragment);
        depthProgram = Gl.BuildProgram(StudioMaterials.DepthVertex, StudioMaterials.DepthFragment);
        backgroundProgram = Gl.BuildProgram(StudioMaterials.QuadVertex, StudioMaterials.Background);
        cloth = ProgramUniforms.Of(clothProgram);
        solid = ProgramUniforms.Of(solidProgram);
        depthMvp = Gl.UniformLocation(depthProgram, "uMVP");
        clothFabric = Gl.UniformLocation(clothProgram, "uFabric");
        clothMaterial = Gl.UniformLocation(clothProgram, "uMaterial");
        clothStrain = Gl.UniformLocation(clothProgram, "uStrain");
        clothWidth = Gl.UniformLocation(clothProgram, "uWidth");
        solidSurface = Gl.UniformLocation(solidProgram, "uSurface");

        // Full-screen quad for the backdrop.
        quadVao = Gl.GenVertexArray();
        Gl.BindVertexArray(quadVao);
        quadVbo = Gl.GenBuffer();
        Gl.BindBuffer(Gl.ArrayBuffer, quadVbo);
        Gl.BufferData<float>(Gl.ArrayBuffer, [-1f, -1f, 0f, 0f, 1f, -1f, 1f, 0f, -1f, 1f, 0f, 1f, 1f, 1f, 1f, 1f], Gl.StaticDraw);
        Gl.VertexAttribPointer(0, 2, 4 * sizeof(float), 0);
        Gl.VertexAttribPointer(1, 2, 4 * sizeof(float), 2 * sizeof(float));

        // CPU cloth mesh: the vertex buffer is streamed every frame, the index buffer on tears.
        clothVao = Gl.GenVertexArray();
        Gl.BindVertexArray(clothVao);
        clothVbo = Gl.GenBuffer();
        Gl.BindBuffer(Gl.ArrayBuffer, clothVbo);
        Gl.BufferData(Gl.ArrayBuffer, ClothSim.ParticleCount * 8 * sizeof(float), Gl.DynamicDraw);
        Gl.VertexAttribPointer(0, 3, 8 * sizeof(float), 0);
        Gl.VertexAttribPointer(1, 3, 8 * sizeof(float), 3 * sizeof(float));
        Gl.VertexAttribPointer(2, 2, 8 * sizeof(float), 6 * sizeof(float));
        clothEbo = Gl.GenBuffer();
        Gl.BindBuffer(Gl.ElementArrayBuffer, clothEbo);
        Gl.BindVertexArray(0);

        for (int i = 0; i < fabricTextures.Length; i++)
            fabricTextures[i] = StudioMaterials.UploadTexture(i);
        floor.Box(new Vector3(0f, ClothSim.FloorY - 0.04f, 0f), new Vector3(120f, 0.04f, 120f));
        floor.Upload();

        shadowTexture = Gl.GenTexture();
        Gl.glBindTexture(Gl.Texture2D, shadowTexture);
        Gl.TexImage2D(Gl.DepthComponent24, ShadowSize, ShadowSize, Gl.DepthComponent, Gl.Float, []);
        Gl.glTexParameteri(Gl.Texture2D, Gl.TextureMinFilter, (int)Gl.Nearest);
        Gl.glTexParameteri(Gl.Texture2D, Gl.TextureMagFilter, (int)Gl.Nearest);
        Gl.glTexParameteri(Gl.Texture2D, Gl.TextureWrapS, (int)Gl.ClampToEdge);
        Gl.glTexParameteri(Gl.Texture2D, Gl.TextureWrapT, (int)Gl.ClampToEdge);
        shadowFbo = Gl.GenFramebuffer();
        Gl.BindFramebuffer(shadowFbo);
        Gl.FramebufferDepthTexture(shadowTexture);
        Gl.glDrawBuffer(0);
        Gl.glReadBuffer(0);
        if (!Gl.FramebufferIsComplete())
            throw new InvalidOperationException("The shadow framebuffer is incomplete.");
        Gl.BindFramebuffer(0);

        lightViewProjection = Matrix4x4.CreateLookAt(LightPosition, LightTarget, Vector3.UnitY) *
                              Camera.Orthographic(-4.2f, 4.2f, -4.2f, 4.2f, 0.1f, 18f);
    }

    /// <summary>Streams the CPU mesh; the index buffer is re-uploaded only when the topology changed.</summary>
    public void UploadCloth(ClothSim sim)
    {
        bool indicesChanged = sim.BuildMesh();
        Gl.BindVertexArray(clothVao);
        Gl.BindBuffer(Gl.ArrayBuffer, clothVbo);
        Gl.BufferData<float>(Gl.ArrayBuffer, sim.Vertices, Gl.DynamicDraw);
        if (indicesChanged)
        {
            Gl.BindBuffer(Gl.ElementArrayBuffer, clothEbo);
            Gl.BufferData(Gl.ElementArrayBuffer, sim.Indices, Gl.StaticDraw);
            clothIndexCount = sim.Indices.Length;
        }
        Gl.BindVertexArray(0);
    }

    /// <summary>Rebuilds the supports and obstacles; the banner has its own wider crossbar.</summary>
    public void BuildProps(Support support, Obstacle obstacle, bool banner, ClothSim sim)
    {
        foreach (StudioMesh prop in props)
            prop.Dispose();
        props.Clear();
        var steel = new StudioMesh(1);
        var brass = new StudioMesh(3);
        const float floorY = ClothSim.FloorY;
        switch (support)
        {
            case Support.Crossbar:
            {
                float wide = banner ? 1.57f : 1.15f, top = banner ? 1.54f : 1.035f, z = banner ? 0f : 0.7f;
                steel.Rod(new Vector3(-wide, top, z), new Vector3(wide, top, z), 0.025f);
                foreach (float side in (ReadOnlySpan<float>)[-wide, wide])
                {
                    steel.Rod(new Vector3(side, floorY, z), new Vector3(side, top + 0.07f, z), 0.031f);
                    brass.Box(new Vector3(side, floorY + 0.025f, z), new Vector3(0.18f, 0.025f, 0.24f));
                    brass.Sphere(new Vector3(side, top, z), 0.047f, 10, 20);
                }
                if (!banner) // a clip at every pin along the top edge
                    for (int i = 0; i < ClothSim.N; i++)
                        if (sim.Pinned[ClothSim.Index(i, 0)])
                            brass.Sphere(sim.PinPositions[ClothSim.Index(i, 0)], 0.023f, 8, 12);
                break;
            }
            case Support.Flagpole:
                steel.Rod(new Vector3(-1.035f, floorY, 0.7f), new Vector3(-1.035f, 1.16f, 0.7f), 0.028f);
                brass.Box(new Vector3(-1.035f, floorY + 0.035f, 0.7f), new Vector3(0.25f, 0.035f, 0.25f));
                brass.Sphere(new Vector3(-1.035f, 1.2f, 0.7f), 0.055f, 12, 20);
                break;
        }
        switch (obstacle)
        {
            case Obstacle.Sphere:
                steel.Sphere(ClothSim.SphereCenter, ClothSim.SphereRadius, 40, 72);
                break;
            case Obstacle.Crate:
                var wood = new StudioMesh(2);
                wood.Box(ClothSim.CrateCenter, ClothSim.CrateHalf);
                wood.Upload();
                props.Add(wood);
                break;
        }
        steel.Upload();
        brass.Upload();
        props.Add(steel);
        props.Add(brass);
    }

    /// <summary>Draws the scene into the window's scene area; the cloth comes from the CPU mesh or the GPU banner.</summary>
    public void Draw(Camera camera, int sceneWidth, int height, GpuCloth? banner, Material material, float exposure, bool strain)
    {
        float aspect = sceneWidth / (float)Math.Max(1, height);
        Matrix4x4 viewProjection = camera.ViewProjection(aspect);
        Vector3 eye = camera.Eye;

        // Shadow pass.
        Gl.BindFramebuffer(shadowFbo);
        Gl.glViewport(0, 0, ShadowSize, ShadowSize);
        Gl.glEnable(Gl.DepthTest);
        Gl.glDepthMask(1);
        Gl.glClear(Gl.DepthBufferBit);
        Gl.glEnable(Gl.PolygonOffsetFill);
        Gl.glPolygonOffset(1.5f, 3f);
        Gl.UseProgram(depthProgram);
        Gl.Uniform(depthMvp, lightViewProjection);
        DrawCloth(banner);
        foreach (StudioMesh prop in props)
            prop.Draw();
        Gl.glDisable(Gl.PolygonOffsetFill);

        // Main pass.
        Gl.BindFramebuffer(0);
        Gl.glViewport(0, 0, sceneWidth, height);
        Gl.glClearColor(0.04f, 0.06f, 0.08f, 1f);
        Gl.glClear(Gl.ColorBufferBit | Gl.DepthBufferBit);
        Gl.glDisable(Gl.DepthTest);
        Gl.UseProgram(backgroundProgram);
        Gl.BindVertexArray(quadVao);
        Gl.glDrawArrays(Gl.TriangleStrip, 0, 4);

        Gl.glEnable(Gl.DepthTest);
        Lit(solidProgram, solid, viewProjection, eye, sceneWidth, height, exposure);
        Gl.Uniform(solidSurface, floor.Surface);
        floor.Draw();
        foreach (StudioMesh prop in props)
        {
            Gl.Uniform(solidSurface, prop.Surface);
            prop.Draw();
        }
        Lit(clothProgram, cloth, viewProjection, eye, sceneWidth, height, exposure);
        Gl.ActiveTexture(0);
        Gl.glBindTexture(Gl.Texture2D, fabricTextures[material.Index]);
        Gl.Uniform(clothFabric, 0);
        Gl.Uniform(clothMaterial, material.Index);
        Gl.Uniform(clothStrain, strain ? 1 : 0);
        Gl.Uniform(clothWidth, banner is null ? ClothSim.Width : GpuCloth.Width);
        DrawCloth(banner);
        Gl.BindVertexArray(0);
    }

    void DrawCloth(GpuCloth? banner)
    {
        if (banner is not null)
        {
            banner.Draw();
            return;
        }
        Gl.BindVertexArray(clothVao);
        Gl.glDrawElements(Gl.Triangles, clothIndexCount, Gl.UnsignedInt, 0);
    }

    void Lit(uint program, ProgramUniforms uniforms, in Matrix4x4 viewProjection, Vector3 eye, int sceneWidth, int height, float exposure)
    {
        Gl.UseProgram(program);
        Gl.Uniform(uniforms.Mvp, viewProjection);
        Gl.Uniform(uniforms.LightMvp, lightViewProjection);
        Gl.Uniform(uniforms.Camera, eye);
        Gl.Uniform(uniforms.Exposure, exposure);
        Gl.Uniform(uniforms.SceneSize, sceneWidth, height);
        Gl.ActiveTexture(1);
        Gl.glBindTexture(Gl.Texture2D, shadowTexture);
        Gl.Uniform(uniforms.Shadow, 1);
        Gl.ActiveTexture(0);
    }

    public void Dispose()
    {
        foreach (StudioMesh prop in props)
            prop.Dispose();
        props.Clear();
        floor.Dispose();
        foreach (uint texture in fabricTextures)
            Gl.DeleteTexture(texture);
        Gl.DeleteTexture(shadowTexture);
        Gl.DeleteFramebuffer(shadowFbo);
        foreach (uint buffer in (ReadOnlySpan<uint>)[quadVbo, clothVbo, clothEbo])
            Gl.DeleteBuffer(buffer);
        Gl.DeleteVertexArray(quadVao);
        Gl.DeleteVertexArray(clothVao);
        foreach (uint program in (ReadOnlySpan<uint>)[clothProgram, solidProgram, depthProgram, backgroundProgram])
            Gl.DeleteProgram(program);
    }
}
