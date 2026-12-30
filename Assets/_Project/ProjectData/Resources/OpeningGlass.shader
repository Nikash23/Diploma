// Стекло дверей и окон: прозрачное прямо, светлее и плотнее под углом, как настоящее.
// Свой шейдер по той же причине, что и CollisionShell: прозрачный URP Lit, включённый кодом, пропадает из сборки.
// Лежит в Resources, поэтому всегда попадает в сборку и находится через Shader.Find.
Shader "XrInterior/OpeningGlass"
{
    Properties
    {
        _Color ("Color", Color) = (0.545, 0.729, 0.906, 0.196)
    }
    SubShader
    {
        Tags { "Queue" = "Transparent" "RenderType" = "Transparent" "IgnoreProjector" = "True" }
        Pass
        {
            // Прозрачность кадра складывается отдельно, иначе в очках сквозь стекло просвечивала бы комната.
            Blend SrcAlpha OneMinusSrcAlpha, One OneMinusSrcAlpha
            ZWrite Off
            Cull Back

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"

            fixed4 _Color;

            struct appdata
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float3 world : TEXCOORD0;
                float3 normal : TEXCOORD1;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos = UnityObjectToClipPos(v.vertex);
                o.world = mul(unity_ObjectToWorld, v.vertex).xyz;
                o.normal = UnityObjectToWorldNormal(v.normal);
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float3 view = normalize(_WorldSpaceCameraPos - i.world);
                float edge = 1.0 - saturate(abs(dot(view, normalize(i.normal))));
                edge = edge * edge * edge;
                fixed3 rgb = lerp(_Color.rgb, fixed3(0.93, 0.96, 1.0), edge);
                return fixed4(rgb, lerp(_Color.a, 0.6, edge));
            }
            ENDCG
        }
    }
}
