// Painted-toy look for everything in the game: palette texture x vertex colour x tint, soft wrapped light, a cool rim, and
// the yellow cells of Kenney's palette (lamps, eyes of the zombies, faces of the pumpkins) glow in the dark.
Shader "ZombieGame/Toy"
{
    Properties
    {
        _MainTex ("Palette", 2D) = "white" {}
        _Color ("Tint", Color) = (1,1,1,1)
        _RimColor ("Rim", Color) = (0.50,0.56,1,1)
        _RimPower ("Rim power", Range(0.5,8)) = 2.6
        _RimStrength ("Rim strength", Range(0,1)) = 0.30
        _Glow ("Glow of the yellow cells", Range(0,3)) = 0.85
        _Self ("Own light", Range(0,1)) = 0
        _Flash ("Hit flash", Range(0,1)) = 0
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" }
        CGPROGRAM
        #pragma surface surf Toy fullforwardshadows vertex:vert finalcolor:soft
        #pragma multi_compile_fog
        #pragma target 3.0
        sampler2D _MainTex;
        fixed4 _RimColor;
        half _RimPower, _RimStrength, _Glow, _Self;

        UNITY_INSTANCING_BUFFER_START(Props)
            UNITY_DEFINE_INSTANCED_PROP(fixed4, _Color)
            UNITY_DEFINE_INSTANCED_PROP(half, _Flash)
        UNITY_INSTANCING_BUFFER_END(Props)

        // a finalcolor function switches Unity's own fog code off, so the fog is carried and applied here
        struct Input { float2 uv_MainTex; float3 viewDir; fixed4 color : COLOR; UNITY_FOG_COORDS(4) };

        void vert(inout appdata_full v, out Input o)
        {
            UNITY_INITIALIZE_OUTPUT(Input, o);
            float4 pos = UnityObjectToClipPos(v.vertex);
            UNITY_TRANSFER_FOG(o, pos);
        }

        half4 LightingToy(SurfaceOutput s, half3 lightDir, half atten)
        {
            half w = saturate(dot(s.Normal, lightDir) * 0.68 + 0.32);
            return half4(s.Albedo * _LightColor0.rgb * (w * w * 0.35 + w * 0.65) * atten, 1);
        }

        // close to a lamp the bright colours bend instead of burning out to white
        void soft(Input IN, SurfaceOutput o, inout fixed4 color)
        {
            #ifndef UNITY_PASS_FORWARDADD
            half3 x = max(0, color.rgb - 0.62);
            color.rgb = min(color.rgb, 0.62) + 0.38 * (1 - exp(-x / 0.55));
            #endif
            UNITY_APPLY_FOG(IN.fogCoord, color); // black in the passes that add lights
        }

        void surf(Input IN, inout SurfaceOutput o)
        {
            fixed3 tex = tex2D(_MainTex, IN.uv_MainTex).rgb;
            fixed3 c = tex * IN.color.rgb * UNITY_ACCESS_INSTANCED_PROP(Props, _Color).rgb;
            // cells 12 and 13 of the third row (yellow)
            half glow = step(0.75, IN.uv_MainTex.x) * step(IN.uv_MainTex.x, 0.875) * step(0.25, IN.uv_MainTex.y) * step(IN.uv_MainTex.y, 0.5);
            half flash = UNITY_ACCESS_INSTANCED_PROP(Props, _Flash);
            half rim = pow(1 - saturate(dot(normalize(IN.viewDir), o.Normal)), _RimPower);
            o.Albedo = lerp(c, 1, flash * 0.6);
            o.Emission = c * (glow * _Glow + _Self) + rim * _RimStrength * _RimColor.rgb * (0.35 + 0.65 * c) + flash * 0.45;
        }
        ENDCG
    }
    FallBack "Diffuse"
}
