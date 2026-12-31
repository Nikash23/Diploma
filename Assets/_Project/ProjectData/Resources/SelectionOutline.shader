// Голубой контур вокруг выбранного предмета: та же форма, раздутая по нормалям, рисуется изнанкой позади предмета.
// Толщина на экране одинаковая вблизи и издалека. Лежит в Resources, поэтому всегда попадает в сборку.
Shader "XrInterior/SelectionOutline"
{
    Properties
    {
        _Color ("Color", Color) = (0.24, 0.545, 1, 1)
        _Width ("Width", Float) = 0.005
    }
    SubShader
    {
        Tags { "Queue" = "Geometry+10" "RenderType" = "Opaque" "IgnoreProjector" = "True" }
        Pass
        {
            Cull Front
            ZWrite On

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"

            fixed4 _Color;
            float _Width;

            struct appdata
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos = UnityObjectToClipPos(v.vertex);
                float3 normal = UnityObjectToWorldNormal(v.normal);
                float2 side = mul((float3x3)UNITY_MATRIX_VP, normal).xy;
                side = side / max(length(side), 0.0001);
                side.x *= _ScreenParams.y / _ScreenParams.x;
                o.pos.xy += side * _Width * o.pos.w;
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                return _Color;
            }
            ENDCG
        }
    }
}
