#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;
using FS1.Core.Navigation;
using FS1.Game.DebugTools.Console;
using VContainer;

namespace FS1.Game.DebugTools
{
    /// <summary>
    /// In-game debug console. Toggled with the backtick (`) key on desktop, or a
    /// four-finger screen tap on Android/iOS dev builds (no hardware keyboard there).
    /// </summary>
    /// <remarks>
    /// This MonoBehaviour owns only UI/input concerns:
    /// <list type="bullet">
    /// <item>UI Toolkit binding (input field, output ScrollView, focus).</item>
    /// <item>Keyboard input (toggle, submit, history navigation).</item>
    /// <item>Touch input on mobile: a four-finger tap toggles the console.</item>
    /// <item>Per-frame fan-out to <see cref="IConsoleTickable"/> services.</item>
    /// <item>Building a <see cref="ConsoleCommandContext"/> per submit and
    /// dispatching through <see cref="IConsoleCommandRegistry"/>.</item>
    /// </list>
    /// Per-command logic and any scene-bound state live elsewhere: stateless
    /// commands under <c>Console/Commands/</c> and stateful debug features
    /// under <c>Console/Features/</c>. See the refactor plan for the
    /// "command stateless / feature owns scene state" principle.
    /// </remarks>
    public sealed class ConsoleCommand : MonoBehaviour
    {
        private const int MaxOutputLines = 20;

        // A simultaneous four-finger tap toggles the console on touch devices,
        // which have no backtick key. High enough that ordinary one/two-finger
        // gameplay gestures never trip it. Treated as a minimum (>=), so a stray
        // extra contact from a real four-finger tap still registers.
        private const int FourFingerToggleCount = 4;

        [SerializeField]
        private UIDocument uiDocument;

        private VisualElement root;
        private ScrollView outputView;
        private TextField inputField;

        private IConsoleCommandRegistry commandRegistry;
        private IConsoleTickable[] tickables = Array.Empty<IConsoleTickable>();

        private bool isOpen;
        private readonly List<string> outputLines = new List<string>();
        private List<string> commandHistory = new List<string>();
        private int historyIndex;
        private string savedInput = string.Empty;
        private bool prevBackquote;
#if UNITY_ANDROID || UNITY_IOS
        // Rising-edge latch for the four-finger toggle gesture, so holding four
        // fingers down toggles exactly once (the touch analog of prevBackquote).
        private bool prevFourFingerTouch;
#endif

        /// <summary>True while the console overlay is visible. Read by
        /// gameplay systems that want to suppress input while the user is
        /// typing into the console.</summary>
        public static bool IsOpen { get; private set; }

        [Inject]
        public void Construct(
            IConsoleCommandRegistry commandRegistry,
            IEnumerable<IConsoleTickable> tickables)
        {
            this.commandRegistry = commandRegistry;

            // Snapshot to array so per-frame Tick fan-out is allocation-free.
            var list = new List<IConsoleTickable>();
            if (tickables != null)
            {
                foreach (IConsoleTickable t in tickables)
                {
                    if (t != null)
                    {
                        list.Add(t);
                    }
                }
            }
            this.tickables = list.ToArray();
        }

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

            VisualElement rve = uiDocument.rootVisualElement;
            root = rve?.Q("console-command");
            outputView = rve?.Q<ScrollView>("console-command__output");
            inputField = rve?.Q<TextField>("console-command__input");

            commandHistory = ConsoleCommandHistory.Load();
            historyIndex = commandHistory.Count;

            if (inputField != null)
            {
                inputField.RegisterCallback<KeyDownEvent>(
                    OnInputKeyDown, TrickleDown.TrickleDown);
            }

            Button enterButton = rve?.Q<Button>("console-command__enter");
            Button closeButton = rve?.Q<Button>("console-command__close");
            if (enterButton != null)
            {
                // Touch builds have no hardware Enter key, so this button mirrors
                // the keyboard Enter / OnInputKeyDown submit path. Shown on every
                // platform.
                enterButton.clicked += SubmitInput;
            }
            if (closeButton != null)
            {
                // The button only renders while the panel is visible, so a click
                // always means "close"; the isOpen guard keeps it from ever
                // re-opening. Toggle() re-enables player input on the way out.
                closeButton.clicked += () =>
                {
                    if (isOpen)
                    {
                        Toggle();
                    }
                };
            }

#if UNITY_ANDROID || UNITY_IOS
            // Pin the panel to the top of the screen on touch builds so it stays
            // clear of the soft keyboard, which rises from the bottom. USS cannot
            // branch on platform, so the top-anchor modifier class is added here.
            root?.AddToClassList("console-command--top");
#endif

            // Block mouse wheel from reaching the game camera while the
            // console root is hovered.
            root?.RegisterCallback<WheelEvent>(evt => evt.StopPropagation());

            SetVisible(false);
        }

