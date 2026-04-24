Shader "FS1/OceanTilemap"
{
    Properties
    {
        _TilesetTex ("Tileset", 2D) = "white" {}
        _IndexTex ("Tile Index Texture", 2D) = "black" {}
        _TilesetSizeInTiles ("Tileset Size (x=cols, y=rows in tiles)", Vector) = (64, 15.5, 0, 0)
        _TilesInView ("Tiles In View (x=cols, y=rows)", Vector) = (40, 25, 0, 0)
        _TodOffset ("Time-of-day row offset", Float) = 0
    }

    SubShader
    {
        Tags { "RenderType"="Opaque" }
        Cull Off ZWrite Off ZTest Always

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            sampler2D _TilesetTex;
            sampler2D _IndexTex;
            float4 _TilesetSizeInTiles;
            float4 _TilesInView;
            float _TodOffset;

            struct appdata
            {
                float4 vertex : POSITION;
                float2 uv : TEXCOORD0;
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
            };

            v2f vert(appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = v.uv;
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                // Bilinear sample of _IndexTex (filter=Bilinear) gives a smoothed
                // 0..1 "landness". Narrow smoothstep at 0.5 produces a pixel-width
                // anti-aliased boundary (marching-squares isoline between cell corners)
                // without blurring tile interiors: landness ≈ 0 or 1 clamps to 0 or 1,
                // only boundary fragments fall inside the [0.48, 0.52] transition band.
                float landness = saturate(tex2D(_IndexTex, i.uv).r * 255.0);
                float landAmount = smoothstep(0.48, 0.52, landness);

                // Local UV within the current tile (0..1)
                float tileU = frac(i.uv.x * _TilesInView.x);
                float tileV = frac(i.uv.y * _TilesInView.y);

                // Tile 0 = ocean (left half of tileset), tile 1 = land (right half).
                float oceanU = (0.0 + tileU) / _TilesetSizeInTiles.x;
                float landU  = (1.0 + tileU) / _TilesetSizeInTiles.x;
                float v = 1.0 - (_TodOffset + 1.0 - tileV) / _TilesetSizeInTiles.y;

                fixed4 oceanColor = tex2D(_TilesetTex, float2(oceanU, v));
                fixed4 landColor  = tex2D(_TilesetTex, float2(landU,  v));

                return lerp(oceanColor, landColor, landAmount);
            }
            ENDCG
        }
    }
}
