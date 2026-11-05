using System.Numerics;
using System.Runtime.InteropServices;

namespace Cloth.Simulation;

internal enum Obstacle { None, Sphere, Crate }

/// <summary>
/// The CPU cloth: a 64 × 64 grid of Verlet particles held by structural, shear and bending-distance
/// constraints solved with XPBD, with unilateral pin tethers, particle self-contact, floor and
/// obstacle contact with friction, tearing, aerodynamic wind coupling and mouse grabbing.
/// </summary>
internal sealed class ClothSim
{
    public const int N = 64;                        // particles per side
    public const int ParticleCount = N * N;
    public const float Width = 2f;                  // sheet size, world units
    public const float Spacing = Width / (N - 1);
    public const int SubSteps = 2;
    public const float Dt = 1f / 120f;              // SubSteps × Dt = one 60 Hz tick
    public const int Iterations = 12;               // constraint relaxation passes per substep
    public const float FloorY = -1.6f;
    public const float SphereRadius = 0.55f;        // sits on the floor, with room for a skirt
    public static readonly Vector3 SphereCenter = new(0f, FloorY + SphereRadius, 0f);
    public static readonly Vector3 CrateCenter = new(0f, FloorY + 0.45f, 0f), CrateHalf = new(0.5f, 0.45f, 0.5f);

    const float Gravity = 9.8f;
    const float Damping = 0.99f;                    // Verlet velocity damping per substep
    const float ContactMargin = 0.01f;              // rest a hair off surfaces: no z-fighting
    const float ContactRadius = 0.38f * Spacing;    // self-contact particle radius (< rest spacing)
    const float TearFactor = 4f;                    // a constraint snaps past Rest × TearFactor (only a hard yank)
    const float AeroCoefficient = 0.14f;            // normal-pressure coefficient per unit mass
    const float AeroMaxRelative = 30f;              // clamp |v_rel| so a mouse yank cannot explode the sheet
    const float TetherSlack = 1.025f, ElasticTetherSlack = 1.25f;

    enum ConstraintType : byte { Stretch, Shear, Bend }

    struct Constraint
    {
        public int A, B;
        public float Rest;
        public ConstraintType Type;
    }

    readonly SimulationSettings settings;
    readonly Vector3[] positions = new Vector3[ParticleCount];
    readonly Vector3[] previous = new Vector3[ParticleCount];
    readonly Vector3[] pinPositions = new Vector3[ParticleCount];
    readonly bool[] pinned = new bool[ParticleCount];
    readonly float[] inverseMass = new float[ParticleCount]; // 0 while pinned, else 1
    // One list per constraint type, so a solver pass runs each list with one compliance.
    readonly List<Constraint>[] constraints = [new(ParticleCount * 2), new(ParticleCount * 2), new(ParticleCount * 2)];
    readonly float[][] lambda = [new float[ParticleCount * 2], new float[ParticleCount * 2], new float[ParticleCount * 2]];
    readonly bool[] horizontalAlive = new bool[(N - 1) * N];  // edge (i,j)-(i+1,j)
    readonly bool[] verticalAlive = new bool[N * (N - 1)];    // edge (i,j)-(i,j+1)
    readonly Vector3[] normals = new Vector3[ParticleCount];
    bool normalsValid;
    readonly SpatialHash contacts = new(ParticleCount);
    readonly int[] tetherPin = new int[ParticleCount];
    readonly float[] tetherLength = new float[ParticleCount];
    bool tethersDirty = true, tethersValid;
    int grabbed = -1;
    bool grabbedWasPinned;
    Vector3 grabbedPin;

    /// <summary>Interleaved position, normal and uv per particle for rendering.</summary>
    public readonly float[] Vertices = new float[ParticleCount * 8];
    readonly List<uint> indices = new((N - 1) * (N - 1) * 6);
    bool indicesDirty = true;

    public Obstacle Obstacle { get; set; }
    public ReadOnlySpan<Vector3> Positions => positions;
    public ReadOnlySpan<Vector3> PinPositions => pinPositions;
    public ReadOnlySpan<bool> Pinned => pinned;
    public ReadOnlySpan<uint> Indices => CollectionsMarshal.AsSpan(indices);
    public int Grabbed => grabbed;

    public ClothSim(SimulationSettings settings)
    {
        this.settings = settings;
        Reset((i, j) => new Vector3((i / (float)(N - 1) - 0.5f) * Width, 1f - j / (float)(N - 1) * Width, 0.7f));
    }

    public static int Index(int i, int j) => j * N + i;

