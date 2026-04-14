using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;
using FS1.Cms;
using FS1.Game.Player;
using FS1.Game.World;
using FS1.Network;
using FS1.Network.Core;

namespace GameDebug
{
    /// <summary>
    /// In-game console toggled with the backtick (`) key.
    /// Provides commands for testing: teleport, tile info, etc.
    /// </summary>
    public sealed class ConsoleCommand : MonoBehaviour
    {
        private const int MaxOutputLines = 20;

        [SerializeField]
        private UIDocument uiDocument;

        private VisualElement root;
        private ScrollView outputView;
        private TextField inputField;
        private bool isOpen;

        public static bool IsOpen { get; private set; }
        private readonly List<string> outputLines = new List<string>();
        private bool prevBackquote;

        private void OnEnable()
        {
            if (uiDocument == null)
            {
                uiDocument = GetComponent<UIDocument>();
            }

            if (uiDocument == null)
            {
                return;
            }

            root = uiDocument.rootVisualElement.Q("console-command");
            outputView = uiDocument.rootVisualElement.Q<ScrollView>(
                "console-command__output");
            inputField = uiDocument.rootVisualElement.Q<TextField>(
                "console-command__input");

            if (inputField != null)
            {
                inputField.RegisterCallback<KeyDownEvent>(OnInputKeyDown);
            }

            // Block mouse wheel from reaching the game camera.
            root.RegisterCallback<WheelEvent>(evt =>
            {
                evt.StopPropagation();
            });

            SetVisible(false);
        }

        private void Update()
        {
            if (Keyboard.current == null)
            {
                return;
            }

            bool pressed = Keyboard.current.backquoteKey.isPressed;

            if (pressed && !prevBackquote)
            {
                Toggle();
            }

            prevBackquote = pressed;

            // Handle Enter key while console is open.
            if (isOpen && Keyboard.current.enterKey.wasPressedThisFrame)
            {
                SubmitInput();
            }
        }

        private void SubmitInput()
        {
            if (inputField == null)
            {
                return;
            }

            string command = inputField.value.Trim();
            if (command.Length > 0)
            {
                ExecuteCommand(command);
            }

            inputField.value = "";
            inputField.Focus();
        }

        private void Toggle()
        {
            isOpen = !isOpen;
            IsOpen = isOpen;
            SetVisible(isOpen);

            if (isOpen)
            {
                // Clear backtick character that was typed, then focus.
                inputField.schedule.Execute(() =>
                {
                    inputField.value = "";
                    inputField.Focus();
                });
                SetPlayerInputEnabled(false);
            }
            else
            {
                SetPlayerInputEnabled(true);
            }
        }

        private void SetVisible(bool visible)
        {
            if (root != null)
            {
                root.style.display = visible
                    ? DisplayStyle.Flex
                    : DisplayStyle.None;
            }
        }

        private void OnInputKeyDown(KeyDownEvent evt)
        {
            if (evt.keyCode == KeyCode.Return
                || evt.keyCode == KeyCode.KeypadEnter)
            {
                string command = inputField.value.Trim();
                if (!string.IsNullOrEmpty(command))
                {
                    ExecuteCommand(command);
                    inputField.value = "";
                }

                evt.StopPropagation();
                evt.PreventDefault();
                inputField.Focus();
            }

            if (evt.keyCode == KeyCode.BackQuote)
            {
                evt.StopPropagation();
                evt.PreventDefault();
            }
        }

        private void ExecuteCommand(string input)
        {
            Log($"> {input}");
            string[] parts = input.Split(' ');
            string cmd = parts[0].ToLowerInvariant();

            switch (cmd)
            {
                case "help":
                    CmdHelp();
                    break;
                case "move":
                    CmdMove(parts);
                    break;
                case "infotile":
                    CmdInfoTile();
                    break;
                case "unlimitzoom":
                    CmdUnlimitZoom();
                    break;
                case "speed":
                    CmdSpeed(parts);
                    break;
                case "grid":
                    CmdGrid();
                    break;
                case "cheat":
                    _ = CmdCheatAsync(parts);
                    break;
                default:
                    Log($"Unknown command: {cmd}. Type 'help'.");
                    break;
            }
        }

        private void CmdHelp()
        {
            Log("=== Console Commands ===");
            Log("help                           - Show this help");
            Log("move <x> <y>                   - Teleport to tile (x, y)");
            Log("infotile                       - Show current tile info");
            Log("unlimitzoom                    - Remove zoom-out limit");
            Log("speed <value>                  - Set player move speed");
            Log("grid                           - Toggle tile grid overlay");
            Log("cheat item <no> <amount> [lv]  - Give stack item");
            Log("cheat uitem <no>               - Give unique item");
        }

