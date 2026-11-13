// Skybox/Blend Cubemaps
// Blends two cubemap skyboxes (A and B) with a crossfade or a top-down wipe.
// Used on its own to blend two skies, or driven by SkyboxTransition.cs to
// move through an unlimited list of skyboxes (the script swaps A and B).
// Supports single-pass instanced stereo (Quest / Vive) and works in the
// Built-in Render Pipeline and URP.

Shader "Skybox/Blend Cubemaps"
{
    Properties
    {
        [Header(Skybox A)]
        [NoScaleOffset] _TexA ("Cubemap A (HDR)", Cube) = "grey" {}
        _TintA ("Tint A", Color) = (0.5, 0.5, 0.5, 0.5)
        [Gamma] _ExposureA ("Exposure A", Range(0, 8)) = 1.0
        _RotationA ("Rotation A", Range(0, 360)) = 0

        [Header(Skybox B)]
        [NoScaleOffset] _TexB ("Cubemap B (HDR)", Cube) = "grey" {}
        _TintB ("Tint B", Color) = (0.5, 0.5, 0.5, 0.5)
        [Gamma] _ExposureB ("Exposure B", Range(0, 8)) = 1.0
        _RotationB ("Rotation B", Range(0, 360)) = 0

        [Header(Transition)]
        _Blend ("Blend (A to B)", Range(0, 1)) = 0
        [KeywordEnum(Crossfade, Wipe)] _Mode ("Transition Mode", Float) = 0
        _WipeSoftness ("Wipe Softness", Range(0.01, 1)) = 0.25
    }

    SubShader
    {
        Tags { "Queue" = "Background" "RenderType" = "Background" "PreviewType" = "Skybox" }
        Cull Off
        ZWrite Off

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 2.0
            #pragma multi_compile_local _MODE_CROSSFADE _MODE_WIPE

            #include "UnityCG.cginc"

            samplerCUBE _TexA;
            half4 _TexA_HDR;
            half4 _TintA;
            half _ExposureA;
            float _RotationA;

            samplerCUBE _TexB;
            half4 _TexB_HDR;
            half4 _TintB;
            half _ExposureB;
            float _RotationB;

            half _Blend;
            half _WipeSoftness;

            // Rotates a direction around the Y axis.
            float3 RotateAroundY(float3 dir, float degrees)
            {
                float a = degrees * UNITY_PI / 180.0;
                float s, c;
                sincos(a, s, c);
                float2x2 m = float2x2(c, -s, s, c);
                return float3(mul(m, dir.xz), dir.y).xzy;
            }

            struct appdata
            {
                float4 vertex : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos  : SV_POSITION;
                float3 dirA : TEXCOORD0;
                float3 dirB : TEXCOORD1;
                float3 dir  : TEXCOORD2;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);

                o.pos = UnityObjectToClipPos(v.vertex);
                o.dir = v.vertex.xyz;
                // Each sky is rotated independently by rotating its lookup
                // direction the opposite way.
                o.dirA = RotateAroundY(v.vertex.xyz, -_RotationA);
                o.dirB = RotateAroundY(v.vertex.xyz, -_RotationB);
                return o;
            }

            half4 frag(v2f i) : SV_Target
            {
                half4 a = texCUBE(_TexA, i.dirA);
                half3 colA = DecodeHDR(a, _TexA_HDR) * _TintA.rgb * unity_ColorSpaceDouble.rgb * _ExposureA;

                half4 b = texCUBE(_TexB, i.dirB);
                half3 colB = DecodeHDR(b, _TexB_HDR) * _TintB.rgb * unity_ColorSpaceDouble.rgb * _ExposureB;

                half w;
                #if defined(_MODE_WIPE)
                    // Sky B descends from the zenith to the nadir as _Blend goes 0 -> 1.
                    float height = normalize(i.dir).y * 0.5 + 0.5;            // 0 = bottom, 1 = top
                    float edge = 1.0 - _Blend * (1.0 + _WipeSoftness);
                    w = smoothstep(0.0, 1.0, saturate((height - edge) / _WipeSoftness));
                #else
                    w = _Blend;
                #endif

                return half4(lerp(colA, colB, w), 1.0);
            }
            ENDCG
        }
    }

    Fallback Off
}