    /// <summary>Lays out an intact sheet at rest, with no pins; rest lengths come from the layout.</summary>
    public void Reset(Func<int, int, Vector3> layout)
    {
        ReleaseGrab();
        for (int j = 0; j < N; j++)
            for (int i = 0; i < N; i++)
            {
                int k = Index(i, j);
                positions[k] = previous[k] = layout(i, j) + Jitter(i, j);
                SetPinned(k, false);
            }
        Array.Fill(horizontalAlive, true);
        Array.Fill(verticalAlive, true);
        foreach (List<Constraint> list in constraints)
            list.Clear();
        for (int j = 0; j < N; j++)
            for (int i = 0; i < N; i++)
            {
                AddConstraint(i, j, i + 1, j, ConstraintType.Stretch);
                AddConstraint(i, j, i, j + 1, ConstraintType.Stretch);
                AddConstraint(i, j, i + 1, j + 1, ConstraintType.Shear);
                AddConstraint(i + 1, j, i, j + 1, ConstraintType.Shear);
                AddConstraint(i, j, i + 2, j, ConstraintType.Bend);
                AddConstraint(i, j, i, j + 2, ConstraintType.Bend);
            }
        Invalidate();
        indicesDirty = true;
    }

    /// <summary>Moves particles without changing rest lengths, to pre-stress the sheet (pleats).</summary>
    public void Displace(Func<int, int, Vector3, Vector3> map)
    {
        for (int j = 0; j < N; j++)
            for (int i = 0; i < N; i++)
            {
                int k = Index(i, j);
                positions[k] = previous[k] = map(i, j, positions[k]);
                if (pinned[k])
                    pinPositions[k] = positions[k];
            }
        Invalidate();
    }

    public void Pin(int i, int j)
    {
        int k = Index(i, j);
        SetPinned(k, true);
        pinPositions[k] = positions[k];
        tethersDirty = true;
    }

    public void TogglePin(int i, int j)
    {
        if (pinned[Index(i, j)])
        {
            SetPinned(Index(i, j), false);
            tethersDirty = true;
        }
        else
        {
            Pin(i, j);
        }
    }

    void SetPinned(int k, bool value)
    {
        pinned[k] = value;
        inverseMass[k] = value ? 0f : 1f;
    }

    // Grabbing -------------------------------------------------------------------------------

    /// <summary>Temporarily pins the particle to the cursor; the previous pin state is restored on release.</summary>
    public void BeginGrab(int index)
    {
        ReleaseGrab();
        grabbed = index;
        grabbedWasPinned = pinned[index];
        grabbedPin = pinPositions[index];
        SetPinned(index, true);
        pinPositions[index] = positions[index];
    }

    public void MoveGrab(Vector3 target)
    {
        if (grabbed < 0)
            return;
        positions[grabbed] = pinPositions[grabbed] = target;
        normalsValid = false;
    }

    public void ReleaseGrab()
    {
        if (grabbed < 0)
            return;
        SetPinned(grabbed, grabbedWasPinned);
        if (grabbedWasPinned)
            pinPositions[grabbed] = grabbedPin;
        previous[grabbed] = positions[grabbed]; // released at rest
        grabbed = -1;
    }

    // Simulation -----------------------------------------------------------------------------

    /// <summary>One 1/120 s substep: integrate, relax constraints, contacts, tearing, pins.</summary>
    public void Step(float time)
    {
        if (tethersDirty)
            BuildTethers();
        bool aerodynamic = settings.Aerodynamic;
        if (aerodynamic)
            EnsureNormals();
        Integrate(time, aerodynamic);

        // XPBD: the Lagrange multipliers are reset once per substep and accumulate across the passes:
        //   Δλ = (−C − α̃ λ) / (w_a + w_b + α̃),   α̃ = compliance / dt².
        // Compliance 0 is ordinary rigid PBD; larger compliance softens the response and makes it
        // far less sensitive to the iteration count.
        Material material = settings.Material;
        ReadOnlySpan<float> alpha = [material.Stretch / (Dt * Dt), material.Shear / (Dt * Dt), material.Bend / (Dt * Dt)];
        for (int type = 0; type < 3; type++)
            Array.Clear(lambda[type], 0, constraints[type].Count);
        bool tethers = !settings.Tearing && tethersValid;
        // The contact friction is spread over the passes so the full amount is applied once per substep.
        float passFriction = 1f - MathF.Pow(1f - settings.Friction, 1f / (Iterations + 1));

        for (int pass = 0; pass < Iterations; pass++)
        {
            for (int type = 0; type < 3; type++)
                Relax(CollectionsMarshal.AsSpan(constraints[type]), lambda[type], alpha[type]);
            if (tethers)
                SolveTethers(material.Elastic);
            Collide(passFriction);
        }

        if (settings.Tearing)
            Tear();
        if (settings.SelfContact)
            SelfCollide();
        Collide(passFriction);

        for (int k = 0; k < ParticleCount; k++)
            if (pinned[k])
                positions[k] = previous[k] = pinPositions[k];
        normalsValid = false;
    }