        private void Update()
        {
#if UNITY_ANDROID || UNITY_IOS
            // Touch devices have no backtick key, so a four-finger tap toggles the
            // console. Checked BEFORE the keyboard block: Keyboard.current is null
            // on mobile, so anything gated behind it would never run there.
            bool fourFingers = CountActiveTouches() >= FourFingerToggleCount;
            if (fourFingers && !prevFourFingerTouch)
            {
                Toggle();
            }
            prevFourFingerTouch = fourFingers;
#endif

            // Keyboard.current is null on devices without a hardware keyboard
            // (phones/tablets); guard instead of early-returning so the touch
            // toggle above and the tickable fan-out below still run there.
            if (Keyboard.current != null)
            {
                bool pressed = Keyboard.current.backquoteKey.isPressed;
                if (pressed && !prevBackquote)
                {
                    Toggle();
                }
                prevBackquote = pressed;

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
            }

            // Per-frame fan-out to the registered IConsoleTickable services
            // (PosLogFeature, ColliderVisualizerFeature). Unscaled time keeps
            // debug polling alive through pause / hit-stop / timeScale. Runs on
            // every platform now that mobile no longer early-returns above.
            if (tickables.Length > 0)
            {
                float t = Time.unscaledTime;
                float dt = Time.unscaledDeltaTime;
                for (int i = 0; i < tickables.Length; i++)
                {
                    tickables[i].Tick(t, dt);
                }
            }
        }

#if UNITY_ANDROID || UNITY_IOS
        // Counts fingers currently in contact with the screen. Uses
        // Touchscreen.current.touches with the press.isPressed filter — the same
        // "real finger down, skip stale Ended slots" convention as
        // PlacementInputBinder — so no EnhancedTouch enable/disable lifecycle is
        // needed.
        private static int CountActiveTouches()
        {
            Touchscreen screen = Touchscreen.current;
            if (screen == null)
            {
                return 0;
            }

            int active = 0;
            foreach (var touch in screen.touches)
            {
                if (touch.press.isPressed)
                {
                    active++;
                }
            }
            return active;
        }
#endif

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
            inputField.value = string.Empty;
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

                // 50ms delay so the backtick keystroke registers in the input
                // field first, then we wipe it (Unity 6 scheduler timing).
                inputField.schedule.Execute(() =>
                {
                    inputField.value = string.Empty;
                    VisualElement textInput =
                        inputField.Q(className: "unity-text-field__input");
                    (textInput ?? (VisualElement)inputField).Focus();
                }).StartingIn(50);
                ConsoleCommandHelpers.SetPlayerInputEnabled(false);
            }
            else
            {
                ConsoleCommandHelpers.SetPlayerInputEnabled(true);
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

            if (evt.keyCode == KeyCode.UpArrow
                || evt.keyCode == KeyCode.DownArrow)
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
            // Async fork — registry dispatch returns UniTask, but the caller
            // SubmitInput is a void event handler. Pre-refactor behavior was
            // fire-and-forget (the legacy switch returned synchronously and
            // async cheat commands were `_ = CmdCheatItem(...)`); keeping it.
            ExecuteCommandAsync(input).Forget();
        }

        private async UniTaskVoid ExecuteCommandAsync(string input)
        {
            if (commandRegistry == null)
            {
                Log("Command registry not initialized.");
                return;
            }

            var ctx = new ConsoleCommandContext(
                Log, CurrentSceneScope(), commandRegistry);
            bool handled = await commandRegistry.TryExecuteAsync(input, ctx);
            if (!handled)
            {
                string token = input.Split(' ')[0].ToLowerInvariant();
                Log($"Unknown command: {token}. Type 'help'.");
            }
        }

        // Maps the active Unity scene to a single SceneScope flag. MUST NOT
        // return SceneScope.Any — that would defeat the bitmask filter and
        // expose every scene-tagged command in every scene (Codex adversarial
        // review). Unknown scenes resolve to Bootstrap as the safest single-
        // flag default (only Any-tagged commands surface).
        private static SceneScope CurrentSceneScope()
        {
            string name = UnityEngine.SceneManagement.SceneManager
                .GetActiveScene().name;
            switch (name)
            {
                case SceneNames.Homestead:
                    return SceneScope.Homestead;
                case SceneNames.Ocean:
                    return SceneScope.Ocean;
                case SceneNames.Port:
                    // PortScene is a UI-only port screen entered from Ocean
                    // (and from Homestead) within an active post-login session.
                    // It shares the Ocean gameplay context, so map it to Ocean
                    // scope — this lets Ocean-scoped commands (cheats like
                    // 'item') run there instead of defaulting to Bootstrap and
                    // being rejected.
                    return SceneScope.Ocean;
                case SceneNames.Login:
                    return SceneScope.Login;
                case SceneNames.Bootstrap:
                    return SceneScope.Bootstrap;
                default:
                    return SceneScope.Bootstrap;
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

            Debug.Log($"[ConsoleCommand] {message}");
            RefreshOutput();
        }

        private void RefreshOutput()
        {
            if (outputView == null && uiDocument != null)
            {
                outputView = uiDocument.rootVisualElement?
                    .Q<ScrollView>("console-command__output");
            }
            if (outputView == null)
            {
                return;
            }

            outputView.Clear();
            foreach (string line in outputLines)
            {
                outputView.Add(new Label(line));
            }
            ScrollOutputToBottom();
        }

        private void ScrollOutputToBottom()
        {
            EventCallback<GeometryChangedEvent> handler = null;
            handler = _ =>
            {
                outputView.contentContainer.UnregisterCallback(handler);
                float max = Mathf.Max(
                    0f,
                    outputView.contentContainer.layout.height
                        - outputView.contentViewport.layout.height);
                outputView.scrollOffset = new Vector2(0f, max);
            };
            outputView.contentContainer.RegisterCallback(handler);
        }
    }
}
#endif
