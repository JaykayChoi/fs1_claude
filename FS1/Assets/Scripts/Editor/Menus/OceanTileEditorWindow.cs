using System.IO;
using UnityEditor;
using UnityEngine;
using FS1.Core.Ocean;

namespace FS1.Editor
{
    /// <summary>
    /// Editor window for patching worldTilemap.bytes — sets rectangular tile regions
    /// to land (255) or sea (0) without touching any runtime code.
    /// Open via FS1 > Ocean > Edit Tiles.
    /// </summary>
    public sealed class OceanTileEditorWindow : EditorWindow
    {
        // Fixed land/sea byte values. Land threshold is 50 (WorldTilemapData.LandByteThreshold);
        // 255 and 0 are the canonical fully-land / fully-sea values used in the original map data.
        private const byte LandByte = 255;
        private const byte SeaByte = 0;

        // Path is relative to Application.dataPath (= FS1/Assets).
        private const string BytesRelPath = "Content/Ocean/Data/worldTilemap.bytes";

        private enum TileType { Land, Sea }

        // Default coords from the first use-case: 2x2 land at (772, 390).
        private int inputX = 772;
        private int inputY = 390;
        private int inputW = 2;
        private int inputH = 2;
        private TileType tileType = TileType.Land;

        private string statusMessage;
        private bool statusIsError;

        // Current tile readback state — populated by the "Read" button.
        private bool currentLoaded;
        private byte currentByte;

        [MenuItem("FS1/Ocean/Edit Tiles")]
        public static void Open()
        {
            var window = GetWindow<OceanTileEditorWindow>("Ocean Tile Editor");
            window.minSize = new Vector2(320f, 240f);
            window.Show();
        }

        private void OnGUI()
        {
            EditorGUILayout.LabelField("Ocean Tile Editor", EditorStyles.boldLabel);
            EditorGUILayout.LabelField(
                $"World: {WorldTilemapData.Columns}×{WorldTilemapData.Rows}  |  land = byte ≥ {WorldTilemapData.LandByteThreshold}",
                EditorStyles.miniLabel);
            EditorGUILayout.Space(8f);

            // ── Coordinate & size inputs ──────────────────────────────────────
            EditorGUI.BeginChangeCheck();

            inputX = EditorGUILayout.IntField($"X  (0 – {WorldTilemapData.Columns - 1})", inputX);
            inputY = EditorGUILayout.IntField($"Y  (0 – {WorldTilemapData.Rows - 1})", inputY);
            inputW = EditorGUILayout.IntField("Width", inputW);
            inputH = EditorGUILayout.IntField("Height", inputH);
            tileType = (TileType)EditorGUILayout.EnumPopup("Type", tileType);

            if (EditorGUI.EndChangeCheck())
            {
                // Invalidate readback when coordinates shift so stale values are not shown.
                currentLoaded = false;
                statusMessage = null;
            }

            EditorGUILayout.Space(6f);

            // ── Current tile readback ─────────────────────────────────────────
            if (GUILayout.Button("Read Current Tile at (X, Y)"))
            {
                ReadCurrentTile();
            }

            if (currentLoaded)
            {
                string label = currentByte >= WorldTilemapData.LandByteThreshold ? "land" : "sea";
                EditorGUILayout.LabelField($"  Current value at ({inputX}, {inputY}):  {currentByte}  ({label})");
            }

            EditorGUILayout.Space(8f);

            // ── Validation & Apply ────────────────────────────────────────────
            string error = Validate();
            if (error != null)
            {
                EditorGUILayout.HelpBox(error, MessageType.Error);
            }

            using (new EditorGUI.DisabledScope(error != null))
            {
                if (GUILayout.Button("Apply"))
                {
                    ApplyEdit();
                }
            }

            if (statusMessage != null)
            {
                EditorGUILayout.HelpBox(statusMessage, statusIsError ? MessageType.Error : MessageType.Info);
            }
        }

        /// <summary>Returns a human-readable error string, or null when inputs are valid.</summary>
        private string Validate()
        {
            if (inputW <= 0)
            {
                return "Width must be ≥ 1.";
            }

            if (inputH <= 0)
            {
                return "Height must be ≥ 1.";
            }

            if (inputX < 0 || inputX + inputW > WorldTilemapData.Columns)
            {
                return $"X range [{inputX}, {inputX + inputW - 1}] is outside [0, {WorldTilemapData.Columns - 1}].";
            }

            if (inputY < 0 || inputY + inputH > WorldTilemapData.Rows)
            {
                return $"Y range [{inputY}, {inputY + inputH - 1}] is outside [0, {WorldTilemapData.Rows - 1}].";
            }

            return null;
        }

        private void ReadCurrentTile()
        {
            string path = BytesPath();

            if (!File.Exists(path))
            {
                SetStatus($"File not found:\n{path}", isError: true);
                return;
            }

            byte[] data = File.ReadAllBytes(path);
            int idx = inputY * WorldTilemapData.Columns + inputX;

            if (idx < 0 || idx >= data.Length)
            {
                SetStatus("Index out of range — check coordinates.", isError: true);
                return;
            }

            currentByte = data[idx];
            currentLoaded = true;
            Repaint();
        }

        private void ApplyEdit()
        {
            string path = BytesPath();

            if (!File.Exists(path))
            {
                SetStatus($"File not found:\n{path}", isError: true);
                return;
            }

            byte[] data = File.ReadAllBytes(path);
            byte value = tileType == TileType.Land ? LandByte : SeaByte;
            int count = 0;

            for (int dy = 0; dy < inputH; dy++)
            {
                for (int dx = 0; dx < inputW; dx++)
                {
                    data[(inputY + dy) * WorldTilemapData.Columns + (inputX + dx)] = value;
                    count++;
                }
            }

            File.WriteAllBytes(path, data);

            // Notify Unity so the modified .bytes asset is re-imported before the next Play Mode.
            AssetDatabase.Refresh();

            currentLoaded = false;
            SetStatus($"Done: {count} tile(s) → {tileType} (byte = {value}).", isError: false);
        }

        private static string BytesPath()
        {
            return Path.Combine(Application.dataPath, BytesRelPath);
        }

        private void SetStatus(string message, bool isError)
        {
            statusMessage = message;
            statusIsError = isError;
            Repaint();
        }
    }
}
