// 滚动平铺背景专用 shader。
// URP 2D 的默认 Sprite 材质（Sprite-Lit-Default / Sprite-Unlit-Default）不读取 _MainTex_ST，
// 因此提供本 shader：在采样前应用 _Tiling（scale）与 _Offset（offset），
// 配合贴图 Wrap Mode = Repeat 实现「无限平铺 + 滚动」。
Shader "Chronotone/ScrollingBackground"
{
    Properties
    {
        _MainTex ("Sprite Texture", 2D) = "white" {}
        [HideInInspector] _Color ("Tint", Color) = (1,1,1,1)
        _Tiling ("Tiling (xy)", Vector) = (1,1,0,0)
        _Offset ("Offset (xy)", Vector) = (0,0,0,0)
    }

    SubShader
    {
        Tags
        {
            "Queue" = "Transparent"
            "RenderType" = "Transparent"
            "RenderPipeline" = "UniversalPipeline"
            "IgnoreProjector" = "True"
            "PreviewType" = "Plane"
            "CanUseSpriteAtlas" = "True"
        }

        Blend SrcAlpha OneMinusSrcAlpha, One OneMinusSrcAlpha
        Cull Off
        ZWrite Off

        Pass
        {
            HLSLPROGRAM
            #include "Packages/com.unity.render-pipelines.universal/Shaders/2D/Include/Core2D.hlsl"

            #pragma vertex UnlitVertex
            #pragma fragment UnlitFragment

            #pragma multi_compile_instancing
            #pragma multi_compile _ SKINNED_SPRITE

            struct Attributes
            {
                COMMON_2D_INPUTS
                half4 color : COLOR;
                UNITY_SKINNED_VERTEX_INPUTS
            };

            struct Varyings
            {
                COMMON_2D_OUTPUTS
                half4 color : COLOR;
            };

            #include "Packages/com.unity.render-pipelines.universal/Shaders/2D/Include/2DCommon.hlsl"

            // SRP Batcher：材质属性必须放进同一个 UnityPerMaterial CBUFFER。
            CBUFFER_START(UnityPerMaterial)
                half4 _Color;
                float4 _Tiling;
                float4 _Offset;
            CBUFFER_END

            Varyings UnlitVertex(Attributes input)
            {
                UNITY_SKINNED_VERTEX_COMPUTE(input);
                SetUpSpriteInstanceProperties();
                input.positionOS = UnityFlipSprite(input.positionOS, unity_SpriteProps.xy);

                Varyings o = CommonUnlitVertex(input);
                o.color = input.color * _Color * unity_SpriteColor;
                return o;
            }

            half4 UnlitFragment(Varyings input) : SV_Target
            {
                // 采样前应用平铺 + 偏移，配合贴图 Wrap=Repeat 无限循环。
                float2 uv = input.uv * _Tiling.xy + _Offset.xy;
                half4 texColor = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, uv);
                return texColor * input.color;
            }
            ENDHLSL
        }
    }
}
