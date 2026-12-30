// What the haptic cameras draw: the colours of the object lit from the camera, on black. No lamps, no shadows, no glow of
// the scene: only the motion of the object itself changes the picture.
Shader "Hidden/ZombieGame/Lens"
{
    Properties { _MainTex ("Palette", 2D) = "white" {} }
    SubShader
    {
        Pass
        {
            Cull Off ZWrite On ZTest LEqual
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"
            sampler2D _MainTex;
            float4x4 _ZLensVP;
            float4 _ZLensDir;
            struct v2f { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; float3 c : TEXCOORD1; };
            v2f vert(appdata_full v)
            {
                v2f o;
                o.pos = mul(_ZLensVP, mul(unity_ObjectToWorld, float4(v.vertex.xyz, 1)));
                float3 n = normalize(mul((float3x3)unity_ObjectToWorld, v.normal));
                o.uv = v.texcoord.xy;
                o.c = v.color.rgb * (0.40 + 0.60 * saturate(dot(n, normalize(_ZLensDir.xyz))) + 0.12 * n.y);
                return o;
            }
            fixed4 frag(v2f i) : SV_Target { return fixed4(saturate(0.06 + tex2D(_MainTex, i.uv).rgb * i.c), 1); }
            ENDCG
        }
        // Faint fixed grain (one step of 255) behind the object. A completely black picture has no phase: atan2(0, 0) is not
        // a number, and a camera that saw one such picture (a zombie still deep in the ground) would stay silent afterwards.
        Pass
        {
            Cull Off ZWrite Off ZTest Always
            CGPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag
            float4 vert(uint id : SV_VertexID) : SV_POSITION { return float4(id == 1 ? 3.0 : -1.0, id == 2 ? 3.0 : -1.0, 0.5, 1); }
            fixed4 frag(float4 p : SV_POSITION) : SV_Target
            {
                uint2 q = (uint2)p.xy;
                return fixed4(((q.x * 73 + q.y * 151 + q.x * q.y * 7) % 11 < 5 ? 1.0 / 255.0 : 0.0).xxx, 1);
            }
            ENDCG
        }
    }
}
