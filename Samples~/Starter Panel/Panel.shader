// Shows one frame of the atlas (_MainTex_ST, set by the controller) and brightens the rect of a pressed button.
Shader "OTT Labs/UI Builder/Starter Panel"
{
    Properties
    {
        _MainTex ("Atlas", 2D) = "black" {}
        _Brightness ("Brightness", Range(0, 2)) = 1
        [HideInInspector] _PressedRect ("Pressed button (min xy, max xy)", Vector) = (0, 0, 0, 0)
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" "Queue" = "Geometry" }

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #pragma multi_compile_fog
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            float4 _MainTex_ST;
            float4 _PressedRect;
            half _Brightness;

            struct appdata
            {
                float4 vertex : POSITION;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
                UNITY_FOG_COORDS(1)
                UNITY_VERTEX_OUTPUT_STEREO
            };

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_OUTPUT(v2f, o);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = v.uv;
                UNITY_TRANSFER_FOG(o, o.pos);
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                fixed4 c = tex2D(_MainTex, i.uv * _MainTex_ST.xy + _MainTex_ST.zw);
                c.rgb *= _Brightness;
                float2 inside = step(_PressedRect.xy, i.uv) * step(i.uv, _PressedRect.zw);
                c.rgb = lerp(c.rgb, 1, inside.x * inside.y * 0.35);
                UNITY_APPLY_FOG(i.fogCoord, c);
                return c;
            }
            ENDCG
        }
    }
}
