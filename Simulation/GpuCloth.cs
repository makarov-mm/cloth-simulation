using System.Numerics;
using Cloth.Native;

namespace Cloth.Simulation;

/// <summary>
/// A 320 × 320 banner solved entirely in compute shaders. Positions never leave VRAM: prediction,
/// the graph-coloured XPBD relaxation, floor contact and the render mesh (positions and normals)
/// all run on the GPU and the draw call reads the same buffer.
///
/// Constraints are partitioned into twelve colours in which no two constraints share a particle,
/// so each colour is one race-free dispatch without atomics. Constraint type is implied by the
/// colour; the compliance arrives as a uniform, so switching materials costs nothing.
///
/// Grabbing, tearing, self-contact and obstacles are CPU-only features.
/// </summary>
internal sealed class GpuCloth : IDisposable
{
    public const int Side = 320;
    public const int ParticleCount = Side * Side;
    public const float Width = 3f;
    const int SubSteps = 4;
    const float Dt = 1f / 240f; // SubSteps × Dt = one 60 Hz tick
    const int Iterations = 4;
    const float Gravity = 9.8f, Damping = 0.99f;
    const float FloorY = ClothSim.FloorY, FloorMargin = 0.01f;
    const float AeroCoefficient = 0.14f, AeroMaxRelative = 30f;
    const int LocalSize = 256;
    const int Colours = 12; // 4 structural, 4 shear, 4 bend

    readonly uint positions, previous, lambdas, constraints, vertices, indexBuffer, vao;
    readonly uint predict, clear, solve, floor, build;
    readonly float[] initialPositions = new float[ParticleCount * 4];
    readonly int[] colourOffset = new int[Colours], colourCount = new int[Colours];
    readonly int indexCount;
    readonly int predictTime, predictWindScale, predictWindOn, predictAero;
    readonly int solveOffset, solveCount, solveCompliance, floorFriction;

    public int ConstraintCount { get; }