        private void CmdMove(string[] parts)
        {
            if (parts.Length < 3
                || !int.TryParse(parts[1], out int x)
                || !int.TryParse(parts[2], out int y))
            {
                Log("Usage: move <x> <y>");
                return;
            }

            PlayerController player = FindPlayer();
            if (player == null)
            {
                Log("Player not found.");
                return;
            }

            player.transform.position =
                new Vector3(x + 0.5f, y, 0f);
            Log($"Teleported to ({x}, {y})");
        }

        private void CmdUnlimitZoom()
        {
            var cam = FindAnyObjectByType<FS1.Game.Camera.CameraFollow>();
            if (cam == null)
            {
                Log("CameraFollow not found.");
                return;
            }

            var field = cam.GetType().GetField(
                "maxZoom",
                System.Reflection.BindingFlags.NonPublic
                | System.Reflection.BindingFlags.Instance);

            if (field != null)
            {
                field.SetValue(cam, 200f);
                Log("Zoom limit removed (maxZoom=200).");
            }
            else
            {
                Log("Could not find maxZoom field.");
            }
        }

        private void CmdSpeed(string[] parts)
        {
            if (parts.Length < 2
                || !float.TryParse(parts[1], out float speed))
            {
                Log("Usage: speed <value>");
                return;
            }

            PlayerController player = FindPlayer();
            if (player == null)
            {
                Log("Player not found.");
                return;
            }

            var field = player.GetType().GetField(
                "moveSpeed",
                System.Reflection.BindingFlags.NonPublic
                | System.Reflection.BindingFlags.Instance);

            if (field != null)
            {
                field.SetValue(player, speed);
                Log($"Player move speed set to {speed}.");
            }
            else
            {
                Log("Could not find moveSpeed field.");
            }
        }

        private GameObject gridOverlay;

        private void CmdGrid()
        {
            if (gridOverlay != null)
            {
                Object.Destroy(gridOverlay);
                gridOverlay = null;
                Log("Grid overlay OFF");
                return;
            }

            IslandTilemapBuilder builder =
                FindAnyObjectByType<IslandTilemapBuilder>();
            if (builder == null)
            {
                Log("Builder not found.");
                return;
            }

            var wField = builder.GetType().GetField(
                "islandWidth",
                System.Reflection.BindingFlags.NonPublic
                | System.Reflection.BindingFlags.Instance);
            var hField = builder.GetType().GetField(
                "islandHeight",
                System.Reflection.BindingFlags.NonPublic
                | System.Reflection.BindingFlags.Instance);

            int mapW = (int)wField.GetValue(builder);
            int mapH = (int)hField.GetValue(builder);
            int halfW = mapW / 2;
            int halfH = mapH / 2;

            gridOverlay = new GameObject("DebugGridOverlay");
            var lr = gridOverlay.AddComponent<LineRenderer>();
            lr.material = new Material(Shader.Find("Sprites/Default"));
            lr.startColor = new Color(1f, 1f, 1f, 0.15f);
            lr.endColor = new Color(1f, 1f, 1f, 0.15f);
            lr.startWidth = 0.02f;
            lr.endWidth = 0.02f;
            lr.sortingLayerName = "Objects";
            lr.sortingOrder = 9999;

            // Build grid lines as positions
            var positions = new System.Collections.Generic.List<Vector3>();
            float minX = -halfW;
            float maxX = mapW - halfW;
            float minY = -halfH;
            float maxY = mapH - halfH;

            // Horizontal lines (zigzag pattern to draw all in one LineRenderer)
            for (int y = 0; y <= mapH; y++)
            {
                float wy = y - halfH;
                if (y % 2 == 0)
                {
                    positions.Add(new Vector3(minX, wy, 0));
                    positions.Add(new Vector3(maxX, wy, 0));
                }
                else
                {
                    positions.Add(new Vector3(maxX, wy, 0));
                    positions.Add(new Vector3(minX, wy, 0));
                }
            }

            // Vertical lines
            for (int x = 0; x <= mapW; x++)
            {
                float wx = x - halfW;
                if (x % 2 == 0)
                {
                    positions.Add(new Vector3(wx, minY, 0));
                    positions.Add(new Vector3(wx, maxY, 0));
                }
                else
                {
                    positions.Add(new Vector3(wx, maxY, 0));
                    positions.Add(new Vector3(wx, minY, 0));
                }
            }

            lr.positionCount = positions.Count;
            lr.SetPositions(positions.ToArray());

            Log($"Grid overlay ON ({mapW}x{mapH} tiles)");
        }

