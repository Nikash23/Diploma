// Простое освещение + перекрытие реальными предметами (Depth API Meta). Владелец: разработчик A.
// Зачем: EnvironmentDepth/OcclusionUnlit даёт плоские «игрушечные» объекты без света и тени,
// а OcclusionLit в нашей сцене давал чёрный цвет. Здесь свет свой (направление _LightDir + рассеянный),
// от света сцены не зависит, поэтому чёрным быть не может.
// Свойства _BaseColor и _BaseMap совпадают с URP Lit: OcclusionApplier переносит цвет и текстуру сам.
Shader "XRInterior/OcclusionSimpleLit"
{
    Properties
    {
        [MainColor] _BaseColor("Base Color", Color) = (1, 1, 1, 1)
        [MainTexture] _BaseMap("Base Map", 2D) = "white" {}
        _LightDir("Light Direction (world)", Vector) = (0.35, 0.85, 0.40, 0)
        _Ambient("Ambient", Range(0, 1)) = 0.5
        _EnvironmentDepthBias("Environment Depth Bias", Float) = 0.06
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "Queue" = "Geometry" "RenderPipeline" = "UniversalPipeline" }

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            Blend SrcAlpha OneMinusSrcAlpha, One OneMinusSrcAlpha
            ZWrite On
            Cull Back

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #pragma multi_compile _ HARD_OCCLUSION SOFT_OCCLUSION

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.meta.xr.sdk.core/Shaders/EnvironmentDepth/URP/EnvironmentOcclusionURP.hlsl"

            struct Attributes
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
                META_DEPTH_VERTEX_OUTPUT(2)
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            TEXTURE2D(_BaseMap);
            SAMPLER(sampler_BaseMap);

            CBUFFER_START(UnityPerMaterial)
                float4 _BaseMap_ST;
                half4 _BaseColor;
                float4 _LightDir;
                half _Ambient;
                float _EnvironmentDepthBias;
            CBUFFER_END

            Varyings vert(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);

                output.positionCS = TransformObjectToHClip(input.vertex.xyz);
                output.uv = TRANSFORM_TEX(input.uv, _BaseMap);
                output.normalWS = TransformObjectToWorldNormal(input.normal);
                META_DEPTH_INITIALIZE_VERTEX_OUTPUT(output, input.vertex);
                return output;
            }

            half4 frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

                half4 albedo = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uv) * _BaseColor;
                float3 n = normalize(input.normalWS);
                float3 l = normalize(_LightDir.xyz);
                half diffuse = saturate(dot(n, l));
                half sky = 0.5h + 0.5h * n.y;                      // сверху светлее, снизу темнее
                half light = _Ambient * lerp(0.7h, 1.0h, sky) + (1.0h - _Ambient) * diffuse;

                half4 color = half4(albedo.rgb * light, 1.0h);
                META_DEPTH_OCCLUDE_OUTPUT_PREMULTIPLY(input, color, _EnvironmentDepthBias);
                return color;
            }
            ENDHLSL
        }
    }
    Fallback Off
}