    /// <summary>One relaxation pass over constraints of one type.</summary>
    void Relax(ReadOnlySpan<Constraint> cons, float[] multipliers, float alpha)
    {
        for (int c = 0; c < cons.Length; c++)
        {
            ref readonly Constraint con = ref cons[c];
            float wa = inverseMass[con.A], wb = inverseMass[con.B], wsum = wa + wb;
            if (wsum == 0f)
                continue;
            Vector3 d = positions[con.A] - positions[con.B];
            float length = d.Length();
            if (length < 1e-6f)
                continue;
            float deltaLambda = (-(length - con.Rest) - alpha * multipliers[c]) / (wsum + alpha);
            multipliers[c] += deltaLambda;
            Vector3 correction = d * (deltaLambda / length);
            positions[con.A] += wa * correction;
            positions[con.B] -= wb * correction;
        }
    }

    /// <summary>
    /// Verlet integration under gravity and wind. Direct mode applies the field as an acceleration;
    /// aerodynamic mode treats it as air velocity and applies a quadratic normal-pressure force
    /// from the relative flow, a = k (n·v_rel)|n·v_rel| n, which vanishes edge-on and reverses
    /// with the facing side (a flag snaps and flutters) and doubles as air drag.
    /// </summary>
    void Integrate(float time, bool aerodynamic)
    {
        var gravity = new Vector3(0f, -Gravity, 0f);
        bool wind = settings.WindOn;
        float windScale = settings.WindScale;
        for (int k = 0; k < ParticleCount; k++)
        {
            if (pinned[k])
                continue;
            Vector3 current = positions[k];
            Vector3 acceleration = gravity;
            Vector3 field = wind ? Wind.Field(current, time, windScale) : Vector3.Zero;
            if (aerodynamic)
            {
                Vector3 relative = field - (current - previous[k]) / Dt;
                float speed2 = relative.LengthSquared();
                if (speed2 > AeroMaxRelative * AeroMaxRelative)
                    relative *= AeroMaxRelative / MathF.Sqrt(speed2);
                float flow = Vector3.Dot(normals[k], relative);
                acceleration += normals[k] * (AeroCoefficient * flow * MathF.Abs(flow));
            }
            else
            {
                acceleration += field;
            }
            positions[k] = current + (current - previous[k]) * Damping + acceleration * (Dt * Dt);
            previous[k] = current;
        }
    }

    void Collide(float friction)
    {
        switch (Obstacle)
        {
            case Obstacle.Sphere:
                CollideSphere(friction);
                break;
            case Obstacle.Crate:
                CollideCrate(friction);
                break;
        }
        CollideFloor(friction);
    }

    /// <summary>
    /// Projects the particle out of the surface and removes part of the tangential velocity so the
    /// sheet grips instead of sliding off. Verlet velocity is Positions − Previous, so friction
    /// moves Previous toward Positions along the tangent.
    /// </summary>
    void Contact(int k, Vector3 target, Vector3 normal, float friction)
    {
        positions[k] = target;
        Vector3 velocity = target - previous[k];
        Vector3 tangential = velocity - Vector3.Dot(velocity, normal) * normal;
        previous[k] += tangential * friction;
    }

    void CollideSphere(float friction)
    {
        float radius = SphereRadius + ContactMargin;
        for (int k = 0; k < ParticleCount; k++)
        {
            if (pinned[k])
                continue;
            Vector3 d = positions[k] - SphereCenter;
            float distance = d.Length();
            if (distance >= radius || distance < 1e-6f)
                continue;
            Vector3 normal = d / distance;
            Contact(k, SphereCenter + normal * radius, normal, friction);
        }
    }