    public GpuCloth()
    {
        // Particles: xyz plus inverse mass in w; the top edge is pinned.
        for (int j = 0; j < Side; j++)
            for (int i = 0; i < Side; i++)
            {
                int k = Index(i, j) * 4;
                initialPositions[k] = (i / (float)(Side - 1) - 0.5f) * Width;
                initialPositions[k + 1] = Width * 0.5f - j / (float)(Side - 1) * Width;
                initialPositions[k + 3] = j == 0 ? 0f : 1f;
            }

        // Analytic graph colouring on the grid:
        //   0,1   horizontal structural, by i & 1       6,7   '/' shear, by i & 1
        //   2,3   vertical structural, by j & 1         8,9   horizontal bend (i,j)-(i+2,j), by (i >> 1) & 1
        //   4,5   '\' shear, by i & 1                   10,11 vertical bend (i,j)-(i,j+2), by (j >> 1) & 1
        // Two bend constraints conflict only when their start columns differ by exactly two, and
        // (i >> 1) & 1 flips every two columns, so conflicting pairs always get different colours.
        var buckets = new List<(int A, int B, float Length)>[Colours];
        for (int c = 0; c < Colours; c++)
            buckets[c] = [];
        void Add(int colour, int i0, int j0, int i1, int j1) =>
            buckets[colour].Add((Index(i0, j0), Index(i1, j1), Vector3.Distance(Position(i0, j0), Position(i1, j1))));
        for (int j = 0; j < Side; j++)
            for (int i = 0; i < Side; i++)
            {
                if (i + 1 < Side) Add(i & 1, i, j, i + 1, j);
                if (j + 1 < Side) Add(2 + (j & 1), i, j, i, j + 1);
                if (i + 1 < Side && j + 1 < Side) Add(4 + (i & 1), i, j, i + 1, j + 1);
                if (i + 1 < Side && j + 1 < Side) Add(6 + (i & 1), i + 1, j, i, j + 1);
                if (i + 2 < Side) Add(8 + ((i >> 1) & 1), i, j, i + 2, j);
                if (j + 2 < Side) Add(10 + ((j >> 1) & 1), i, j, i, j + 2);
            }
        foreach (var bucket in buckets)
            ConstraintCount += bucket.Count;

        // One record per constraint (a, b, rest bits, pad), ordered by colour.
        var records = new int[ConstraintCount * 4];
        int w = 0;
        for (int c = 0; c < Colours; c++)
        {
            colourOffset[c] = w / 4;
            colourCount[c] = buckets[c].Count;
            foreach (var (a, b, length) in buckets[c])
            {
                records[w++] = a;
                records[w++] = b;
                records[w++] = BitConverter.SingleToInt32Bits(length);
                records[w++] = 0;
            }
        }

        var indices = new uint[(Side - 1) * (Side - 1) * 6];
        int e = 0;
        for (int j = 0; j < Side - 1; j++)
            for (int i = 0; i < Side - 1; i++)
            {
                uint a = (uint)Index(i, j), b = (uint)Index(i + 1, j), c = (uint)Index(i, j + 1), d = (uint)Index(i + 1, j + 1);
                indices[e++] = a; indices[e++] = b; indices[e++] = c;
                indices[e++] = b; indices[e++] = d; indices[e++] = c;
            }
        indexCount = indices.Length;

        positions = Storage<float>(initialPositions);
        previous = Storage<float>(initialPositions); // same start, zero velocity
        lambdas = Storage(ConstraintCount * sizeof(float));
        constraints = Storage<int>(records);
        vertices = Storage(ParticleCount * 8 * sizeof(float)); // position, normal, uv per particle

        vao = Gl.GenVertexArray();
        Gl.BindVertexArray(vao);
        Gl.BindBuffer(Gl.ArrayBuffer, vertices);
        const int stride = 8 * sizeof(float);
        Gl.VertexAttribPointer(0, 3, stride, 0);
        Gl.VertexAttribPointer(1, 3, stride, 3 * sizeof(float));
        Gl.VertexAttribPointer(2, 2, stride, 6 * sizeof(float));
        indexBuffer = Gl.GenBuffer();
        Gl.BindBuffer(Gl.ElementArrayBuffer, indexBuffer);
        Gl.BufferData<uint>(Gl.ElementArrayBuffer, indices, Gl.StaticDraw);
        Gl.BindVertexArray(0);

        predict = Gl.BuildComputeProgram(PredictSource);
        clear = Gl.BuildComputeProgram(ClearSource);
        solve = Gl.BuildComputeProgram(SolveSource);
        floor = Gl.BuildComputeProgram(FloorSource);
        build = Gl.BuildComputeProgram(BuildSource);

        // Constant uniforms are set once; only the per-step values are updated later.
        Gl.UseProgram(predict);
        Gl.Uniform(Gl.UniformLocation(predict, "uCount"), ParticleCount);
        Gl.Uniform(Gl.UniformLocation(predict, "uDt"), Dt);
        Gl.Uniform(Gl.UniformLocation(predict, "uDamp"), Damping);
        Gl.Uniform(Gl.UniformLocation(predict, "uGravity"), Gravity);
        Gl.Uniform(Gl.UniformLocation(predict, "uWindDir"), Wind.Direction);
        Gl.Uniform(Gl.UniformLocation(predict, "uBaseBreeze"), Wind.BaseBreeze);
        Gl.Uniform(Gl.UniformLocation(predict, "uCurlStrength"), Wind.CurlStrength);
        Gl.Uniform(Gl.UniformLocation(predict, "uNoiseFrequency"), Wind.NoiseFrequency);
        Gl.Uniform(Gl.UniformLocation(predict, "uScrollSpeed"), Wind.ScrollSpeed);
        Gl.Uniform(Gl.UniformLocation(predict, "uAeroCoeff"), AeroCoefficient);
        Gl.Uniform(Gl.UniformLocation(predict, "uAeroMaxRel"), AeroMaxRelative);
        predictTime = Gl.UniformLocation(predict, "uTime");
        predictWindScale = Gl.UniformLocation(predict, "uWindScale");
        predictWindOn = Gl.UniformLocation(predict, "uWindOn");
        predictAero = Gl.UniformLocation(predict, "uAero");
        Gl.UseProgram(clear);
        Gl.Uniform(Gl.UniformLocation(clear, "uCount"), ConstraintCount);
        Gl.UseProgram(solve);
        Gl.Uniform(Gl.UniformLocation(solve, "uDt"), Dt);
        solveOffset = Gl.UniformLocation(solve, "uOffset");
        solveCount = Gl.UniformLocation(solve, "uColorCount");
        solveCompliance = Gl.UniformLocation(solve, "uCompliance");
        Gl.UseProgram(floor);
        Gl.Uniform(Gl.UniformLocation(floor, "uCount"), ParticleCount);
        Gl.Uniform(Gl.UniformLocation(floor, "uFloorY"), FloorY + FloorMargin);
        floorFriction = Gl.UniformLocation(floor, "uFriction");
        Gl.UseProgram(build);
        Gl.Uniform(Gl.UniformLocation(build, "uSide"), Side);

        BindStorage();
        BuildMesh(); // normals exist before the first aerodynamic prediction
    }

    static int Index(int i, int j) => j * Side + i;

    Vector3 Position(int i, int j)
    {
        int k = Index(i, j) * 4;
        return new(initialPositions[k], initialPositions[k + 1], initialPositions[k + 2]);
    }