        private void CmdInfoTile()
        {
            PlayerController player = FindPlayer();
            if (player == null)
            {
                Log("Player not found.");
                return;
            }

            Vector3 pos = player.transform.position;
            int tx = Mathf.FloorToInt(pos.x);
            int ty = Mathf.FloorToInt(pos.y);

            string info = $"Tile ({tx}, {ty})";

            PassabilityManager pm = PassabilityManager.Instance;
            if (pm != null)
            {
                info += $" | blocked={pm.IsBlocked(tx, ty)}";
            }

            IslandTilemapBuilder builder =
                FindAnyObjectByType<IslandTilemapBuilder>();
            if (builder != null && builder.FeatureIslandData != null)
            {
                IslandData data = builder.FeatureIslandData;
                int halfW = data.Width / 2;
                int halfH = data.Height / 2;
                int dx = tx + halfW;
                int dy = ty + halfH;

                if (dx >= 0 && dx < data.Width
                    && dy >= 0 && dy < data.Height)
                {
                    ZoneType zone = data.GetZone(dx, dy);
                    TileType tile = data.GetTile(dx, dy);
                    info += $" | zone={zone} tile={tile}";
                }
            }

            Log(info);
        }

        private async Task CmdCheatAsync(string[] parts)
        {
            if (parts.Length < 2)
            {
                Log("Usage: cheat item <no> <amount> [lv] | cheat uitem <no>");
                return;
            }

            switch (parts[1].ToLowerInvariant())
            {
                case "item":
                    await CmdCheatItem(parts);
                    break;
                case "uitem":
                    await CmdCheatUItem(parts);
                    break;
                default:
                    Log($"Unknown cheat sub-command: {parts[1]}. Use: item, uitem");
                    break;
            }
        }

        private async Task CmdCheatItem(string[] parts)
        {
            if (parts.Length < 4
                || !int.TryParse(parts[2], out int no)
                || !long.TryParse(parts[3], out long amount))
            {
                Log("Usage: cheat item <no> <amount> [lv]");
                return;
            }

            int lv = 0;
            if (parts.Length >= 5 && !int.TryParse(parts[4], out lv))
            {
                Log("Usage: cheat item <no> <amount> [lv]");
                return;
            }

            var response = await ClientNetwork.Instance.ReqCheatItem(no, amount, lv);
            if (response.IsSuccess)
            {
                var items = response.Data.Reward?.OkItemStatus;
                if (items != null && items.Count > 0)
                {
                    foreach (var item in items)
                        Log($"  +item No={item.No} Amount={item.Amount} Lv={item.Lv}");
                }
                else
                {
                    Log("cheat item OK");
                }
            }
        }

        private async Task CmdCheatUItem(string[] parts)
        {
            if (parts.Length < 3 || !int.TryParse(parts[2], out int no))
            {
                Log("Usage: cheat uitem <no>");
                return;
            }

            var response = await ClientNetwork.Instance.ReqCheatNewUniqueItem(no);
            if (response.IsSuccess)
            {
                var items = response.Data.ItemStatus;
                if (items != null && items.Count > 0)
                {
                    foreach (var item in items)
                        Log($"  +uitem No={item.No} Id={item.Id}");
                }
                else
                {
                    Log("cheat uitem OK");
                }
            }
        }

        private void Log(string message)
        {
            outputLines.Add(message);
            while (outputLines.Count > MaxOutputLines)
            {
                outputLines.RemoveAt(0);
            }

            UnityEngine.Debug.Log($"[ConsoleCommand] {message}");
            RefreshOutput();
        }

        private void RefreshOutput()
        {
            if (outputView == null)
            {
                return;
            }

            outputView.Clear();
            foreach (string line in outputLines)
            {
                var label = new Label(line);
                outputView.Add(label);
            }

            outputView.schedule.Execute(
                () => outputView.scrollOffset =
                    new Vector2(0, float.MaxValue));
        }

        private static PlayerController FindPlayer()
        {
            return FindAnyObjectByType<PlayerController>();
        }

        private static void SetPlayerInputEnabled(bool enabled)
        {
            PlayerController player = FindPlayer();
            if (player == null)
            {
                return;
            }

            var playerInput = player.GetComponent<PlayerInput>();
            if (playerInput != null)
            {
                if (enabled)
                {
                    playerInput.ActivateInput();
                }
                else
                {
                    playerInput.DeactivateInput();
                }
            }
        }
    }
}