    /// <summary>A contact skin one grid cell thick keeps triangles between nodes off the crate's edges.</summary>
    void CollideCrate(float friction)
    {
        Vector3 half = CrateHalf + new Vector3(Spacing);
        for (int k = 0; k < ParticleCount; k++)
        {
            if (pinned[k])
                continue;
            Vector3 q = positions[k] - CrateCenter, depth = half - Vector3.Abs(q);
            if (depth.X <= 0f || depth.Y <= 0f || depth.Z <= 0f)
                continue;
            Vector3 normal; // push out through the nearest face
            if (depth.X < depth.Y && depth.X < depth.Z)
                normal = new(q.X < 0f ? -1f : 1f, 0f, 0f);
            else if (depth.Y < depth.Z)
                normal = new(0f, q.Y < 0f ? -1f : 1f, 0f);
            else
                normal = new(0f, 0f, q.Z < 0f ? -1f : 1f);
            Contact(k, positions[k] + normal * Vector3.Dot(depth, Vector3.Abs(normal)), normal, friction);
        }
    }

    void CollideFloor(float friction)
    {
        float floor = FloorY + ContactMargin;
        for (int k = 0; k < ParticleCount; k++)
        {
            if (pinned[k] || positions[k].Y >= floor)
                continue;
            Contact(k, positions[k] with { Y = floor }, Vector3.UnitY, friction);
        }
    }

    /// <summary>Particles closer than twice the contact radius are pushed apart, so folds do not pass through each other.</summary>
    void SelfCollide()
    {
        float minimum = 2f * ContactRadius;
        contacts.Build(positions, minimum);
        for (int k = 0; k < ParticleCount; k++)
        {
            Vector3 p = positions[k];
            var neighbours = contacts.Neighbours(p);
            while (neighbours.MoveNext())
            {
                int m = neighbours.Current;
                if (neighbours.SameCell && m <= k)
                    continue; // pairs within one cell are visited from the lower index
                Vector3 d = positions[m] - p;
                float distance = d.Length();
                if (distance >= minimum || distance < 1e-6f)
                    continue;
                float wa = pinned[k] ? 0f : 1f, wb = pinned[m] ? 0f : 1f, wsum = wa + wb;
                if (wsum == 0f)
                    continue;
                Vector3 correction = d * ((minimum - distance) / distance / wsum);
                p -= correction * wa;
                positions[m] += correction * wb;
            }
            positions[k] = p;
        }
    }

    // Tethers --------------------------------------------------------------------------------

    /// <summary>
    /// Unilateral distance limits to the nearest permanent pin help a small iteration budget carry
    /// the sheet's weight without visible stretch near the attachments. Folds stay free because only
    /// extension is limited. Never rebuilt across a tear: torn topology is not stitched back.
    /// </summary>
    void BuildTethers()
    {
        tethersDirty = false;
        tethersValid = !horizontalAlive.AsSpan().Contains(false) && !verticalAlive.AsSpan().Contains(false);
        for (int k = 0; k < ParticleCount; k++)
        {
            int nearest = -1;
            float nearest2 = float.MaxValue;
            for (int pin = 0; pin < ParticleCount; pin++)
            {
                if (!pinned[pin])
                    continue;
                float distance2 = Vector3.DistanceSquared(positions[k], positions[pin]);
                if (distance2 < nearest2)
                {
                    nearest2 = distance2;
                    nearest = pin;
                }
            }
            tetherPin[k] = nearest;
            tetherLength[k] = nearest < 0 ? 0f : MathF.Sqrt(nearest2);
        }
    }

    void SolveTethers(bool elastic)
    {
        float slack = elastic ? ElasticTetherSlack : TetherSlack;
        for (int k = 0; k < ParticleCount; k++)
        {
            int pin = tetherPin[k];
            if (pinned[k] || pin < 0 || !pinned[pin])
                continue;
            Vector3 d = positions[k] - positions[pin];
            float length = d.Length(), limit = tetherLength[k] * slack;
            if (length > limit)
                positions[k] = positions[pin] + d * (limit / length);
        }
    }

    // Tearing --------------------------------------------------------------------------------

    /// <summary>
    /// Snaps constraints stretched past Rest × TearFactor. A snapped structural edge marks the
    /// adjacent quads dead, so the mesh opens a real hole; shear and bend constraints just vanish.
    /// </summary>
    void Tear()
    {
        foreach (List<Constraint> list in constraints)
            for (int c = list.Count - 1; c >= 0; c--)
            {
                Constraint con = list[c];
                float limit = con.Rest * TearFactor;
                if (Vector3.DistanceSquared(positions[con.A], positions[con.B]) <= limit * limit)
                    continue;
                if (con.Type == ConstraintType.Stretch)
                    KillEdge(con.A, con.B);
                list[c] = list[^1]; // order is irrelevant to the solver
                list.RemoveAt(list.Count - 1);
                tethersValid = false;
            }
    }