    /// <summary>Returns the banner to its flat start; buffers are reused.</summary>
    public void Reset()
    {
        Gl.BindBuffer(Gl.ShaderStorageBuffer, positions);
        Gl.BufferData<float>(Gl.ShaderStorageBuffer, initialPositions, Gl.DynamicDraw);
        Gl.BindBuffer(Gl.ShaderStorageBuffer, previous);
        Gl.BufferData<float>(Gl.ShaderStorageBuffer, initialPositions, Gl.DynamicDraw);
        BindStorage();
        BuildMesh();
    }

    /// <summary>One 60 Hz tick: four substeps of predict, clear, twelve colours × four passes, floor.</summary>
    public void Step(float time, SimulationSettings settings)
    {
        BindStorage();
        Material material = settings.Material;
        Gl.UseProgram(predict);
        Gl.Uniform(predictWindScale, settings.WindScale);
        Gl.Uniform(predictWindOn, settings.WindOn ? 1 : 0);
        Gl.Uniform(predictAero, settings.Aerodynamic ? 1 : 0);
        Gl.UseProgram(floor);
        Gl.Uniform(floorFriction, settings.Friction);

        for (int s = 0; s < SubSteps; s++)
        {
            Gl.UseProgram(predict);
            Gl.Uniform(predictTime, time + s * Dt);
            Dispatch(ParticleCount);

            Gl.UseProgram(clear);
            Dispatch(ConstraintCount);

            Gl.UseProgram(solve);
            for (int pass = 0; pass < Iterations; pass++)
                for (int c = 0; c < Colours; c++)
                {
                    if (colourCount[c] == 0)
                        continue;
                    Gl.Uniform(solveOffset, colourOffset[c]);
                    Gl.Uniform(solveCount, colourCount[c]);
                    Gl.Uniform(solveCompliance, c < 4 ? material.Stretch : c < 8 ? material.Shear : material.Bend);
                    Dispatch(colourCount[c]);
                }

            Gl.UseProgram(floor);
            Dispatch(ParticleCount);
        }
        BuildMesh();
    }

    public void Draw()
    {
        Gl.BindVertexArray(vao);
        Gl.glDrawElements(Gl.Triangles, indexCount, Gl.UnsignedInt, 0);
    }

    public void Dispose()
    {
        foreach (uint program in (ReadOnlySpan<uint>)[predict, clear, solve, floor, build])
            Gl.DeleteProgram(program);
        foreach (uint buffer in (ReadOnlySpan<uint>)[positions, previous, lambdas, constraints, vertices, indexBuffer])
            Gl.DeleteBuffer(buffer);
        Gl.DeleteVertexArray(vao);
    }

    void BindStorage()
    {
        Gl.BindBufferBase(Gl.ShaderStorageBuffer, 0, positions);
        Gl.BindBufferBase(Gl.ShaderStorageBuffer, 1, previous);
        Gl.BindBufferBase(Gl.ShaderStorageBuffer, 2, lambdas);
        Gl.BindBufferBase(Gl.ShaderStorageBuffer, 3, constraints);
        Gl.BindBufferBase(Gl.ShaderStorageBuffer, 4, vertices);
    }

    /// <summary>Writes positions, central-difference normals and uvs into the vertex buffer.</summary>
    void BuildMesh()
    {
        Gl.UseProgram(build);
        Gl.DispatchCompute(Groups(ParticleCount));
        Gl.MemoryBarrier(Gl.VertexAttribArrayBarrierBit | Gl.ShaderStorageBarrierBit);
    }

    static void Dispatch(int invocations)
    {
        Gl.DispatchCompute(Groups(invocations));
        Gl.MemoryBarrier(Gl.ShaderStorageBarrierBit);
    }

    static uint Groups(int invocations) => (uint)((invocations + LocalSize - 1) / LocalSize);

    static uint Storage<T>(ReadOnlySpan<T> data) where T : unmanaged
    {
        uint buffer = Gl.GenBuffer();
        Gl.BindBuffer(Gl.ShaderStorageBuffer, buffer);
        Gl.BufferData(Gl.ShaderStorageBuffer, data, Gl.DynamicDraw);
        return buffer;
    }

    static uint Storage(int bytes)
    {
        uint buffer = Gl.GenBuffer();
        Gl.BindBuffer(Gl.ShaderStorageBuffer, buffer);
        Gl.BufferData(Gl.ShaderStorageBuffer, bytes, Gl.DynamicDraw);
        return buffer;
    }

    const string Prelude = """
        #version 430
        layout(local_size_x = 256) in;
        layout(std430, binding = 0) buffer Pos { vec4 pos[]; };
        layout(std430, binding = 1) buffer Prev { vec4 prev[]; };
        layout(std430, binding = 2) buffer Lam { float lam[]; };
        layout(std430, binding = 4) buffer Vtx { float vtx[]; };
        """;

