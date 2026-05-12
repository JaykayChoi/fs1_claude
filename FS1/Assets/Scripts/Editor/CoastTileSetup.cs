using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Tilemaps;
using FS1.Game.World;
using FS1.Game.World.Homestead;
using FS1.Game.World.Coords;

namespace FS1.Editor
{
    public static class CoastTileSetup
    {
        private const string SpriteFolder = "Assets/Art/Tiles/CoastIsometric";
        private const float PivotX = 0.5f;
        private const float PivotY = 154.0f / 666.0f;
        private const float Ppu = 1024f;
        private const int TileCount = 18;

        [MenuItem("FS1/Setup Coast Tiles")]
        public static void Run()
        {
            SetImportSettings();
            CreateTileAssets();
            CreateTileCatalog();
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[CoastTileSetup] Done.");
        }

        private static void SetImportSettings()
        {
            AssetDatabase.StartAssetEditing();
            try
            {
                for (int i = 1; i <= TileCount; i++)
                {
                    string path = $"{SpriteFolder}/tile_{i}.png";
                    var importer = AssetImporter.GetAtPath(path) as TextureImporter;
                    if (importer == null)
                    {
                        Debug.LogWarning($"[CoastTileSetup] Importer not found: {path}");
                        continue;
                    }

                    importer.textureType = TextureImporterType.Sprite;
                    importer.spriteImportMode = SpriteImportMode.Single;
                    importer.spritePixelsPerUnit = Ppu;
                    importer.mipmapEnabled = false;
                    importer.alphaIsTransparency = true;
                    importer.textureCompression = TextureImporterCompression.Uncompressed;
                    importer.filterMode = FilterMode.Point;

                    var s = new TextureImporterSettings();
                    importer.ReadTextureSettings(s);
                    s.spriteMeshType = SpriteMeshType.FullRect;
                    s.spriteAlignment = (int)SpriteAlignment.Custom;
                    s.spritePivot = new Vector2(PivotX, PivotY);
                    importer.SetTextureSettings(s);

                    AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
                }
            }
            finally
            {
                AssetDatabase.StopAssetEditing();
            }

            Debug.Log("[CoastTileSetup] Import settings applied.");
        }

        private static void CreateTileAssets()
        {
            for (int i = 1; i <= TileCount; i++)
            {
                string spritePath = $"{SpriteFolder}/tile_{i}.png";
                string tilePath = $"{SpriteFolder}/tile_{i}.asset";

                var sprite = AssetDatabase.LoadAssetAtPath<Sprite>(spritePath);
                if (sprite == null)
                {
                    Debug.LogWarning($"[CoastTileSetup] Sprite not found: {spritePath}");
                    continue;
                }

                if (File.Exists(Path.Combine(Application.dataPath, "..", tilePath)))
                {
                    AssetDatabase.DeleteAsset(tilePath);
                }

                var tile = ScriptableObject.CreateInstance<Tile>();
                tile.sprite = sprite;
                tile.color = Color.white;
                tile.colliderType = Tile.ColliderType.None;
                AssetDatabase.CreateAsset(tile, tilePath);
            }

            Debug.Log("[CoastTileSetup] Tile assets created.");
        }

        [MenuItem("FS1/Test Coast Tiles 3x3")]
        public static void Test3x3()
        {
            var catalog = AssetDatabase.LoadAssetAtPath<TileCatalog>(SpriteFolder + "/TileCatalog.asset");
            if (catalog == null) { Debug.LogError("[CoastTileSetup] TileCatalog not found."); return; }

            var tilemaps = GameObject.FindObjectsByType<Tilemap>(FindObjectsSortMode.None);
            Tilemap groundBase = null;
            foreach (var t in tilemaps)
                if (t.name.ToLower().Contains("ground") && t.name.ToLower().Contains("base")) { groundBase = t; break; }
            if (groundBase == null) { Debug.LogError("[CoastTileSetup] GroundBase Tilemap not found."); return; }

            groundBase.ClearAllTiles();

            // Test A: 3x3 grass (0-2, 8-10)
            for (int y = 8; y <= 10; y++)
                for (int x = 0; x <= 2; x++)
                    groundBase.SetTile(new Vector3Int(x, y, 0), catalog.GetTile(1));

            // Test A: 3x3 sand (4-6, 8-10)
            for (int y = 8; y <= 10; y++)
                for (int x = 4; x <= 6; x++)
                    groundBase.SetTile(new Vector3Int(x, y, 0), catalog.GetTile(7));

            // Test A: 3x3 sea (8-10, 8-10)
            for (int y = 8; y <= 10; y++)
                for (int x = 8; x <= 10; x++)
                    groundBase.SetTile(new Vector3Int(x, y, 0), catalog.GetTile(15));

            // Test B: transition row (y=4)
            int[] row = { 1, 1, 1, 7, 15, 15, 15 };
            for (int x = 0; x < row.Length; x++)
                groundBase.SetTile(new Vector3Int(x, 4, 0), catalog.GetTile(row[x]));

            // Frame scene view on tiles
            var sv = UnityEditor.SceneView.lastActiveSceneView;
            if (sv != null)
            {
                sv.Frame(groundBase.localBounds, false);
                sv.Repaint();
            }

            EditorUtility.SetDirty(groundBase);
            Debug.Log("[CoastTileSetup] 3x3 test tiles placed.");
        }

        private static void CreateTileCatalog()
        {
            const string catalogPath = SpriteFolder + "/TileCatalog.asset";

            if (File.Exists(Path.Combine(Application.dataPath, "..", catalogPath)))
            {
                AssetDatabase.DeleteAsset(catalogPath);
            }

            var catalog = ScriptableObject.CreateInstance<TileCatalog>();
            AssetDatabase.CreateAsset(catalog, catalogPath);

            var so = new SerializedObject(catalog);
            var entriesProp = so.FindProperty("entries");
            entriesProp.ClearArray();

            for (int i = 1; i <= TileCount; i++)
            {
                entriesProp.InsertArrayElementAtIndex(i - 1);
                var elem = entriesProp.GetArrayElementAtIndex(i - 1);
                elem.FindPropertyRelative("tileId").intValue = i;
                var tileAsset = AssetDatabase.LoadAssetAtPath<TileBase>($"{SpriteFolder}/tile_{i}.asset");
                elem.FindPropertyRelative("tile").objectReferenceValue = tileAsset;
                elem.FindPropertyRelative("description").stringValue = $"tile_{i}";
            }

            so.ApplyModifiedProperties();
            EditorUtility.SetDirty(catalog);

            Debug.Log("[CoastTileSetup] TileCatalog created.");
        }
    }
}
