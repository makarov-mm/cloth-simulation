using System.Numerics;
using Cloth.Simulation;

namespace Cloth.Studio;

/// <summary>The prop the sheet hangs from.</summary>
internal enum Support { None, Crossbar, Flagpole }

/// <summary>A CPU experiment: how the sheet starts, what it hangs from, and how it is framed.</summary>
internal sealed record Scene(
    string Name,
    string Notice,
    Func<int, int, Vector3> Layout,
    Func<int, int, bool> PinnedAt,
    Support Support,
    Obstacle Obstacle,
    bool WindOn,
    float WindScale,
    CameraPose Camera,
    Func<int, int, Vector3, Vector3>? Displace = null)
{
    const int N = ClothSim.N;
    const float W = ClothSim.Width;

    static float Across(int i) => (i / (float)(N - 1) - 0.5f) * W; // −W/2 .. W/2 along the row
    static Vector3 Hanging(int i, int j) => new(Across(i), 1f - j / (float)(N - 1) * W, 0.7f);
    static Func<int, int, Vector3> Flat(float y) => (i, j) => new Vector3(Across(i), y, Across(j));

    static readonly CameraPose HangingView = new(0.3f, 0.12f, 4.2f, new Vector3(0f, -0.12f, 0.15f));
    static readonly CameraPose FloorView = new(0.63f, 0.46f, 3.1f, new Vector3(0f, -0.8f, 0f));

    public static readonly Scene[] All =
    [
        new("Hanging sheet", "Pull the fabric. Explore its folds.",
            Hanging, (i, j) => j == 0 && (i == 0 || i == N - 1), Support.Crossbar, Obstacle.None, true, 0.42f, HangingView),
        new("Wind flag", "Change the wind. Pull a corner and let go.",
            Hanging, (i, _) => i == 0, Support.Flagpole, Obstacle.None, true, 1.65f, HangingView with { Distance = 4.8f }),
        new("Sphere drape", "Watch the cloth settle around polished metal.",
            Flat(ClothSim.SphereCenter.Y + ClothSim.SphereRadius + 0.45f), (_, _) => false, Support.None, Obstacle.Sphere, false, 0.42f, FloorView),
        new("Wooden crate", "Try silk, then canvas: compare the folds.",
            Flat(0.7f), (_, _) => false, Support.None, Obstacle.Crate, false, 0.42f, FloorView),
        new("Pleated curtain", "Pull the fabric. Explore its folds.",
            Hanging, (i, j) => j == 0 && (i % 8 == 0 || i == N - 1), Support.Crossbar, Obstacle.None, true, 0.18f, HangingView,
            // Compressed across and pleated in depth while the rest lengths stay flat, so it buckles into folds.
            Displace: (i, _, p) => new Vector3(p.X * 0.88f, p.Y, p.Z + 0.05f * MathF.Sin(i / (float)(N - 1) * MathF.PI * 12f))),
        new("Free fall", "Pull the fabric. Explore its folds.",
            Flat(0.7f), (_, _) => false, Support.None, Obstacle.None, false, 0.42f,
            new CameraPose(0.63f, 0.46f, 4.2f, new Vector3(0f, -0.7f, 0.15f))),
    ];

    /// <summary>How the GPU banner is framed.</summary>
    public static readonly CameraPose BannerView = new(0.35f, 0.12f, 5.4f, new Vector3(0f, -0.15f, 0f));

    /// <summary>Applies the scene to the sheet.</summary>
    public void Apply(ClothSim cloth)
    {
        cloth.Reset(Layout);
        if (Displace is not null)
            cloth.Displace(Displace);
        for (int j = 0; j < N; j++)
            for (int i = 0; i < N; i++)
                if (PinnedAt(i, j))
                    cloth.Pin(i, j);
        cloth.Obstacle = Obstacle;
    }
}

/// <summary>Orbit camera parameters: angles in radians, distance from the target.</summary>
internal readonly record struct CameraPose(float Yaw, float Pitch, float Distance, Vector3 Target);
