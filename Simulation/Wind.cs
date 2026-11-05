using System.Numerics;

namespace Cloth.Simulation;

/// <summary>
/// Curl-noise wind: a steady breeze plus the curl of a value-noise vector potential, modulated by a
/// slow gust. The curl is divergence-free, so the eddies read as moving air rather than sources and
/// sinks; it comes from the analytic gradient of the noise, so one sample costs 24 lattice hashes.
/// The GPU banner evaluates the same field in GLSL (<see cref="Glsl"/>).
/// </summary>
internal static class Wind
{
    public static readonly Vector3 Direction = Vector3.Normalize(new Vector3(1f, 0.05f, 0.35f));
    public const float NoiseFrequency = 1.1f;  // spatial frequency of the eddies
    public const float ScrollSpeed = 0.6f;     // how fast the field advects downwind
    public const float BaseBreeze = 5.0f;      // steady push along Direction (acceleration)
    public const float CurlStrength = 7.0f;    // strength of the swirling turbulence

    /// <summary>Wind acceleration (direct mode) or air velocity (aerodynamic mode) at a point.</summary>
    public static Vector3 Field(Vector3 position, float time, float scale)
    {
        float gust = 0.55f + 0.45f * MathF.Sin(time * 0.7f) * MathF.Sin(time * 0.23f + 1.3f);
        Vector3 sample = position * NoiseFrequency + Direction * (time * ScrollSpeed);
        return (Direction * BaseBreeze + Curl(sample) * CurlStrength) * (gust * scale);
    }

    static readonly Vector3 PotentialOffset2 = new(31.416f, 17.073f, 47.853f);
    static readonly Vector3 PotentialOffset3 = new(-19.34f, 83.155f, -5.926f);

    /// <summary>∇×ψ from the analytic gradients of the three noise channels (24 lattice hashes per sample).</summary>
    static Vector3 Curl(Vector3 s)
    {
        ValueNoise(s, out Vector3 gx);                    // ∇ψx
        ValueNoise(s + PotentialOffset2, out Vector3 gy); // ∇ψy
        ValueNoise(s + PotentialOffset3, out Vector3 gz); // ∇ψz
        return new Vector3(gz.Y - gy.Z, gx.Z - gz.X, gy.X - gx.Y);
    }

    /// <summary>Smooth 3D value noise: hashed lattice corners, trilinear blend with a quintic fade, and its gradient.</summary>
    static float ValueNoise(Vector3 p, out Vector3 gradient)
    {
        int xi = (int)MathF.Floor(p.X), yi = (int)MathF.Floor(p.Y), zi = (int)MathF.Floor(p.Z);
        float xf = p.X - xi, yf = p.Y - yi, zf = p.Z - zi;
        float u = Fade(xf), v = Fade(yf), w = Fade(zf);
        float c000 = Hash(xi, yi, zi), c100 = Hash(xi + 1, yi, zi), c010 = Hash(xi, yi + 1, zi), c110 = Hash(xi + 1, yi + 1, zi);
        float c001 = Hash(xi, yi, zi + 1), c101 = Hash(xi + 1, yi, zi + 1), c011 = Hash(xi, yi + 1, zi + 1), c111 = Hash(xi + 1, yi + 1, zi + 1);
        float x00 = float.Lerp(c000, c100, u), x10 = float.Lerp(c010, c110, u);
        float x01 = float.Lerp(c001, c101, u), x11 = float.Lerp(c011, c111, u);
        float y0 = float.Lerp(x00, x10, v), y1 = float.Lerp(x01, x11, v);
        gradient = new Vector3(
            float.Lerp(float.Lerp(c100 - c000, c110 - c010, v), float.Lerp(c101 - c001, c111 - c011, v), w) * FadeSlope(xf),
            float.Lerp(x10 - x00, x11 - x01, w) * FadeSlope(yf),
            (y1 - y0) * FadeSlope(zf));
        return float.Lerp(y0, y1, w);
    }

    static float Fade(float t) => t * t * t * (t * (t * 6f - 15f) + 10f);
    static float FadeSlope(float t) => 30f * t * t * (t * (t - 2f) + 1f);

    /// <summary>Deterministic lattice hash in [-1, 1]; shared with <see cref="ClothSim"/> for the layout jitter.</summary>
    public static float Hash(int x, int y, int z)
    {
        unchecked
        {
            int h = x * 374761393 + y * 668265263 + z * 1442695040;
            h = (h ^ (h >> 13)) * 1274126177;
            h ^= h >> 16;
            return (h & 0xFFFF) / 32767.5f - 1f;
        }
    }

    /// <summary>The same noise, potential and curl in GLSL; the caller supplies the uniforms.</summary>
    public const string Glsl = """
        float fade(float t) { return t * t * t * (t * (t * 6.0 - 15.0) + 10.0); }
        float fadeSlope(float t) { return 30.0 * t * t * (t * (t - 2.0) + 1.0); }
        float hash3(ivec3 p) {
            int h = p.x * 374761393 + p.y * 668265263 + p.z * 1442695040;
            h = (h ^ (h >> 13)) * 1274126177;
            h ^= h >> 16;
            return float(h & 0xFFFF) / 32767.5 - 1.0;
        }
        // Value noise with its analytic gradient, matching Wind.ValueNoise.
        vec3 noiseGradient(vec3 P) {
            ivec3 i = ivec3(floor(P)); vec3 f = P - vec3(i);
            float u = fade(f.x), v = fade(f.y), w = fade(f.z);
            float c000 = hash3(i), c100 = hash3(i + ivec3(1, 0, 0)), c010 = hash3(i + ivec3(0, 1, 0)), c110 = hash3(i + ivec3(1, 1, 0));
            float c001 = hash3(i + ivec3(0, 0, 1)), c101 = hash3(i + ivec3(1, 0, 1)), c011 = hash3(i + ivec3(0, 1, 1)), c111 = hash3(i + ivec3(1, 1, 1));
            float x00 = mix(c000, c100, u), x10 = mix(c010, c110, u), x01 = mix(c001, c101, u), x11 = mix(c011, c111, u);
            float y0 = mix(x00, x10, v), y1 = mix(x01, x11, v);
            return vec3(mix(mix(c100 - c000, c110 - c010, v), mix(c101 - c001, c111 - c011, v), w) * fadeSlope(f.x),
                        mix(x10 - x00, x11 - x01, w) * fadeSlope(f.y),
                        (y1 - y0) * fadeSlope(f.z));
        }
        vec3 curl(vec3 s) {
            vec3 gx = noiseGradient(s), gy = noiseGradient(s + vec3(31.416, 17.073, 47.853)), gz = noiseGradient(s + vec3(-19.34, 83.155, -5.926));
            return vec3(gz.y - gy.z, gx.z - gz.x, gy.x - gx.y);
        }
        vec3 windField(vec3 P) {
            if (uWindOn == 0) return vec3(0.0);
            float gust = 0.55 + 0.45 * sin(uTime * 0.7) * sin(uTime * 0.23 + 1.3);
            vec3 s = P * uNoiseFrequency + uWindDir * (uTime * uScrollSpeed);
            return (uWindDir * uBaseBreeze + curl(s) * uCurlStrength) * (gust * uWindScale);
        }
        """;
}
