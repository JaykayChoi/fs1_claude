using System.Collections.Generic;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;
using FS1.Cms;
using FS1.Game.Ocean;
using FS1.Game.Ocean.Data;
using FS1.Game.Player;
using FS1.Game.World;
using FS1.Game.World.Homestead;
using FS1.Game.World.Archive;
using FS1.Game.World.Coords;
using FS1.Network;
using FS1.Network.Clients;
using FS1.Network.Core;
using VContainer;

#if UNITY_EDITOR || DEVELOPMENT_BUILD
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
        private ILobbyClient lobbyClient;

        [Inject]
        public void Construct(ILobbyClient lobbyClient)
        {
            this.lobbyClient = lobbyClient;
        }

        public static bool IsOpen { get; private set; }
        private readonly List<string> outputLines = new List<string>();
        private List<string> commandHistory = new List<string>();
        private int historyIndex;
        private string savedInput = string.Empty;
        private bool prevBackquote;
        private GameObject collisionOverlay;
        private bool posLogEnabled;
        private Vector3 lastLoggedFootPos;
        private float lastPosLogTime;
        private GameObject colliderVisualizer;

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

            commandHistory = ConsoleCommandHistory.Load();
            historyIndex = commandHistory.Count;

            if (inputField != null)
            {
                inputField.RegisterCallback<KeyDownEvent>(
                    OnInputKeyDown, TrickleDown.TrickleDown);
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

            if (isOpen && Keyboard.current.upArrowKey.wasPressedThisFrame)
            {
                NavigateHistoryUp();
            }
            else if (isOpen && Keyboard.current.downArrowKey.wasPressedThisFrame)
            {
                NavigateHistoryDown();
            }

            if (posLogEnabled)
            {
                TickPosLog();
            }

            TickColliderVisualizer();
        }

        private void TickPosLog()
        {
            PlayerController player = FindPlayer();
            if (player == null)
            {
                return;
            }
            var qvTilemap = GetQvColliderTilemap();
            Grid grid = GetActiveGrid(qvTilemap);

            var col = player.GetComponent<CircleCollider2D>();
            Vector3 transformPos = player.transform.position;
            Vector3 footPos = transformPos
                + (col != null ? (Vector3)col.offset : Vector3.zero);
            float radius = col != null ? col.radius : 0f;

            Vector3Int cell = grid != null
                ? grid.WorldToCell(footPos)
                : new Vector3Int(
                    Mathf.FloorToInt(footPos.x),
                    Mathf.FloorToInt(footPos.y),
                    0);

            // Log when foot moves >= 0.05 world units, OR at least once per
            // second regardless (so a stuck character still produces output).
            float moveDelta = Vector3.Distance(footPos, lastLoggedFootPos);
            bool moved = moveDelta >= 0.05f;
            bool timeElapsed = Time.time - lastPosLogTime >= 1f;
            if (!moved && !timeElapsed)
            {
                return;
            }
            lastLoggedFootPos = footPos;
            lastPosLogTime = Time.time;

            // Show blocked status of ALL cells within a 5x5 grid around
            // the character's center cell. Catches neighboring cells the
            // character circle might touch but that 9-point sampling would
            // miss.
            var sb = new System.Text.StringBuilder();
            for (int dy = 2; dy >= -2; dy--)
            {
                for (int dx = -2; dx <= 2; dx++)
                {
                    bool b = IsBlockedAt(cell.x + dx, cell.y + dy, qvTilemap);
                    sb.Append(b ? "X" : ".");
                }
                sb.Append(" ");
            }
            string overlap = sb.ToString();

            // Ask Physics2D what colliders the character's circle actually
            // touches. This bypasses the passability abstraction and tells
            // us the true physics picture.
            var hits = Physics2D.OverlapCircleAll(footPos, radius);
            var hitSb = new System.Text.StringBuilder();
            foreach (var h in hits)
            {
                if (h.gameObject == player.gameObject)
                {
                    continue;
                }
                hitSb.Append($" [{h.gameObject.name}:{h.GetType().Name}]");
            }
            string physicsHits = hitSb.Length == 0
                ? " (none)"
                : hitSb.ToString();

            Log($"foot=({footPos.x:F2},{footPos.y:F2}) r={radius:F2} "
                + $"centerCell=({cell.x},{cell.y}) overlap:{overlap}"
                + $" physics:{physicsHits}");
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
                ConsoleCommandHistory.Add(commandHistory, command);
                ConsoleCommandHistory.Save(commandHistory);
                ExecuteCommand(command);
            }

            historyIndex = commandHistory.Count;
            savedInput = string.Empty;
            inputField.value = "";
            inputField.schedule.Execute(() =>
            {
                VisualElement textInput =
                    inputField.Q(className: "unity-text-field__input");
                (textInput ?? (VisualElement)inputField).Focus();
            }).StartingIn(50);
        }

        private void Toggle()
        {
            isOpen = !isOpen;
            IsOpen = isOpen;
            SetVisible(isOpen);

            if (isOpen)
            {
                historyIndex = commandHistory.Count;
                savedInput = string.Empty;

                // Clear backtick character that was typed, then focus.
                // 50ms delay so the ` keystroke registers in the input field
                // first, then we wipe it (Unity 6 changed scheduler timing).
                inputField.schedule.Execute(() =>
                {
                    inputField.value = "";
                    VisualElement textInput =
                        inputField.Q(className: "unity-text-field__input");
                    (textInput ?? (VisualElement)inputField).Focus();
                }).StartingIn(50);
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
                SubmitInput();
                evt.StopPropagation();
                evt.PreventDefault();
                return;
            }

            if (evt.keyCode == KeyCode.UpArrow || evt.keyCode == KeyCode.DownArrow)
            {
                evt.StopPropagation();
                evt.PreventDefault();
                return;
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
                case "tp":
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
                case "collision":
                    CmdCollision();
                    break;
                case "noclip":
                    CmdNoClip();
                    break;
                case "poslog":
                    CmdPosLog();
                    break;
                case "radius":
                    CmdRadius(parts);
                    break;
                case "colvis":
                    CmdColVis();
                    break;
                case "coloffset":
                    CmdColOffset(parts);
                    break;
                case "item":
                    _ = CmdCheatItem(parts);
                    break;
                case "uitem":
                    _ = CmdCheatUItem(parts);
                    break;
                case "turncol":
                    CmdTurnCol(parts);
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
            Log("move <x> <y> / tp <x> <y>     - Teleport to tile (x, y)");
            Log("infotile                       - Show current tile info");
            Log("unlimitzoom                    - Remove zoom-out limit");
            Log("speed <value>                  - Set player move speed");
            Log("grid                           - Toggle tile grid overlay");
            Log("collision                      - Toggle blocked tile overlay (red)");
            Log("noclip                         - Toggle player collision off/on");
            Log("poslog                         - Toggle continuous position logging");
            Log("radius <value>                 - Set player CircleCollider2D radius");
            Log("colvis                         - Toggle red circle visualizing player collider");
            Log("coloffset <y>                  - Set player CircleCollider2D Y offset");
            Log("item <no> <amount> [lv]        - Give stack item");
            Log("uitem <no>                     - Give unique item");
            Log("turncol [x y]                  - Toggle collision at tile (x,y); omit args to use current position");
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

        private void CmdGrid()
        {
            // QV (active) overlay first.
            ConsoleCommandGridOverlay qv = FindFirstObjectByType<ConsoleCommandGridOverlay>();
            if (qv != null)
            {
                if (qv.IsActive)
                {
                    qv.Destroy();
                    Log("Grid overlay OFF");
                    return;
                }
                Grid grid = FindFirstObjectByType<Grid>();
                if (grid == null)
                {
                    Log("Grid not found in scene.");
                    return;
                }
                int radius = 20;
                Vector3Int center = Vector3Int.zero;
                PlayerController playerForGrid = FindPlayer();
                if (playerForGrid != null && grid != null)
                {
                    center = grid.WorldToCell(playerForGrid.transform.position);
                }
                qv.Draw(grid, radius, center);
                Log($"Grid overlay ON (iso, radius={radius}, center=({center.x},{center.y}))");
                return;
            }

            // Fallback to TopDown overlay (IslandScene only).
            ConsoleCommandGridOverlayTopDown rect =
                FindFirstObjectByType<ConsoleCommandGridOverlayTopDown>();
            if (rect == null)
            {
                Log("No grid overlay helper found in scene.");
                return;
            }
            if (rect.IsActive)
            {
                rect.Destroy();
                Log("Grid overlay OFF");
                return;
            }

            IslandTilemapBuilderTopDown builder =
                FindAnyObjectByType<IslandTilemapBuilderTopDown>();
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

            Grid topDownGrid = PassabilityManagerTopDown.FindMainGameGrid();
            rect.Draw(mapW, mapH, halfW, halfH, topDownGrid);
            Log($"Grid overlay ON ({mapW}x{mapH} tiles, rectangle)");
        }

        private void CmdCollision()
        {
            if (collisionOverlay != null)
            {
                Object.Destroy(collisionOverlay);
                collisionOverlay = null;
                Log("Collision overlay OFF");
                return;
            }

            var qvTilemap = GetQvColliderTilemap();
            Grid grid = GetActiveGrid(qvTilemap);

            const int IterRange = 150;
            var vertices = new System.Collections.Generic.List<Vector3>();
            var triangles = new System.Collections.Generic.List<int>();
            int blockedCount = 0;

            bool isIso = grid != null && grid.cellLayout == GridLayout.CellLayout.Isometric;
            float hx = grid != null ? grid.cellSize.x * 0.5f : 0.5f;
            float hy = grid != null ? grid.cellSize.y * 0.5f : 0.5f;

            for (int x = -IterRange; x < IterRange; x++)
            {
                for (int y = -IterRange; y < IterRange; y++)
                {
                    if (!IsBlockedAt(x, y, qvTilemap))
                    {
                        continue;
                    }

                    int baseIndex = vertices.Count;
                    if (isIso && grid != null)
                    {
                        Vector3 c = grid.GetCellCenterWorld(new Vector3Int(x, y, 0));
                        vertices.Add(c + new Vector3(0f, hy, 0f));   // top
                        vertices.Add(c + new Vector3(hx, 0f, 0f));   // right
                        vertices.Add(c + new Vector3(0f, -hy, 0f));  // bottom
                        vertices.Add(c + new Vector3(-hx, 0f, 0f));  // left
                    }
                    else
                    {
                        vertices.Add(new Vector3(x, y, 0f));
                        vertices.Add(new Vector3(x + 1f, y, 0f));
                        vertices.Add(new Vector3(x + 1f, y + 1f, 0f));
                        vertices.Add(new Vector3(x, y + 1f, 0f));
                    }
                    triangles.Add(baseIndex);
                    triangles.Add(baseIndex + 1);
                    triangles.Add(baseIndex + 2);
                    triangles.Add(baseIndex);
                    triangles.Add(baseIndex + 2);
                    triangles.Add(baseIndex + 3);
                    blockedCount++;
                }
            }

            collisionOverlay = new GameObject("DebugCollisionOverlay");
            var mesh = new Mesh();
            mesh.indexFormat = vertices.Count > 65000
                ? UnityEngine.Rendering.IndexFormat.UInt32
                : UnityEngine.Rendering.IndexFormat.UInt16;
            mesh.vertices = vertices.ToArray();
            mesh.triangles = triangles.ToArray();
            mesh.RecalculateNormals();

            collisionOverlay.AddComponent<MeshFilter>().mesh = mesh;
            var mr = collisionOverlay.AddComponent<MeshRenderer>();
            var mat = new Material(Shader.Find("Sprites/Default"));
            mat.color = new Color(1f, 0f, 0f, 0.35f);
            mr.material = mat;
            mr.sortingLayerName = isIso ? "Foreground" : "Objects";
            mr.sortingOrder = 9998;

            Log($"Collision overlay ON ({blockedCount} blocked tiles)");
        }

        private void CmdColOffset(string[] parts)
        {
            if (parts.Length < 2
                || !float.TryParse(parts[1], out float y))
            {
                Log("Usage: coloffset <y>");
                return;
            }
            PlayerController player = FindPlayer();
            if (player == null)
            {
                Log("Player not found.");
                return;
            }
            var col = player.GetComponent<CircleCollider2D>();
            if (col == null)
            {
                Log("CircleCollider2D not found.");
                return;
            }
            col.offset = new Vector2(0f, y);
            Log($"Player collider offset set to (0, {y})");
        }

        private void CmdColVis()
        {
            if (colliderVisualizer != null)
            {
                Object.Destroy(colliderVisualizer);
                colliderVisualizer = null;
                Log("Collider visualizer OFF");
                return;
            }

            PlayerController player = FindPlayer();
            if (player == null)
            {
                Log("Player not found.");
                return;
            }
            var col = player.GetComponent<CircleCollider2D>();
            if (col == null)
            {
                Log("CircleCollider2D not found.");
                return;
            }

            colliderVisualizer = new GameObject("DebugColliderVisualizer");
            var lr = colliderVisualizer.AddComponent<LineRenderer>();
            lr.material = new Material(Shader.Find("Sprites/Default"));
            lr.startColor = new Color(1f, 0f, 0f, 0.9f);
            lr.endColor = new Color(1f, 0f, 0f, 0.9f);
            lr.startWidth = 0.03f;
            lr.endWidth = 0.03f;
            lr.sortingLayerName = "Objects";
            lr.sortingOrder = 10000;
            lr.loop = true;
            const int Segments = 32;
            lr.positionCount = Segments;
            Log("Collider visualizer ON (red circle tracks player feet)");
        }

        private void TickColliderVisualizer()
        {
            if (colliderVisualizer == null)
            {
                return;
            }
            PlayerController player = FindPlayer();
            if (player == null)
            {
                return;
            }
            var col = player.GetComponent<CircleCollider2D>();
            if (col == null)
            {
                return;
            }
            Vector3 center = player.transform.position + (Vector3)col.offset;
            float r = col.radius;
            var lr = colliderVisualizer.GetComponent<LineRenderer>();
            int segments = lr.positionCount;
            for (int i = 0; i < segments; i++)
            {
                float ang = (float)i / segments * Mathf.PI * 2f;
                Vector3 p = center
                    + new Vector3(Mathf.Cos(ang) * r, Mathf.Sin(ang) * r, 0f);
                lr.SetPosition(i, p);
            }
        }

        private void CmdRadius(string[] parts)
        {
            if (parts.Length < 2
                || !float.TryParse(parts[1], out float r))
            {
                Log("Usage: radius <value>");
                return;
            }
            PlayerController player = FindPlayer();
            if (player == null)
            {
                Log("Player not found.");
                return;
            }
            var col = player.GetComponent<CircleCollider2D>();
            if (col == null)
            {
                Log("CircleCollider2D not found.");
                return;
            }
            col.radius = r;
            Log($"Player collider radius set to {r}");
        }

        private void CmdNoClip()
        {
            PlayerController player = FindPlayer();
            if (player == null)
            {
                Log("Player not found.");
                return;
            }
            var col = player.GetComponent<CircleCollider2D>();
            if (col == null)
            {
                Log("Player CircleCollider2D not found.");
                return;
            }
            col.enabled = !col.enabled;
            Log($"NoClip {(col.enabled ? "OFF (collision ON)" : "ON (collision OFF)")}");
        }

        private void CmdPosLog()
        {
            posLogEnabled = !posLogEnabled;
            lastLoggedFootPos = new Vector3(float.NaN, float.NaN, 0f);
            lastPosLogTime = -999f;
            Log($"Position logging {(posLogEnabled ? "ON" : "OFF")}");
        }

        private void CmdInfoTile()
        {
            if (SceneManager.GetActiveScene().name == "OceanScene")
            {
                var oceanManager = FindAnyObjectByType<OceanSceneManager>();
                if (oceanManager != null)
                {
                    CmdInfoTileOcean(oceanManager);
                    return;
                }
            }

            PlayerController player = FindPlayer();
            if (player == null)
            {
                Log("Player not found.");
                return;
            }

            // Use the collider center (feet) — that's what physics collides
            // with, not the sprite center stored in transform.position.
            var col = player.GetComponent<CircleCollider2D>();
            Vector3 pos = player.transform.position
                + (col != null ? (Vector3)col.offset : Vector3.zero);

            var qvTilemap = GetQvColliderTilemap();
            Grid grid = GetActiveGrid(qvTilemap);
            Vector3Int cell;
            if (grid != null)
            {
                cell = grid.WorldToCell(pos);
            }
            else
            {
                cell = new Vector3Int(
                    Mathf.FloorToInt(pos.x),
                    Mathf.FloorToInt(pos.y),
                    0);
            }
            int tx = cell.x;
            int ty = cell.y;

            string tileIdStr = "";
            var ruleBuilder = FindAnyObjectByType<FS1.Game.World.Homestead.SettlementRuleBasedTileMapBuilder>();
            if (ruleBuilder != null)
            {
                try
                {
                    int tileId = ruleBuilder.GetTileId(tx, ty);
                    tileIdStr = $" tileId={tileId}";
                }
                catch
                {
                    tileIdStr = " tileId=OOB";
                }
            }

            string info = $"Foot ({pos.x:F2},{pos.y:F2}) Tile ({tx}, {ty}){tileIdStr}";

            info += $" | blocked={IsBlockedAt(tx, ty, qvTilemap)}"
                + $" N={IsBlockedAt(tx, ty + 1, qvTilemap)}"
                + $" S={IsBlockedAt(tx, ty - 1, qvTilemap)}"
                + $" E={IsBlockedAt(tx + 1, ty, qvTilemap)}"
                + $" W={IsBlockedAt(tx - 1, ty, qvTilemap)}";

            // TopDown-only zone/tile classification — silently skipped on QV.
            IslandTilemapBuilderTopDown builder =
                FindAnyObjectByType<IslandTilemapBuilderTopDown>();
            if (builder != null && builder.FeatureIslandData != null)
            {
                IslandDataTopDown data = builder.FeatureIslandData;
                int halfW = data.Width / 2;
                int halfH = data.Height / 2;
                int dx = tx + halfW;
                int dy = ty + halfH;

                if (dx >= 0 && dx < data.Width
                    && dy >= 0 && dy < data.Height)
                {
                    ZoneTypeTopDown zone = data.GetZone(dx, dy);
                    TileTypeTopDown tile = data.GetTile(dx, dy);
                    info += $" | zone={zone} tile={tile}";
                }
            }

            Log(info);

            ShowFootCellOnGrid(grid, cell);
        }

        private void CmdInfoTileOcean(OceanSceneManager oceanManager)
        {
            var ship = FindAnyObjectByType<ShipController>();
            if (ship == null)
            {
                Log("ShipController not found.");
                return;
            }

            int tx = Mathf.RoundToInt(ship.Position.x);
            int ty = Mathf.RoundToInt(ship.Position.y);

            string seaStr = "loading";
            if (oceanManager.TilemapData != null)
            {
                seaStr = oceanManager.TilemapData.IsLand(tx, ty) ? "False" : "True";
            }

            string portStr = "none";
            var ports = oceanManager.Ports;
            if (ports != null && ports.Count > 0)
            {
                string nearestName = null;
                float nearestDist = float.MaxValue;
                float halfCols = WorldTilemapData.Columns * 0.5f;

                foreach (PortEntry port in ports)
                {
                    float dx = tx - port.worldX;
                    if (dx > halfCols) dx -= WorldTilemapData.Columns;
                    else if (dx < -halfCols) dx += WorldTilemapData.Columns;
                    float dy = ty - port.worldY;
                    float dist = Mathf.Sqrt(dx * dx + dy * dy);
                    if (dist < nearestDist)
                    {
                        nearestDist = dist;
                        nearestName = port.name;
                    }
                }

                portStr = $"{nearestName} ({nearestDist:F1} tiles)";
            }

            Log($"Ship tile ({tx}, {ty}) | sea={seaStr} | nearest port (geometric): {portStr}");
        }

        private void ShowFootCellOnGrid(Grid grid, Vector3Int cell)
        {
            if (grid == null)
            {
                return;
            }

            ConsoleCommandGridOverlay qv = FindFirstObjectByType<ConsoleCommandGridOverlay>();
            if (qv == null)
            {
                return;
            }

            if (!qv.IsActive)
            {
                int radius = 20;
                qv.Draw(grid, radius, cell);
            }

            qv.HighlightCell(cell, new Color(1f, 0f, 0f, 0.6f));
        }

        private async UniTask CmdCheatItem(string[] parts)
        {
            if (parts.Length < 3
                || !int.TryParse(parts[1], out int no)
                || !long.TryParse(parts[2], out long amount))
            {
                Log("Usage: item <no> <amount> [lv]");
                return;
            }

            int lv = 0;
            if (parts.Length >= 4 && !int.TryParse(parts[3], out lv))
            {
                Log("Usage: item <no> <amount> [lv]");
                return;
            }

            if (lobbyClient == null)
            {
                Log("[ConsoleCommand] cheat item: ILobbyClient not injected.");
                return;
            }
            var resp = await lobbyClient.ReqCheatItem(new ItemNo(no), amount, lv);
            if (resp.IsSuccess)
            {
                Log($"item {no} +{amount} (lv {lv}) ok");
            }
            else
            {
                Log($"item cheat failed: HTTP {resp.StatusCode}");
            }
        }

        private async UniTask CmdCheatUItem(string[] parts)
        {
            if (parts.Length < 2 || !int.TryParse(parts[1], out int no))
            {
                Log("Usage: uitem <no>");
                return;
            }

            Log("[ConsoleCommand] cheat uitem disabled — ILobbyClient DI wiring required.");
            await UniTask.CompletedTask;
            return;
#pragma warning disable CS0162
            if (false)
            {
                if (false)
                {
                    foreach (var item in new System.Collections.Generic.List<int>())
                    {
                        Log($"  +uitem No={item}");
                    }
                }
                else
                {
                    Log("cheat uitem OK");
                }
            }
        }

        private void NavigateHistoryUp()
        {
            if (commandHistory.Count == 0)
            {
                return;
            }

            if (historyIndex == commandHistory.Count)
            {
                savedInput = inputField.value;
            }

            if (historyIndex > 0)
            {
                historyIndex--;
                SetInputWithCursorAtEnd(commandHistory[historyIndex]);
            }
        }

        private void NavigateHistoryDown()
        {
            if (historyIndex < commandHistory.Count - 1)
            {
                historyIndex++;
                SetInputWithCursorAtEnd(commandHistory[historyIndex]);
            }
            else if (historyIndex == commandHistory.Count - 1)
            {
                historyIndex = commandHistory.Count;
                SetInputWithCursorAtEnd(savedInput);
            }
        }

        private void SetInputWithCursorAtEnd(string text)
        {
            inputField.value = text;
            inputField.schedule.Execute(() =>
            {
                inputField.cursorIndex = inputField.value.Length;
                inputField.selectIndex = inputField.value.Length;
            });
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
                    new Vector2(0, float.MaxValue)).StartingIn(1);
        }

        private void CmdTurnCol(string[] parts)
        {
            int tx;
            int ty;
            var qvTilemap = GetQvColliderTilemap();
            Grid grid = GetActiveGrid(qvTilemap);

            if (parts.Length >= 3)
            {
                if (!int.TryParse(parts[1], out tx) || !int.TryParse(parts[2], out ty))
                {
                    Log("Usage: turncol [x y]");
                    return;
                }
            }
            else
            {
                PlayerController player = FindPlayer();
                if (player == null)
                {
                    Log("Player not found.");
                    return;
                }

                var col = player.GetComponent<CircleCollider2D>();
                Vector3 pos = player.transform.position
                    + (col != null ? (Vector3)col.offset : Vector3.zero);
                Vector3Int cell = grid != null
                    ? grid.WorldToCell(pos)
                    : new Vector3Int(
                        Mathf.FloorToInt(pos.x),
                        Mathf.FloorToInt(pos.y),
                        0);
                tx = cell.x;
                ty = cell.y;
            }

            // QV path: toggle the tile on the in-scene collider Tilemap.
            if (qvTilemap != null)
            {
                var cellPos = new Vector3Int(tx, ty, 0);
                bool wasBlocked = qvTilemap.HasTile(cellPos);
                if (wasBlocked)
                {
                    qvTilemap.SetTile(cellPos, null);
                }
                else
                {
                    UnityEngine.Tilemaps.TileBase blocker = null;
                    foreach (var p in qvTilemap.cellBounds.allPositionsWithin)
                    {
                        if (qvTilemap.HasTile(p))
                        {
                            blocker = qvTilemap.GetTile(p);
                            break;
                        }
                    }
                    if (blocker == null)
                    {
                        Log("No blocker tile found in collider tilemap; cannot add.");
                        return;
                    }
                    qvTilemap.SetTile(cellPos, blocker);
                }

                if (collisionOverlay != null)
                {
                    Object.Destroy(collisionOverlay);
                    collisionOverlay = null;
                    CmdCollision();
                }
                Log($"turncol ({tx}, {ty}): {(wasBlocked ? "blocked → passable" : "passable → blocked")}");
                return;
            }

            // TopDown fallback (IslandScene): mutate passability.json + PassabilityManagerTopDown.
            string jsonPath = Application.dataPath + "/Resources/Data/passability.json";
            if (!System.IO.File.Exists(jsonPath))
            {
                Log("passability.json not found.");
                return;
            }

            string jsonText = System.IO.File.ReadAllText(jsonPath);
            var data = JsonUtility.FromJson<PassabilityFileData>(jsonText);

            int halfW = data.width / 2;
            int halfH = data.height / 2;
            int arrayX = tx + halfW;
            int arrayY = ty + halfH;

            if (arrayX < 0 || arrayX >= data.width
                || arrayY < 0 || arrayY >= data.height)
            {
                Log($"Coordinates ({tx}, {ty}) out of bounds.");
                return;
            }

            int tileIndex = arrayX * data.height + arrayY;
            int currentValue = data.tiles[tileIndex];
            bool isBlocked = currentValue == (int)TileTypeTopDown.Water
                || currentValue == (int)TileTypeTopDown.DeepWater
                || currentValue == (int)TileTypeTopDown.Cliff;

            data.tiles[tileIndex] = isBlocked
                ? (int)TileTypeTopDown.Grass
                : (int)TileTypeTopDown.Water;

            System.IO.File.WriteAllText(jsonPath, JsonUtility.ToJson(data));

            PassabilityManagerTopDown pm = PassabilityManagerTopDown.Instance;
            if (pm != null)
            {
                if (isBlocked)
                {
                    pm.SetPassable(tx, ty);
                }
                else
                {
                    pm.SetBlocked(tx, ty);
                }
            }

            if (collisionOverlay != null)
            {
                Object.Destroy(collisionOverlay);
                collisionOverlay = null;
                CmdCollision();
            }

            Log($"turncol ({tx}, {ty}): {(isBlocked ? "blocked → passable" : "passable → blocked")}");
        }

        private static PlayerController FindPlayer()
        {
            return FindAnyObjectByType<PlayerController>();
        }

        // QV-first lookup for the collider Tilemap (HomesteadScene). Returns
        // null when running in IslandScene (TopDown), in which case callers
        // fall back to PassabilityManagerTopDown.Instance.
        private static UnityEngine.Tilemaps.Tilemap GetQvColliderTilemap()
        {
            var tb = FindAnyObjectByType<FS1.Game.World.Homestead.TilemapBuilder>();
            return tb != null ? tb.ColliderTilemap : null;
        }

        private static UnityEngine.Grid GetActiveGrid(UnityEngine.Tilemaps.Tilemap qvTilemap)
        {
            if (qvTilemap != null)
            {
                return qvTilemap.GetComponentInParent<UnityEngine.Grid>();
            }
            return PassabilityManagerTopDown.FindMainGameGrid();
        }

        private static bool IsBlockedAt(int x, int y, UnityEngine.Tilemaps.Tilemap qvTilemap)
        {
            if (qvTilemap != null)
            {
                return qvTilemap.HasTile(new Vector3Int(x, y, 0));
            }
            var pm = PassabilityManagerTopDown.Instance;
            return pm != null && pm.IsBlocked(x, y);
        }

        private static void SetPlayerInputEnabled(bool enabled)
        {
            PlayerController player = FindPlayer();
            if (player == null)
            {
                return;
            }

            player.IsMovementBlocked = !enabled;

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

        [System.Serializable]
        private sealed class PassabilityFileData
        {
            public int width;
            public int height;
            public int[] tiles;
        }
    }
}
#endif
