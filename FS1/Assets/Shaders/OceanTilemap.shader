Shader "FS1/OceanTilemap"
{
    Properties
    {
        // UGUI auto-binds RawImage.texture to _MainTex. Declared as a placeholder
        // so the binding succeeds silently; the fragment program ignores it.
        _MainTex ("Dummy (UGUI auto-bind placeholder)", 2D) = "white" {}

        _TilesetTex ("Tileset", 2D) = "white" {}
        _LandMaskTex ("Global Land Mask (R8; 0=ocean, 255=land)", 2D) = "black" {}
        _TilesetSizeInTiles ("Tileset (cols, rows)", Vector) = (2, 1, 0, 0)
        _WorldSize ("World Tilemap (cols, rows)", Vector) = (2160, 1080, 0, 0)
        _CameraWorldPos ("Camera top-left world tile (x, y)", Vector) = (0, 0, 0, 0)
        _ViewTilesSize ("Viewport in tiles (w, h)", Vector) = (30, 17, 0, 0)
        _TodOffset ("Time-of-day row offset", Float) = 0
    }

    SubShader
    {
        Tags { "RenderType"="Transparent" "Queue"="Transparent" "IgnoreProjector"="True" }
        Cull Off
        ZWrite Off
        ZTest Always
        Blend SrcAlpha OneMinusSrcAlpha

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            sampler2D _TilesetTex;
            sampler2D _LandMaskTex;
            float4 _TilesetSizeInTiles;
            float4 _WorldSize;
            float4 _CameraWorldPos;
            float4 _ViewTilesSize;
            float _TodOffset;

            struct appdata
            {
                float4 vertex : POSITION;
                float4 color  : COLOR;
                float2 uv     : TEXCOORD0;
            };

            struct v2f
            {
                float4 pos    : SV_POSITION;
                float4 color  : COLOR;
                float2 uv     : TEXCOORD0;
            };

            v2f vert(appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.color = v.color;
                o.uv = v.uv;
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                // UV (0..1) → world tile position (top-left camera convention).
                // UV.y=0 is the screen bottom; world Y grows downward (Y=0 at top).
                float2 worldTile;
                worldTile.x = _CameraWorldPos.x + i.uv.x         * _ViewTilesSize.x;
                worldTile.y = _CameraWorldPos.y + (1.0 - i.uv.y) * _ViewTilesSize.y;

                // Global land mask: mask texture is Y-flipped at upload so texY=0
                // corresponds to worldY=rows-1. X wraps via wrapModeU=Repeat,
                // Y clamps via wrapModeV=Clamp.
                float2 maskUV;
                maskUV.x = worldTile.x / _WorldSize.x;
                maskUV.y = 1.0 - worldTile.y / _WorldSize.y;
                float landness   = saturate(tex2D(_LandMaskTex, maskUV).r);
                float landAmount = smoothstep(0.48, 0.52, landness);

                // Per-tile UV. Y is flipped so numeric results match the previous
                // indexTex-based shader (screen-up = tileV increasing).
                float tileU = frac(worldTile.x);
                float tileV = 1.0 - frac(worldTile.y);

                float oceanU = (0.0 + tileU) / _TilesetSizeInTiles.x;
                float landU  = (1.0 + tileU) / _TilesetSizeInTiles.x;
                float v      = 1.0 - (_TodOffset + 1.0 - tileV) / _TilesetSizeInTiles.y;

                fixed4 oceanColor = tex2D(_TilesetTex, float2(oceanU, v));
                fixed4 landColor  = tex2D(_TilesetTex, float2(landU,  v));
                fixed4 outColor   = lerp(oceanColor, landColor, landAmount);
                return outColor * i.color;
            }
            ENDCG
        }
    }
}
