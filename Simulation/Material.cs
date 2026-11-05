namespace Cloth.Simulation;

/// <summary>
/// XPBD compliance per constraint type (inverse stiffness, world units² per unit force; 0 is rigid).
/// The constraints carry only their type, so switching material swaps three numbers at solve time
/// and needs no rebuild.
/// </summary>
internal sealed record Material(string Name, string Caption, float Stretch, float Shear, float Bend)
{
    public static readonly Material Cotton = new("Cotton", "Gingham cotton", 0f, 2e-5f, 6e-4f);
    public static readonly Material Silk = new("Silk", "Midnight silk", 0f, 6e-5f, 6e-3f);
    public static readonly Material Canvas = new("Canvas", "Natural canvas", 0f, 4e-6f, 8e-6f);
    public static readonly Material Rubber = new("Rubber", "Ocean rubber", 7e-6f, 2e-5f, 2e-3f);

    /// <summary>Panel order; the index doubles as the shader material id.</summary>
    public static readonly Material[] All = [Cotton, Silk, Canvas, Rubber];

    public int Index => Array.IndexOf(All, this);

    /// <summary>Elastic materials get more slack in the long-range pin tethers.</summary>
    public bool Elastic => Stretch > 0f;
}

/// <summary>The physics settings shared by the CPU scenes and the GPU banner.</summary>
internal sealed class SimulationSettings
{
    public Material Material { get; set; } = Material.Cotton;
    public bool WindOn { get; set; } = true;
    public float WindScale { get; set; } = 1f;   // live multiplier of the wind field, 0..2
    public bool Aerodynamic { get; set; } = true; // normal-pressure coupling and air drag; off = direct wind force
    public bool SelfContact { get; set; } = true; // CPU only
    public bool Tearing { get; set; }             // CPU only
    public float Friction { get; set; } = 0.35f;  // tangential velocity removed on contact (0 = ice, 1 = sticky)
}
