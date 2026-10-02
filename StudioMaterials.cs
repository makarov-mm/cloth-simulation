using System;
using System.Numerics;
using System.Runtime.InteropServices;

namespace Cloth;

// Original procedural maps: no borrowed commercial textures or runtime assets.
internal static class StudioMaterials
{
    public static readonly string[] Names = ["Gingham cotton", "Midnight silk", "Natural canvas", "Ocean rubber"];
    public static byte[] Pixels(int material, int size)
    {
        byte[] data = new byte[size * size * 4];
        for (int y = 0; y < size; y++) for (int x = 0; x < size; x++)
        {
            float u = (float)x / size, v = (float)y / size;
            float fx = u * 64, fy = v * 64;
            bool over = (((int)fx + (int)fy) & 1) == 0;
            float thread = MathF.Sin(MathF.PI * ((over ? fy : fx) % 1));
            float noise = (Hash(x, y) - .5f) * .055f;
            float height = .2f + .65f * thread;
            Vector3 color;
            if (material == 0)
            {
                float warp = ((int)(u * 8) & 1), weft = ((int)(v * 8) & 1);
                color = Vector3.Lerp(new(.96f, .91f, .81f), new(.70f, .035f, .07f), (warp + weft) * .47f);
            }
            else if (material == 1)
            {
                float satin = .5f + .5f * MathF.Sin(2 * MathF.PI * (u * 128 + v * 2));
                color = Vector3.Lerp(new(.08f, .19f, .38f), new(.17f, .34f, .52f), satin * .4f);
                height = .45f + satin * .16f;
            }
            else if (material == 2) color = new(.70f, .52f, .30f);
            else { color = new(.055f, .31f, .28f); height = .5f + noise; thread = 1; }
            color *= .83f + .17f * thread + noise;
            int k = (y * size + x) * 4;
            data[k] = Byte(color.X); data[k + 1] = Byte(color.Y); data[k + 2] = Byte(color.Z); data[k + 3] = Byte(height);
        }
        return data;
    }
    static byte Byte(float f) => (byte)Math.Clamp((int)(f * 255), 0, 255);
    static float Hash(int x, int y) { uint h = unchecked((uint)(x * 374761393 + y * 668265263)); h = (h ^ (h >> 13)) * 1274126177; return (h & 65535) / 65535f; }
    public static uint Upload(int material)
    {
        const int size = 512;
        byte[] data = Pixels(material, size);
        uint texture = 0; GL.glGenTextures(1, ref texture); GL.glBindTexture(GL.GL_TEXTURE_2D, texture);
        var handle = GCHandle.Alloc(data, GCHandleType.Pinned);
        try { GL.glTexImage2D(GL.GL_TEXTURE_2D, 0, (int)GL.GL_RGBA8, size, size, 0, GL.GL_RGBA, GL.GL_UNSIGNED_BYTE, handle.AddrOfPinnedObject()); }
        finally { handle.Free(); }
        GL.glTexParameteri(GL.GL_TEXTURE_2D, GL.GL_TEXTURE_MIN_FILTER, (int)GL.GL_LINEAR_MIPMAP_LINEAR);
        GL.glTexParameteri(GL.GL_TEXTURE_2D, GL.GL_TEXTURE_MAG_FILTER, (int)GL.GL_LINEAR);
        GL.glTexParameteri(GL.GL_TEXTURE_2D, GL.GL_TEXTURE_WRAP_S, (int)GL.GL_REPEAT);
        GL.glTexParameteri(GL.GL_TEXTURE_2D, GL.GL_TEXTURE_WRAP_T, (int)GL.GL_REPEAT);
        GL.glGenerateMipmap(GL.GL_TEXTURE_2D);
        return texture;
    }