    /// <summary>Verlet prediction with gravity and wind; the normal comes from the last mesh build (one substep stale).</summary>
    const string PredictSource = Prelude + "\n" + """
        uniform int uCount, uWindOn, uAero;
        uniform float uDt, uTime, uDamp, uGravity, uWindScale;
        uniform vec3 uWindDir;
        uniform float uBaseBreeze, uCurlStrength, uNoiseFrequency, uScrollSpeed, uAeroCoeff, uAeroMaxRel;
        """ + "\n" + Wind.Glsl + "\n" + """
        void main() {
            uint g = gl_GlobalInvocationID.x;
            if (g >= uint(uCount)) return;
            vec4 P = pos[g];
            if (P.w == 0.0) return; // pinned
            vec3 cur = P.xyz, vel = cur - prev[g].xyz;
            vec3 acc = vec3(0.0, -uGravity, 0.0);
            if (uAero != 0) {
                vec3 n = vec3(vtx[g * 8u + 3u], vtx[g * 8u + 4u], vtx[g * 8u + 5u]);
                vec3 vrel = windField(cur) - vel / uDt;
                float vr = length(vrel);
                if (vr > uAeroMaxRel) vrel *= uAeroMaxRel / vr;
                float f = dot(n, vrel);
                acc += n * (uAeroCoeff * f * abs(f));
            } else {
                acc += windField(cur);
            }
            pos[g] = vec4(cur + vel * uDamp + acc * (uDt * uDt), P.w);
            prev[g] = vec4(cur, 0.0);
        }
        """;

    const string ClearSource = Prelude + "\n" + """
        uniform int uCount;
        void main() { uint g = gl_GlobalInvocationID.x; if (g < uint(uCount)) lam[g] = 0.0; }
        """;

    /// <summary>One colour of XPBD distance constraints; see ClothSim.Step for the update.</summary>
    const string SolveSource = Prelude + "\n" + """
        struct Con { ivec2 ab; float rest; float pad; };
        layout(std430, binding = 3) buffer Cons { Con cons[]; };
        uniform int uOffset, uColorCount;
        uniform float uDt, uCompliance;
        void main() {
            uint t = gl_GlobalInvocationID.x;
            if (t >= uint(uColorCount)) return;
            int c = uOffset + int(t);
            Con con = cons[c];
            vec4 PA = pos[con.ab.x], PB = pos[con.ab.y];
            float wa = PA.w, wb = PB.w, wsum = wa + wb;
            if (wsum == 0.0) return;
            vec3 d = PA.xyz - PB.xyz;
            float len = length(d);
            if (len < 1e-6) return;
            float alpha = uCompliance / (uDt * uDt);
            float dl = (-(len - con.rest) - alpha * lam[c]) / (wsum + alpha);
            lam[c] += dl;
            vec3 corr = d * (dl / len);
            pos[con.ab.x] = vec4(PA.xyz + wa * corr, PA.w);
            pos[con.ab.y] = vec4(PB.xyz - wb * corr, PB.w);
        }
        """;

    /// <summary>Floor contact with Verlet friction, as in ClothSim.CollideFloor.</summary>
    const string FloorSource = Prelude + "\n" + """
        uniform int uCount;
        uniform float uFloorY, uFriction;
        void main() {
            uint g = gl_GlobalInvocationID.x;
            if (g >= uint(uCount)) return;
            vec4 P = pos[g];
            if (P.w == 0.0 || P.y >= uFloorY) return;
            pos[g] = vec4(P.x, uFloorY, P.z, P.w);
            vec3 v = pos[g].xyz - prev[g].xyz;
            prev[g].xz += v.xz * uFriction;
        }
        """;

    const string BuildSource = Prelude + "\n" + """
        uniform int uSide;
        void main() {
            uint g = gl_GlobalInvocationID.x;
            int count = uSide * uSide;
            if (g >= uint(count)) return;
            int i = int(g) % uSide, j = int(g) / uSide;
            int il = max(i - 1, 0), ir = min(i + 1, uSide - 1), jl = max(j - 1, 0), jr = min(j + 1, uSide - 1);
            vec3 dx = pos[j * uSide + ir].xyz - pos[j * uSide + il].xyz;
            vec3 dy = pos[jr * uSide + i].xyz - pos[jl * uSide + i].xyz;
            vec3 n = cross(dy, dx);
            float l = length(n);
            n = l > 1e-6 ? n / l : vec3(0.0, 0.0, 1.0);
            vec3 p = pos[g].xyz;
            int o = int(g) * 8;
            vtx[o] = p.x; vtx[o + 1] = p.y; vtx[o + 2] = p.z;
            vtx[o + 3] = n.x; vtx[o + 4] = n.y; vtx[o + 5] = n.z;
            vtx[o + 6] = float(i) / float(uSide - 1); vtx[o + 7] = float(j) / float(uSide - 1);
        }
        """;
}
