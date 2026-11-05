using System.Numerics;
using Cloth.Native;
using Cloth.Simulation;

namespace Cloth.Studio;

/// <summary>Procedural fabric maps (colour in RGB, weave height in alpha) and the lighting shaders.</summary>
internal static class StudioMaterials
{
    const int TextureSize = 512;

    /// <summary>Generates and uploads the map of a material; returns the texture.</summary>
    public static uint UploadTexture(int material)
    {
        uint texture = Gl.GenTexture();
        Gl.glBindTexture(Gl.Texture2D, texture);
        Gl.TexImage2D(Gl.Rgba8, TextureSize, TextureSize, Gl.Rgba, Gl.UnsignedByte, Pixels(material, TextureSize));
        Gl.glTexParameteri(Gl.Texture2D, Gl.TextureMinFilter, (int)Gl.LinearMipmapLinear);
        Gl.glTexParameteri(Gl.Texture2D, Gl.TextureMagFilter, (int)Gl.Linear);
        Gl.glTexParameteri(Gl.Texture2D, Gl.TextureWrapS, (int)Gl.Repeat);
        Gl.glTexParameteri(Gl.Texture2D, Gl.TextureWrapT, (int)Gl.Repeat);
        Gl.GenerateMipmap();
        return texture;
    }

    static byte[] Pixels(int material, int size)
    {
        var data = new byte[size * size * 4];
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float u = (float)x / size, v = (float)y / size;
                float fx = u * 64f, fy = v * 64f;
                bool over = (((int)fx + (int)fy) & 1) == 0; // plain weave: warp over weft on a checkerboard
                float thread = MathF.Sin(MathF.PI * ((over ? fy : fx) % 1f));
                float noise = (Hash(x, y) - 0.5f) * 0.055f;
                float height = 0.2f + 0.65f * thread;
                Vector3 colour;
                switch (material)
                {
                    case 0: // gingham: 8 × 8 check of warp and weft stripes
                        float warp = (int)(u * 8f) & 1, weft = (int)(v * 8f) & 1;
                        colour = Vector3.Lerp(new(0.96f, 0.91f, 0.81f), new(0.70f, 0.035f, 0.07f), (warp + weft) * 0.47f);
                        break;
                    case 1: // satin: long floats along u
                        float satin = 0.5f + 0.5f * MathF.Sin(2f * MathF.PI * (u * 128f + v * 2f));
                        colour = Vector3.Lerp(new(0.08f, 0.19f, 0.38f), new(0.17f, 0.34f, 0.52f), satin * 0.4f);
                        height = 0.45f + satin * 0.16f;
                        break;
                    case 2: // canvas
                        colour = new(0.70f, 0.52f, 0.30f);
                        break;
                    default: // rubber: smooth, no weave
                        colour = new(0.055f, 0.31f, 0.28f);
                        height = 0.5f + noise;
                        thread = 1f;
                        break;
                }
                colour *= 0.83f + 0.17f * thread + noise;
                int k = (y * size + x) * 4;
                data[k] = ToByte(colour.X);
                data[k + 1] = ToByte(colour.Y);
                data[k + 2] = ToByte(colour.Z);
                data[k + 3] = ToByte(height);
            }
        return data;
    }

    static byte ToByte(float value) => (byte)Math.Clamp((int)(value * 255f), 0, 255);

    static float Hash(int x, int y)
    {
        uint h = unchecked((uint)(x * 374761393 + y * 668265263));
        h = (h ^ (h >> 13)) * 1274126177;
        return (h & 65535) / 65535f;
    }

    public const string Vertex = """
        #version 430 core
        layout(location = 0) in vec3 aPos;
        layout(location = 1) in vec3 aNormal;
        layout(location = 2) in vec2 aUV;
        uniform mat4 uMVP, uLightMVP;
        out vec3 vP, vN;
        out vec2 vUV;
        out vec4 vShadow;
        void main() {
            vP = aPos; vN = aNormal; vUV = aUV;
            vShadow = uLightMVP * vec4(aPos, 1.0);
            gl_Position = uMVP * vec4(aPos, 1.0);
        }
        """;

    /// <summary>Shared by the cloth and prop shaders: key light with 5 × 5 PCF shadow, fill, sky ambient, softbox reflection, tone mapping.</summary>
    const string Lighting = """
        #version 430 core
        in vec3 vP, vN;
        in vec2 vUV;
        in vec4 vShadow;
        uniform vec3 uCam;
        uniform sampler2D uShadow;
        uniform float uExposure;
        uniform vec2 uSceneSize;
        out vec4 FragColor;
        const vec3 L = normalize(vec3(3.5, 6.5, 4.5));
        float shadow(vec3 N) {
            vec3 p = vShadow.xyz / vShadow.w * 0.5 + 0.5;
            if (p.z >= 1.0 || p.z <= 0.0 || any(lessThan(p.xy, vec2(0.0))) || any(greaterThan(p.xy, vec2(1.0)))) return 1.0;
            float bias = max(0.00045, 0.0015 * (1.0 - max(dot(N, L), 0.0)));
            vec2 texel = 1.0 / vec2(textureSize(uShadow, 0));
            float sum = 0.0;
            for (int y = -2; y <= 2; y++)
                for (int x = -2; x <= 2; x++)
                    sum += p.z - bias <= texture(uShadow, p.xy + vec2(x, y) * texel * 1.15).r ? 1.0 : 0.0;
            return sum / 25.0;
        }
        vec3 display(vec3 c) {
            c *= uExposure;
            c = (c * (2.51 * c + 0.03)) / (c * (2.43 * c + 0.59) + 0.14);
            return pow(clamp(c, 0.0, 1.0), vec3(1.0 / 2.2));
        }
        vec3 illuminate(vec3 base, vec3 N, vec3 V, float rough, float metal) {
            vec3 H = normalize(L + V);
            float ndl = max(dot(N, L), 0.0);
            vec3 fill = normalize(vec3(-0.8, 0.4, -0.6));
            vec3 ambient = mix(vec3(0.08, 0.075, 0.07), vec3(0.24, 0.31, 0.43), N.y * 0.5 + 0.5);
            vec3 F0 = mix(vec3(0.04), base, metal);
            vec3 F = F0 + (1.0 - F0) * pow(1.0 - max(dot(V, H), 0.0), 5.0);
            float power = mix(180.0, 8.0, rough);
            float spec = pow(max(dot(N, H), 0.0), power) * (power + 2.0) / 25.0;
            float visibility = shadow(N);
            vec3 col = base * (1.0 - metal * 0.85) * (ambient + vec3(1.0, 0.91, 0.78) * ndl * 1.1 * visibility);
            col += F * spec * visibility;
            col += base * max(dot(N, fill), 0.0) * 0.19;
            // A broad studio softbox keeps metal readable in shade.
            vec3 R = reflect(-V, N);
            float box = pow(max(dot(R, normalize(vec3(-0.5, 0.75, -0.5))), 0.0), 12.0);
            col += mix(vec3(0.025), base * 0.7 + vec3(0.2), metal) * box;
            return col;
        }
        """;

    /// <summary>Two-sided cloth with weave bump mapping, hem and stitching, satin sheen and the strain view.</summary>
    public const string ClothFragment = Lighting + """

        uniform sampler2D uFabric;
        uniform int uMaterial, uStrain;
        uniform float uWidth;
        void main() {
            vec3 N = normalize(vN), V = normalize(uCam - vP);
            if (dot(N, V) < 0.0) N = -N;
            vec2 uv = vUV * (uMaterial == 0 ? 2.0 : uMaterial == 1 ? 3.0 : 2.5);
            vec4 map = texture(uFabric, uv);
            vec3 base = pow(map.rgb, vec3(2.2));
            // Screen-space tangent frame from the uv derivatives: the bump direction and the strain estimate.
            vec3 dx = dFdx(vP), dy = dFdy(vP);
            vec2 ux = dFdx(vUV), uy = dFdy(vUV);
            float det = ux.x * uy.y - ux.y * uy.x;
            vec3 T = vec3(1, 0, 0), B = vec3(0, 1, 0);
            float strain = 0.0;
            if (abs(det) > 1e-10) {
                vec3 tu = (dx * uy.y - dy * ux.y) / det, tv = (dy * ux.x - dx * uy.x) / det;
                strain = max(length(tu), length(tv)) / uWidth - 1.0;
                vec3 tangent = tu - N * dot(N, tu);
                if (length(tangent) > 0.00001) { T = normalize(tangent); B = normalize(cross(N, T)); }
                vec2 stepUV = vec2(1.0 / 512.0);
                float hx = texture(uFabric, uv + vec2(stepUV.x, 0)).a - texture(uFabric, uv - vec2(stepUV.x, 0)).a;
                float hy = texture(uFabric, uv + vec2(0, stepUV.y)).a - texture(uFabric, uv - vec2(0, stepUV.y)).a;
                N = normalize(N - (T * hx + B * hy) * (uMaterial == 1 ? 0.14 : uMaterial == 3 ? 0.1 : 0.38));
            }
            float edge = min(min(vUV.x, 1.0 - vUV.x), min(vUV.y, 1.0 - vUV.y));
            float aa = max(fwidth(edge), 0.0001);
            float hem = 1.0 - smoothstep(0.012 - aa, 0.012 + aa, edge);
            base *= 1.0 - hem * 0.25;
            float along = (min(vUV.x, 1.0 - vUV.x) < min(vUV.y, 1.0 - vUV.y)) ? vUV.y : vUV.x;
            float stitch = (1.0 - smoothstep(0.001, 0.001 + aa, abs(edge - 0.007))) * smoothstep(0.25, 0.4, fract(along * 100.0));
            if (uMaterial != 3) base = mix(base, vec3(0.63, 0.59, 0.5), stitch * 0.5);
            if (uStrain != 0) base = mix(vec3(0.025, 0.3, 0.45), vec3(0.95, 0.13, 0.025), clamp(strain / 0.3, 0.0, 1.0));
            float rough = uMaterial == 1 ? 0.23 : uMaterial == 2 ? 0.85 : uMaterial == 3 ? 0.36 : 0.65;
            vec3 col = illuminate(base, N, V, rough, 0.0);
            float rim = pow(1.0 - max(dot(N, V), 0.0), 3.0);
            vec3 H = normalize(L + V);
            float satin = pow(max(1.0 - dot(T, H) * dot(T, H), 0.0), 45.0) * pow(max(dot(N, H), 0.0), 5.0);
            col += (base * 0.7 + vec3(0.14, 0.17, 0.21)) * rim * (uMaterial == 1 ? 0.75 : 0.24);
            col += vec3(0.65, 0.78, 1.0) * satin * (uMaterial == 1 ? 0.48 : 0.035) * shadow(N);
            col += base * max(dot(-N, L), 0.0) * (uMaterial == 3 ? 0.015 : 0.11); // light through the weave
            FragColor = vec4(display(col), 1.0);
        }
        """;

    /// <summary>Props: 0 wooden floor, 1 steel, 2 wooden crate, 3 brass; the floor fades into the backdrop.</summary>
    public const string SolidFragment = Lighting + """

        uniform int uSurface;
        void main() {
            vec3 N = normalize(vN), V = normalize(uCam - vP);
            vec3 base;
            float rough = 0.6, metal = 0.0;
            if (uSurface == 0 || uSurface == 2) {
                vec2 uv = abs(N.y) > 0.5 ? vP.xz : abs(N.x) > 0.5 ? vP.zy : vP.xy;
                float phase = uv.x * 210.0 + sin(uv.y * 1.7) * 3.0 + sin(uv.y * 5.0) * 0.4;
                float grain = sin(phase) * exp(-fwidth(phase) * fwidth(phase) * 0.25); // fades with screen size
                base = vec3(0.13, 0.079, 0.047) * (1.0 + grain * 0.065);
                if (uSurface == 0) {
                    vec2 g = vec2(uv.x * 0.72, uv.y * 3.2);
                    g.x += mod(floor(g.y), 2.0) * 0.5;
                    vec2 seam = min(fract(g), 1.0 - fract(g)), aa = fwidth(g);
                    float lines = 1.0 - min(smoothstep(0.0, 0.013 + aa.x, seam.x), smoothstep(0.0, 0.015 + aa.y, seam.y));
                    base *= 1.0 - lines * 0.18;
                } else {
                    vec3 q = abs(vP - vec3(0.0, -1.15, 0.0));
                    float band = step(0.36, max(q.x, q.z));
                    base = mix(base, base * 0.52, band);
                }
            } else if (uSurface == 1) { base = vec3(0.37, 0.42, 0.48); rough = 0.14; metal = 0.95; }
            else if (uSurface == 3) { base = vec3(0.24, 0.18, 0.095); rough = 0.25; metal = 0.85; }
            else { base = vec3(0.035, 0.045, 0.06); rough = 0.5; metal = 0.5; }
            vec3 result = display(illuminate(base, N, V, rough, metal));
            if (uSurface == 0) {
                float fog = 1.0 - exp(-0.016 * dot(uCam - vP, uCam - vP));
                float r = length((gl_FragCoord.xy / uSceneSize - vec2(0.5, 0.65)) * vec2(1.0, 0.8));
                vec3 sky = mix(vec3(0.17, 0.22, 0.29), vec3(0.055, 0.072, 0.10), smoothstep(0.05, 0.9, r));
                result = mix(result, sky, fog);
            }
            FragColor = vec4(result, 1.0);
        }
        """;

    public const string QuadVertex = """
        #version 330 core
        layout(location = 0) in vec2 aPos;
        layout(location = 1) in vec2 aUV;
        out vec2 vUV;
        void main() { vUV = aUV; gl_Position = vec4(aPos, 0.0, 1.0); }
        """;

    public const string Background = """
        #version 330 core
        in vec2 vUV;
        out vec4 FragColor;
        void main() {
            float r = length((vUV - vec2(0.5, 0.65)) * vec2(1.0, 0.8));
            FragColor = vec4(mix(vec3(0.17, 0.22, 0.29), vec3(0.055, 0.072, 0.10), smoothstep(0.05, 0.9, r)), 1.0);
        }
        """;

    public const string DepthVertex = """
        #version 330 core
        layout(location = 0) in vec3 aPos;
        uniform mat4 uMVP;
        void main() { gl_Position = uMVP * vec4(aPos, 1.0); }
        """;

    public const string DepthFragment = """
        #version 330 core
        void main() { }
        """;
}