    public const string Vertex = """
        #version 430 core
        layout(location=0) in vec3 aPos;
        layout(location=1) in vec3 aNormal;
        layout(location=2) in vec2 aUV;
        uniform mat4 uMVP;
        uniform mat4 uLightMVP;
        out vec3 vP; out vec3 vN; out vec2 vUV; out vec4 vShadow;
        void main(){vP=aPos;vN=aNormal;vUV=aUV;vShadow=uLightMVP*vec4(aPos,1);gl_Position=uMVP*vec4(aPos,1);}
        """;
    const string Lighting = """
        in vec3 vP; in vec3 vN; in vec2 vUV; in vec4 vShadow;
        uniform vec3 uCam; uniform sampler2D uShadow; uniform float uExposure; uniform vec2 uSceneSize;
        out vec4 FragColor;
        const vec3 L = normalize(vec3(3.5,6.5,4.5));
        float shadow(vec3 N){
            vec3 p=vShadow.xyz/vShadow.w*.5+.5;
            if(p.z>=1.0||p.z<=0.0||any(lessThan(p.xy,vec2(0)))||any(greaterThan(p.xy,vec2(1))))return 1.;
            float bias=max(.00045,.0015*(1.-max(dot(N,L),0.)));
            vec2 texel=1./vec2(textureSize(uShadow,0)); float sum=0.;
            for(int y=-2;y<=2;y++)for(int x=-2;x<=2;x++)
                sum+=p.z-bias<=texture(uShadow,p.xy+vec2(x,y)*texel*1.15).r?1.:0.;
            return sum/25.;
        }
        vec3 display(vec3 c){ c*=uExposure; c=(c*(2.51*c+.03))/(c*(2.43*c+.59)+.14); return pow(clamp(c,0.,1.),vec3(1./2.2)); }
        vec3 illuminate(vec3 base,vec3 N,vec3 V,float rough,float metal){
            vec3 H=normalize(L+V);
            float ndl=max(dot(N,L),0.),ndv=max(dot(N,V),.001);
            vec3 fill=normalize(vec3(-.8,.4,-.6));
            vec3 ambient=mix(vec3(.08,.075,.07),vec3(.24,.31,.43),N.y*.5+.5);
            vec3 F=mix(vec3(.04),base,metal)+(1.-mix(vec3(.04),base,metal))*pow(1.-max(dot(V,H),0.),5.);
            float power=mix(180.,8.,rough);
            float spec=pow(max(dot(N,H),0.),power)*(power+2.)/25.;
            float visibility=shadow(N);
            vec3 col=base*(1.-metal*.85)*(ambient+vec3(1.,.91,.78)*ndl*1.1*visibility);
            col+=F*spec*visibility;
            col+=base*max(dot(N,fill),0.)*.19;
            // Broad studio softbox reflections keep metal readable even in shade.
            vec3 R=reflect(-V,N);
            float box=pow(max(dot(R,normalize(vec3(-.5,.75,-.5))),0.),12.);
            col+=mix(vec3(.025),base*.7+vec3(.2),metal)*box;
            return col;
        }
        """;
    public const string ClothFragment = "#version 430 core\n" + Lighting + """
        uniform sampler2D uFabric; uniform int uMaterial; uniform int uStrain; uniform float uWidth;
        void main(){
            vec3 N=normalize(vN), V=normalize(uCam-vP); if(dot(N,V)<0.)N=-N;
            vec2 uv=vUV*(uMaterial==0?2.:uMaterial==1?3.:2.5);
            vec4 map=texture(uFabric,uv); vec3 base=pow(map.rgb,vec3(2.2));
            vec3 dx=dFdx(vP),dy=dFdy(vP);vec2 ux=dFdx(vUV),uy=dFdy(vUV);
            float det=ux.x*uy.y-ux.y*uy.x;
            vec3 T=vec3(1,0,0),B=vec3(0,1,0);float strain=0.;
            if(abs(det)>1e-10){
                vec3 tu=(dx*uy.y-dy*ux.y)/det,tv=(dy*ux.x-dx*uy.x)/det;
                strain=max(length(tu),length(tv))/uWidth-1.;
                vec3 tangent=tu-N*dot(N,tu);
                if(length(tangent)>.00001){T=normalize(tangent);B=normalize(cross(N,T));}
                vec2 stepUV=vec2(1./512.);
                float hx=texture(uFabric,uv+vec2(stepUV.x,0)).a-texture(uFabric,uv-vec2(stepUV.x,0)).a;
                float hy=texture(uFabric,uv+vec2(0,stepUV.y)).a-texture(uFabric,uv-vec2(0,stepUV.y)).a;
                N=normalize(N-(T*hx+B*hy)*(uMaterial==1?.14:uMaterial==3?.1:.38));
            }
            float edge=min(min(vUV.x,1.-vUV.x),min(vUV.y,1.-vUV.y));
            float aa=max(fwidth(edge),.0001);
            float hem=1.-smoothstep(.012-aa,.012+aa,edge); base*=1.-hem*.25;
            float along=(min(vUV.x,1.-vUV.x)<min(vUV.y,1.-vUV.y))?vUV.y:vUV.x;
            float stitch=(1.-smoothstep(.001,.001+aa,abs(edge-.007)))*smoothstep(.25,.4,fract(along*100.));
            if(uMaterial!=3)base=mix(base,vec3(.63,.59,.5),stitch*.5);
            if(uStrain!=0)base=mix(vec3(.025,.3,.45),vec3(.95,.13,.025),clamp(strain/.3,0.,1.));
            float rough=uMaterial==1?.23:uMaterial==2?.85:uMaterial==3?.36:.65;
            vec3 col=illuminate(base,N,V,rough,0.);
            float rim=pow(1.-max(dot(N,V),0.),3.);
            vec3 H=normalize(L+V);
            float satin=pow(max(1.-dot(T,H)*dot(T,H),0.),45.)*pow(max(dot(N,H),0.),5.);
            col+=(base*.7+vec3(.14,.17,.21))*rim*(uMaterial==1?.75:.24);
            col+=vec3(.65,.78,1.)*satin*(uMaterial==1?.48:.035)*shadow(N);
            col+=base*max(dot(-N,L),0.)*(uMaterial==3?.015:.11);
            FragColor=vec4(display(col),1);
        }
        """;
    public const string SolidFragment = "#version 430 core\n" + Lighting + """
        uniform int uSurface;
        void main(){
            vec3 N=normalize(vN),V=normalize(uCam-vP);
            vec3 base;float rough=.6,metal=0.;
            if(uSurface==0||uSurface==2){
                vec2 uv=abs(N.y)>.5?vP.xz:abs(N.x)>.5?vP.zy:vP.xy;
                float phase=uv.x*210.+sin(uv.y*1.7)*3.+sin(uv.y*5.)*.4;
                float grain=sin(phase)*exp(-fwidth(phase)*fwidth(phase)*.25);
                base=vec3(.13,.079,.047)*(1.+grain*.065);
                if(uSurface==0){
                    vec2 g=vec2(uv.x*.72,uv.y*3.2);
                    g.x+=mod(floor(g.y),2.)*.5;
                    vec2 seam=min(fract(g),1.-fract(g));vec2 aa=fwidth(g);
                    float lines=1.-min(smoothstep(0.,.013+aa.x,seam.x),smoothstep(0.,.015+aa.y,seam.y));
                    base*=1.-lines*.18;
                }else{
                    vec3 q=abs(vP-vec3(0,-1.15,0));
                    float band=step(.36,max(q.x,q.z));base=mix(base,base*.52,band);
                }
            }else if(uSurface==1){base=vec3(.37,.42,.48);rough=.14;metal=.95;}
            else if(uSurface==3){base=vec3(.24,.18,.095);rough=.25;metal=.85;}
            else {base=vec3(.035,.045,.06);rough=.5;metal=.5;}
            vec3 col=illuminate(base,N,V,rough,metal);
            vec3 result=display(col);
            if(uSurface==0){
                float fog=1.-exp(-.016*length(uCam-vP)*length(uCam-vP));
                float r=length((gl_FragCoord.xy/uSceneSize-vec2(.5,.65))*vec2(1.,.8));
                vec3 sky=mix(vec3(.17,.22,.29),vec3(.055,.072,.10),smoothstep(.05,.9,r));
                result=mix(result,sky,fog);
            }
            FragColor=vec4(result,1);
        }
        """;
    public const string Background = """
        #version 330 core
        in vec2 vUV; out vec4 FragColor;
        void main(){float r=length((vUV-vec2(.5,.65))*vec2(1.,.8));vec3 c=mix(vec3(.17,.22,.29),vec3(.055,.072,.10),smoothstep(.05,.9,r));FragColor=vec4(c,1);}
        """;
}
