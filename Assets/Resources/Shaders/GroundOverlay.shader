// Standard-lit opaque surface for flat layers lying on the ground (parks, woods, water, roads...).
// Instead of separating coplanar layers by a few millimeters of height - which the depth buffer can no longer
// resolve a few hundred meters away, hence z-fighting - each layer is pulled toward the camera by a depth
// offset: the factor term follows the surface's depth slope (grazing views), the units term is counted in
// depth-buffer steps, so the ordering holds at any distance. A larger negative _OffsetUnits draws on top.
// Kept under Resources so it's included in builds even though only scripts reference it (Shader.Find).
Shader "OSMCity/GroundOverlay"
{
    Properties
    {
        _Color ("Color", Color) = (1,1,1,1)
        _MainTex ("Albedo", 2D) = "white" {}
        _Glossiness ("Smoothness", Range(0,1)) = 0.5
        _Metallic ("Metallic", Range(0,1)) = 0.0
        _OffsetFactor ("Depth offset factor", Float) = -1
        _OffsetUnits ("Depth offset units", Float) = -4
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry+1" }
        LOD 200
        Offset [_OffsetFactor], [_OffsetUnits]

        CGPROGRAM
        #pragma surface surf Standard fullforwardshadows
        #pragma target 3.0

        sampler2D _MainTex;
        half _Glossiness;
        half _Metallic;
        fixed4 _Color;

        struct Input
        {
            float2 uv_MainTex;
        };

        void surf (Input IN, inout SurfaceOutputStandard o)
        {
            fixed4 c = tex2D(_MainTex, IN.uv_MainTex) * _Color;
            o.Albedo = c.rgb;
            o.Metallic = _Metallic;
            o.Smoothness = _Glossiness;
            o.Alpha = 1;
        }
        ENDCG
    }
    FallBack "Diffuse"
}
