// Полупрозрачная красная оболочка пересечения (редактор B) и подсветка задетого настоящего предмета.
// Свой простой шейдер, потому что готовые не подходят для Quest:
//  - прозрачный вариант URP Lit, включённый кодом, Unity выбрасывает из сборки, и оболочка становится сплошной;
//  - Sprites/Default умножает цвет на цвет вершин, а у куба цветов вершин нет: на Quest оболочка невидима.
// Файл лежит в Resources, поэтому всегда попадает в сборку и находится через Shader.Find.
Shader "XrInterior/CollisionShell"
{
    Properties
    {
        _Color ("Color", Color) = (0.95, 0.15, 0.15, 0.35)
    }
    SubShader
    {
        Tags { "Queue" = "Transparent" "RenderType" = "Transparent" "IgnoreProjector" = "True" }
        Pass
        {
            Blend SrcAlpha OneMinusSrcAlpha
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
