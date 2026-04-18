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
        private GameObject gridOverlay;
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
            Grid grid = PassabilityManager.FindMainGameGrid();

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

            PassabilityManager pm = PassabilityManager.Instance;

            // Show blocked status of ALL iso cells within a 5x5 grid around
            // the character's center cell. This catches cells whose diamond
            // edges the character circle might touch but that 9-point sampling
            // would miss.
            string overlap = "";
            if (pm != null)
            {
                var sb = new System.Text.StringBuilder();
                for (int dy = 2; dy >= -2; dy--)
                {
                    for (int dx = -2; dx <= 2; dx++)
                    {
                        int cx = cell.x + dx;
                        int cy = cell.y + dy;
                        bool b = pm.IsBlocked(cx, cy);
                        sb.Append(b ? "X" : ".");
                    }
                    sb.Append(" ");
                }
                overlap = sb.ToString();
            }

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
            Log("collision                      - Toggle blocked tile overlay (red)");
            Log("noclip                         - Toggle player collision off/on");
            Log("poslog                         - Toggle continuous position logging");
            Log("radius <value>                 - Set player CircleCollider2D radius");
            Log("colvis                         - Toggle red circle visualizing player collider");
            Log("coloffset <y>                  - Set player CircleCollider2D Y offset");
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

            var grid = PassabilityManager.FindMainGameGrid();
            bool isIsometric = grid != null
                && grid.cellLayout == GridLayout.CellLayout.Isometric;

            if (isIsometric)
            {
                DrawIsometricGrid(mapW, mapH, halfW, halfH, grid);
            }
            else
            {
                DrawRectangleGrid(mapW, mapH, halfW, halfH);
            }

            Log($"Grid overlay ON ({mapW}x{mapH} tiles, {(isIsometric ? "isometric" : "rectangle")})");
        }

        private void DrawIsometricGrid(
            int mapW, int mapH, int halfW, int halfH, Grid grid)
        {
            // Two sets of parallel diagonal lines form the diamond grid.
            // Set 1: lines along grid X-axis (constant Y rows)
            for (int y = 0; y <= mapH; y++)
            {
                Vector3 start = grid.CellToWorld(new Vector3Int(-halfW, y - halfH, 0));
                Vector3 end = grid.CellToWorld(new Vector3Int(mapW - halfW, y - halfH, 0));
                CreateGridLine(start, end);
            }

            // Set 2: lines along grid Y-axis (constant X columns)
            for (int x = 0; x <= mapW; x++)
            {
                Vector3 start = grid.CellToWorld(new Vector3Int(x - halfW, -halfH, 0));
                Vector3 end = grid.CellToWorld(new Vector3Int(x - halfW, mapH - halfH, 0));
                CreateGridLine(start, end);
            }
        }

        private void CreateGridLine(Vector3 start, Vector3 end)
        {
            var lineGo = new GameObject("GridLine");
            lineGo.transform.SetParent(gridOverlay.transform);
            var lr = lineGo.AddComponent<LineRenderer>();
            lr.material = new Material(Shader.Find("Sprites/Default"));
            lr.startColor = new Color(1f, 1f, 1f, 0.15f);
            lr.endColor = new Color(1f, 1f, 1f, 0.15f);
            lr.startWidth = 0.02f;
            lr.endWidth = 0.02f;
            lr.sortingLayerName = "Objects";
            lr.sortingOrder = 9999;
            lr.positionCount = 2;
            lr.SetPositions(new[] { start, end });
        }

        private void DrawRectangleGrid(
            int mapW, int mapH, int halfW, int halfH)
        {
            var lr = gridOverlay.AddComponent<LineRenderer>();
            lr.material = new Material(Shader.Find("Sprites/Default"));
            lr.startColor = new Color(1f, 1f, 1f, 0.15f);
            lr.endColor = new Color(1f, 1f, 1f, 0.15f);
            lr.startWidth = 0.02f;
            lr.endWidth = 0.02f;
            lr.sortingLayerName = "Objects";
            lr.sortingOrder = 9999;

            var positions = new System.Collections.Generic.List<Vector3>();
            float minX = -halfW;
            float maxX = mapW - halfW;
            float minY = -halfH;
            float maxY = mapH - halfH;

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

            PassabilityManager pm = PassabilityManager.Instance;
            if (pm == null)
            {
                Log("PassabilityManager not found.");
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

            // Collision tilemap is iso. Draw a diamond for each blocked cell
            // using the main game grid's CellToWorld (iso). Iterate a generous
            // fixed range that covers any reasonable facility/passability
            // cell, including ones outside the main passability grid.
            Grid mainGrid = PassabilityManager.FindMainGameGrid();
            const int IterRange = 150;
            var vertices = new System.Collections.Generic.List<Vector3>();
            var triangles = new System.Collections.Generic.List<int>();
            int blockedCount = 0;

            for (int x = -IterRange; x < IterRange; x++)
            {
                for (int y = -IterRange; y < IterRange; y++)
                {
                    if (!pm.IsBlocked(x, y))
                    {
                        continue;
                    }

                    Vector3 vs;
                    Vector3 ve;
                    Vector3 vn;
                    Vector3 vw;

                    if (mainGrid != null
                        && mainGrid.cellLayout == GridLayout.CellLayout.Isometric)
                    {
                        vs = mainGrid.CellToWorld(new Vector3Int(x, y, 0));
                        ve = mainGrid.CellToWorld(new Vector3Int(x + 1, y, 0));
                        vn = mainGrid.CellToWorld(new Vector3Int(x + 1, y + 1, 0));
                        vw = mainGrid.CellToWorld(new Vector3Int(x, y + 1, 0));
                    }
                    else
                    {
                        vs = new Vector3(x, y, 0f);
                        ve = new Vector3(x + 1f, y, 0f);
                        vn = new Vector3(x + 1f, y + 1f, 0f);
                        vw = new Vector3(x, y + 1f, 0f);
                    }

                    int baseIndex = vertices.Count;
                    vertices.Add(vs);
                    vertices.Add(ve);
                    vertices.Add(vn);
                    vertices.Add(vw);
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
            mesh.vertices = vertices.ToArray();
            mesh.triangles = triangles.ToArray();
            mesh.RecalculateNormals();

            collisionOverlay.AddComponent<MeshFilter>().mesh = mesh;
            var mr = collisionOverlay.AddComponent<MeshRenderer>();
            var mat = new Material(Shader.Find("Sprites/Default"));
            mat.color = new Color(1f, 0f, 0f, 0.35f);
            mr.material = mat;
            mr.sortingLayerName = "Objects";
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
            const int segments = 32;
            lr.positionCount = segments;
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

            // This project uses an isometric grid (cellSize ~= (1, 0.5)).
            // Naive FloorToInt(pos.x/y) works for rectangular grids but gives
            // the wrong tile for isometric — use grid.WorldToCell to convert.
            Grid grid = PassabilityManager.FindMainGameGrid();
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

            string info = $"Foot ({pos.x:F2},{pos.y:F2}) Tile ({tx}, {ty})";

            PassabilityManager pm = PassabilityManager.Instance;
            if (pm != null)
            {
                info += $" | blocked={pm.IsBlocked(tx, ty)}"
                    + $" N={pm.IsBlocked(tx, ty + 1)}"
                    + $" S={pm.IsBlocked(tx, ty - 1)}"
                    + $" E={pm.IsBlocked(tx + 1, ty)}"
                    + $" W={pm.IsBlocked(tx - 1, ty)}";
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
                    {
                        Log($"  +item No={item.No} Amount={item.Amount} Lv={item.Lv}");
                    }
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
                    {
                        Log($"  +uitem No={item.No} Id={item.Id}");
                    }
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
