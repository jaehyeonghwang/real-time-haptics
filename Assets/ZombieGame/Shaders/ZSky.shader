// Night sky: a gradient from the violet horizon to deep blue, two sizes of twinkling stars, the sleeping moon with a halo.
Shader "ZombieGame/Sky"
{
    Properties
    {
        _Top ("Top", Color) = (0.055,0.05,0.20,1)
        _Middle ("Middle", Color) = (0.17,0.12,0.40,1)
        _Horizon ("Horizon", Color) = (0.46,0.27,0.55,1)
        _Below ("Below", Color) = (0.13,0.09,0.30,1)
        _Stars ("Stars", Range(0,3)) = 1.1
        _MoonTex ("Moon", 2D) = "black" {}
        _MoonDir ("Moon direction", Vector) = (0.3,0.4,0.8,0)
        _MoonSize ("Moon size", Range(0.01,0.5)) = 0.13
        _Halo ("Halo", Color) = (1,0.85,0.6,1)
    }
    SubShader
    {
        Tags { "Queue"="Background" "RenderType"="Background" "PreviewType"="Skybox" }
        Cull Off ZWrite Off
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #include "UnityCG.cginc"
            half4 _Top, _Middle, _Horizon, _Below, _Halo;
            half _Stars, _MoonSize;
            sampler2D _MoonTex;
            float4 _MoonDir;
            struct appdata { float4 vertex : POSITION; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct v2f { float4 pos : SV_POSITION; float3 dir : TEXCOORD0; UNITY_VERTEX_OUTPUT_STEREO };
            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos = UnityObjectToClipPos(v.vertex);
                o.dir = v.vertex.xyz;
                return o;
            }
            float3 hash3(float3 p)
            {
                p = frac(p * float3(0.1031, 0.1030, 0.0973));
                p += dot(p, p.yxz + 33.33);
                return frac((p.xxy + p.yxx) * p.zyx);
            }
            half stars(float3 d, float scale, float amount)
            {
                float3 q = d * scale, id = floor(q), h = hash3(id);
                float3 c = id + 0.25 + 0.5 * h;           // one star per cell, away from its walls
                float r = length(normalize(c) * scale - q);
                float s = smoothstep(0.10 + 0.05 * h.z, 0.0, r) * step(1 - amount, h.x);
                return s * (0.55 + 0.45 * sin(_Time.y * (1.2 + 2.6 * h.y) + h.z * 40));
            }
            half4 frag(v2f i) : SV_Target
            {
                float3 d = normalize(i.dir);
                half up = saturate(d.y);
                half3 c = lerp(_Horizon.rgb, _Middle.rgb, smoothstep(0, 0.30, up));
                c = lerp(c, _Top.rgb, smoothstep(0.22, 0.85, up));
                c = lerp(c, _Below.rgb, smoothstep(0.02, -0.30, d.y));
                half st = stars(d, 26, 0.16) + 0.55 * stars(d.zxy, 55, 0.14);
                c += st * _Stars * smoothstep(0.02, 0.35, d.y) * half3(1, 0.96, 0.88);

                float3 m = normalize(_MoonDir.xyz), x = normalize(cross(float3(0, 1, 0), m)), y = cross(m, x);
                float2 p = float2(dot(d, x), dot(d, y)) / _MoonSize;
                float front = step(0, dot(d, m)), r = length(p);
                c += front * _Halo.rgb * (0.30 * exp(-r * r * 0.35) + 0.10 * exp(-r * 0.55));
                half4 moon = tex2Dlod(_MoonTex, float4(p * 0.5 + 0.5, 0, 0)) * step(max(abs(p.x), abs(p.y)), 1) * front;
                c = lerp(c, moon.rgb, moon.a);
                return half4(c, 1);
            }
            ENDCG
        }
    }
}
