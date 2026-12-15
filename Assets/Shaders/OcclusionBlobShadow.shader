// Мягкая тень под мебелью в MR + перекрытие реальными предметами (Depth API Meta). Владелец: разработчик A.
// Рисуется на квадрате под предметом (FurnitureModelSkin): тёмное пятно со скруглёнными краями, к краям прозрачнее.
Shader "XRInterior/OcclusionBlobShadow"
{
    Properties
    {
        _Strength("Strength", Range(0, 1)) = 0.5
        _Softness("Softness", Range(0.05, 1)) = 0.6
        _EnvironmentDepthBias("Environment Depth Bias", Float) = 0.1
    }

    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent-10" "RenderPipeline" = "UniversalPipeline" }

        Pass
        {
            Name "BlobShadow"
            Tags { "LightMode" = "UniversalForward" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Off
            Offset -1, -1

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
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                META_DEPTH_VERTEX_OUTPUT(1)
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            CBUFFER_START(UnityPerMaterial)
                half _Strength;
                half _Softness;
                float _EnvironmentDepthBias;
            CBUFFER_END

            Varyings vert(Attributes input)
            {
                Varyings output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);

                output.positionCS = TransformObjectToHClip(input.vertex.xyz);
                output.uv = input.uv;
                META_DEPTH_INITIALIZE_VERTEX_OUTPUT(output, input.vertex);
                return output;
            }

            half4 frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

                // Скруглённый прямоугольник: 0 в центре, 1 на краю квадрата.
                float2 q = abs(input.uv - 0.5) * 2.0;
                float inner = 1.0 - _Softness;
                float d = length(max(q - inner, 0.0)) / _Softness;
                half alpha = _Strength * (1.0h - smoothstep(0.0, 1.0, d));

                half4 color = half4(0, 0, 0, alpha);
                META_DEPTH_OCCLUDE_OUTPUT_PREMULTIPLY(input, color, _EnvironmentDepthBias);
                return color;
            }
            ENDHLSL
        }
    }
    Fallback Off
}
