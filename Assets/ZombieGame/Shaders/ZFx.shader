// Unlit sprites: glows and rings (additive) or soft shapes (blended), by the blend settings of the material.
Shader "ZombieGame/Fx"
{
    Properties
    {
        _MainTex ("Picture", 2D) = "white" {}
        [HDR] _Color ("Tint", Color) = (1,1,1,1)
        [Enum(UnityEngine.Rendering.BlendMode)] _Src ("Source", Float) = 5
        [Enum(UnityEngine.Rendering.BlendMode)] _Dst ("Destination", Float) = 1
        [Enum(UnityEngine.Rendering.CompareFunction)] _ZTestMode ("Depth test", Float) = 4
        _FogAmount ("Fog", Range(0,1)) = 0
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "IgnoreProjector"="True" "PreviewType"="Plane" }
        Pass
        {
            Blend [_Src] [_Dst]
            ZWrite Off Cull Off ZTest [_ZTestMode] Lighting Off
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #pragma multi_compile_fog
            #include "UnityCG.cginc"
            sampler2D _MainTex; float4 _MainTex_ST; half _FogAmount;
            UNITY_INSTANCING_BUFFER_START(Props)
                UNITY_DEFINE_INSTANCED_PROP(half4, _Color)
            UNITY_INSTANCING_BUFFER_END(Props)
            struct appdata { float4 vertex : POSITION; float2 uv : TEXCOORD0; fixed4 color : COLOR; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct v2f { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; half4 color : COLOR; UNITY_FOG_COORDS(1) UNITY_VERTEX_INPUT_INSTANCE_ID UNITY_VERTEX_OUTPUT_STEREO };
            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                UNITY_TRANSFER_INSTANCE_ID(v, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = TRANSFORM_TEX(v.uv, _MainTex);
                o.color = v.color * UNITY_ACCESS_INSTANCED_PROP(Props, _Color);
                UNITY_TRANSFER_FOG(o, o.pos);
                return o;
            }
            half4 frag(v2f i) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(i);
                half4 c = tex2D(_MainTex, i.uv) * i.color;
                half4 f = c;
                UNITY_APPLY_FOG(i.fogCoord, f);
                c.rgb = lerp(c.rgb, f.rgb, _FogAmount);
                return c;
            }
            ENDCG
        }
    }
}