    void KillEdge(int a, int b)
    {
        int ai = a % N, aj = a / N, bi = b % N, bj = b / N;
        if (aj == bj)
            horizontalAlive[HorizontalEdge(Math.Min(ai, bi), aj)] = false;
        else
            verticalAlive[VerticalEdge(ai, Math.Min(aj, bj))] = false;
        indicesDirty = true;
    }

    static int HorizontalEdge(int i, int j) => i + j * (N - 1);
    static int VerticalEdge(int i, int j) => i + j * N;

    bool QuadAlive(int i, int j) =>
        horizontalAlive[HorizontalEdge(i, j)] && horizontalAlive[HorizontalEdge(i, j + 1)] &&
        verticalAlive[VerticalEdge(i, j)] && verticalAlive[VerticalEdge(i + 1, j)];

    // Mesh -----------------------------------------------------------------------------------

    /// <summary>Fills <see cref="Vertices"/>; returns true when <see cref="Indices"/> changed (a tear).</summary>
    public bool BuildMesh()
    {
        EnsureNormals();
        for (int j = 0; j < N; j++)
            for (int i = 0; i < N; i++)
            {
                int k = Index(i, j), o = k * 8;
                Vector3 p = positions[k], n = normals[k];
                Vertices[o] = p.X;
                Vertices[o + 1] = p.Y;
                Vertices[o + 2] = p.Z;
                Vertices[o + 3] = n.X;
                Vertices[o + 4] = n.Y;
                Vertices[o + 5] = n.Z;
                Vertices[o + 6] = i / (float)(N - 1);
                Vertices[o + 7] = j / (float)(N - 1);
            }
        if (!indicesDirty)
            return false;
        indicesDirty = false;
        indices.Clear();
        for (int j = 0; j < N - 1; j++)
            for (int i = 0; i < N - 1; i++)
            {
                if (!QuadAlive(i, j))
                    continue;
                uint a = (uint)Index(i, j), b = (uint)Index(i + 1, j), c = (uint)Index(i, j + 1), d = (uint)Index(i + 1, j + 1);
                indices.Add(a);
                indices.Add(b);
                indices.Add(c);
                indices.Add(b);
                indices.Add(d);
                indices.Add(c);
            }
        return true;
    }

    /// <summary>Largest structural-edge extension relative to its rest length.</summary>
    public float MaxStretch()
    {
        float max = 0f;
        foreach (ref readonly Constraint con in CollectionsMarshal.AsSpan(constraints[(int)ConstraintType.Stretch]))
            max = MathF.Max(max, Vector3.Distance(positions[con.A], positions[con.B]) / con.Rest - 1f);
        return max;
    }

    /// <summary>Area-weighted normals over surviving triangles, so holes do not smear across a tear.</summary>
    void EnsureNormals()
    {
        if (normalsValid)
            return;
        normalsValid = true;
        Array.Clear(normals);
        for (int j = 0; j < N - 1; j++)
            for (int i = 0; i < N - 1; i++)
            {
                if (!QuadAlive(i, j))
                    continue;
                int a = Index(i, j), b = Index(i + 1, j), c = Index(i, j + 1), d = Index(i + 1, j + 1);
                AddFace(a, b, c);
                AddFace(b, d, c);
            }
        for (int k = 0; k < ParticleCount; k++)
        {
            float length = normals[k].Length();
            normals[k] = length > 1e-8f ? normals[k] / length : Vector3.UnitZ;
        }
    }

    void AddFace(int a, int b, int c)
    {
        Vector3 n = Vector3.Cross(positions[c] - positions[a], positions[b] - positions[a]);
        normals[a] += n;
        normals[b] += n;
        normals[c] += n;
    }

    void AddConstraint(int ai, int aj, int bi, int bj, ConstraintType type)
    {
        if (ai >= N || aj >= N || bi >= N || bj >= N)
            return; // both endpoints must exist: no wrapping across rows
        int a = Index(ai, aj), b = Index(bi, bj);
        constraints[(int)type].Add(new Constraint { A = a, B = b, Rest = Vector3.Distance(positions[a], positions[b]), Type = type });
    }

    void Invalidate()
    {
        normalsValid = false;
        tethersDirty = true;
    }

    /// <summary>
    /// A deterministic ~0.3 mm offset that breaks the mirror symmetry of the centred scenes; without
    /// it a centred sheet on a centred sphere folds into an unnatural mirror crease.
    /// </summary>
    static Vector3 Jitter(int i, int j) => new(
        Wind.Hash(i + 1, j + 7, 101) * 3e-4f,
        Wind.Hash(i + 3, j + 11, 211) * 3e-4f,
        Wind.Hash(i + 5, j + 13, 307) * 3e-4f);
}
