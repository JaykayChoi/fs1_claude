using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.InputSystem;
using VContainer;
using FS1.Core.Assets;
using FS1.Core.Config;
using FS1.Models.Application;

namespace FS1.Game.Player
{
    [RequireComponent(typeof(Rigidbody2D))]
    [RequireComponent(typeof(CircleCollider2D))]
    public sealed class PlayerController : MonoBehaviour
    {
        [SerializeField]
        private float moveSpeed = 3f;

        [SerializeField]
        private float idleAnimationFps = 2f;

        [SerializeField]
        private float walkAnimationFps = 6f;

        [SerializeField]
        private float touchAnimationFps = 4f;

        private Rigidbody2D rb;
        private SpriteRenderer spriteRenderer;
        private Vector2 moveInput;
        private InputAction moveAction;

        private Sprite[] idleFrames;
        private Sprite[] walkFrames;
        private Sprite[] walkBackFrames;
        private Sprite[] touchFrames;

        private Sprite[] currentAnimation;
        private int currentFrame;
        private float animationTimer;
        private bool isTouching;
        private float touchTimer;
        private bool facingLeft;

        public bool IsMovementBlocked { get; set; }

        [SerializeField]
        private bool useIsometricInput;

        // ControlMode 만 보면 되므로 IInputConfig 로 좁게 주입받는다 — concrete GameConfig
        // 의존 금지 (GameConfig.cs 상단 주석 규칙).
        private IInputConfig inputConfig;

        [SerializeField]
        private AutoCharacterMover autoMover;

        private const string SheetAddress = "SDNPCAnim_Mari";

        private IAssetLoader assetLoader;
        private ISceneReadinessGate readinessGate;

        // Guards against the sprite load being kicked twice — once from BeginLoad (the
        // gated login path) and once from Start (any non-Homestead usage). Whichever
        // runs first wins; the other is a no-op.
        private bool loadStarted;

        [Inject]
        public void Construct(
            IAssetLoader assetLoader, IInputConfig inputConfig, ISceneReadinessGate readinessGate)
        {
            this.assetLoader = assetLoader;
            this.inputConfig = inputConfig;
            this.readinessGate = readinessGate;
        }

        /// <summary>
        /// Kicks the character sprite-sheet load and registers a readiness token so the
        /// login→Homestead transition waits for Mari before reveal. Called synchronously
        /// from HomesteadLifetimeScope's build callback (the registration window) so the
        /// token is pending before the coordinator awaits the gate. The token is reported
        /// ready on completion, failed on a non-cancel throw, and left silent on cancel.
        /// </summary>
        public void BeginLoad()
        {
            if (loadStarted)
            {
                return;
            }
            loadStarted = true;

            object token = readinessGate != null
                ? readinessGate.RegisterPending("PlayerController")
                : null;
            LoadSpritesGatedAsync(token, this.GetCancellationTokenOnDestroy()).Forget();
        }

        private void Awake()
        {
            rb = GetComponent<Rigidbody2D>();
            rb.gravityScale = 0f;
            rb.freezeRotation = true;
            rb.collisionDetectionMode = CollisionDetectionMode2D.Continuous;

            var collider = GetComponent<CircleCollider2D>();
            // Sprite pivot sits 16px above the 160px sprite bottom at PPU=200,
            // so the visual feet are 0.08 world units below transform.position.
            // The collider center is offset to that exact point so infotile
            // and physics agree with where the character is *seen* standing.
            collider.radius = 0.05f;
            collider.offset = new Vector2(0f, -0.08f);
            // Zero friction prevents the character from snagging on the sharp
            // vertices of iso-diamond composite colliders when sliding past
            // facility corners (especially the west vertex of 2x2 footprints).
            var slideMaterial = new PhysicsMaterial2D("PlayerSlide")
            {
                friction = 0f,
                bounciness = 0f,
            };
            collider.sharedMaterial = slideMaterial;

            spriteRenderer = GetComponent<SpriteRenderer>();
            if (spriteRenderer == null)
            {
                spriteRenderer = gameObject.AddComponent<SpriteRenderer>();
            }

            spriteRenderer.sortingLayerName = FS1.Game.World.Coords.SortingLayerUtil.GameplayYSort;
            spriteRenderer.spriteSortPoint = SpriteSortPoint.Pivot;
        }

        // Wraps the sprite load with gate reporting. OperationCanceledException is the
        // silent teardown/retry path (the token is left pending; a retry re-registers on a
        // fresh scene). Any other exception is a hard failure → MarkFailed so the login
        // transition fast-fails (AC6) rather than hanging to the gate timeout. Normal
        // completion — including an empty/missing sheet, which is not a hang — reports
        // MarkReady so the gate is never starved.
        private async UniTaskVoid LoadSpritesGatedAsync(object token, CancellationToken ct)
        {
            try
            {
                await LoadSpritesAsync(ct);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception ex)
            {
                if (readinessGate != null && token != null)
                {
                    readinessGate.MarkFailed(token, ex);
                }
                return;
            }

            if (readinessGate != null && token != null)
            {
                readinessGate.MarkReady(token);
            }
        }

        // Reads the editor-sliced SpriteSheet so the asset's per-frame pivot
        // (set in the Sprite Editor) actually reaches the runtime sprite. The
        // earlier runtime Sprite.Create slicing hard-coded pivot to (0.5, 0.5)
        // and silently overrode the .meta pivot, breaking foot-anchored Y-sort.
        // OperationCanceledException is intentionally NOT caught here — it propagates
        // to LoadSpritesGatedAsync so a cancel stays the silent path (no MarkReady).
        private async UniTask LoadSpritesAsync(CancellationToken ct)
        {
            IList<Sprite> all = await assetLoader.LoadAllAsync<Sprite>(SheetAddress, ct);
            if (all == null || all.Count == 0)
            {
                return;
            }

            int index = 0;
            idleFrames = TakeFrames(all, ref index, 3);
            walkFrames = TakeFrames(all, ref index, 6);
            walkBackFrames = TakeFrames(all, ref index, 6);
            touchFrames = TakeFrames(all, ref index, 4);

            currentAnimation = idleFrames;
        }

        private static Sprite[] TakeFrames(IList<Sprite> sheet, ref int index, int count)
        {
            Sprite[] frames = new Sprite[count];
            for (int i = 0; i < count; i++)
            {
                if (index < sheet.Count)
                {
                    frames[i] = sheet[index];
                }
                index++;
            }
            return frames;
        }

        private void Start()
        {
            var playerInput = GetComponent<PlayerInput>();
            if (playerInput != null)
            {
                moveAction = playerInput.actions["Move"];
            }
            // Fallback kickoff for any non-Homestead usage where no build callback drives
            // BeginLoad. In HomesteadScene the build callback already called BeginLoad in
            // the registration window, so loadStarted is set and this is a no-op (the
            // gate token is not double-registered).
            BeginLoad();
        }

        private void OnEnable()
        {
            // Re-enable on re-activation (Start is only called once).
            moveAction?.Enable();
        }

        private void OnDisable()
        {
            moveAction?.Disable();
        }

        private void Update()
        {
            if (idleFrames == null)
            {
                return;
            }

            if (isTouching)
            {
                touchTimer += Time.deltaTime;
                float totalTouchTime = touchFrames.Length / touchAnimationFps;
                if (touchTimer >= totalTouchTime)
                {
                    isTouching = false;
                    touchTimer = 0f;
                }
            }

            // Unified pointer (Mouse in the editor, Touchscreen on device / in the Device
            // Simulator) — Mouse.current is null on a real phone, and touch is not synthesized onto
            // it, so a mouse-only read would never poke Mari there (CLIENT_RULE §10).
            UnityEngine.InputSystem.Pointer pointer = UnityEngine.InputSystem.Pointer.current;
            if (pointer != null && pointer.press.wasPressedThisFrame)
            {
                var pointerWorld = UnityEngine.Camera.main.ScreenToWorldPoint(
                    pointer.position.ReadValue());
                var dist = Vector2.Distance(pointerWorld, transform.position);
                if (dist < 1.5f)
                {
                    isTouching = true;
                    touchTimer = 0f;
                    currentFrame = 0;
                    animationTimer = 0f;
                }
            }

            UpdateAnimation();

            spriteRenderer.sortingOrder = 0;
        }

        private void FixedUpdate()
        {
            Vector2 rawInput = GetRawMoveInput();
            moveInput = ApplyViewRemapping(rawInput);

            if (moveInput.sqrMagnitude > 0.01f)
            {
                moveInput.Normalize();
                var newPosition = rb.position + moveInput * moveSpeed * Time.fixedDeltaTime;
                rb.MovePosition(newPosition);
            }
        }

        private Vector2 GetRawMoveInput()
        {
            if (IsMovementBlocked)
            {
                return Vector2.zero;
            }

            if (inputConfig != null
                && inputConfig.ControlMode == ControlMode.Auto)
            {
                return autoMover != null
                    ? autoMover.GetMoveDirection()
                    : Vector2.zero;
            }

            if (moveAction != null)
            {
                return moveAction.ReadValue<Vector2>();
            }

            var kb = Keyboard.current;
            if (kb == null)
            {
                return Vector2.zero;
            }

            float x = (kb.dKey.isPressed ? 1f : 0f) - (kb.aKey.isPressed ? 1f : 0f);
            float y = (kb.wKey.isPressed ? 1f : 0f) - (kb.sKey.isPressed ? 1f : 0f);
            return new Vector2(x, y);
        }

        private Vector2 ApplyViewRemapping(Vector2 input)
        {
            if (input.sqrMagnitude < 0.01f)
            {
                return input;
            }

            if (!useIsometricInput)
            {
                return input;
            }

            float wx = (input.x + input.y) * 0.5f;
            float wy = (input.y - input.x) * 0.25f;
            return new Vector2(wx, wy).normalized;
        }

        private void UpdateAnimation()
        {
            if (idleFrames == null)
            {
                return;
            }

            Sprite[] targetAnimation;

            if (isTouching)
            {
                targetAnimation = touchFrames;
            }
            else if (moveInput.sqrMagnitude > 0.01f)
            {
                if (moveInput.y > 0.3f)
                {
                    targetAnimation = walkBackFrames;
                }
                else
                {
                    targetAnimation = walkFrames;
                }

                if (Mathf.Abs(moveInput.x) > 0.01f)
                {
                    facingLeft = moveInput.x < 0;
                }
            }
            else
            {
                targetAnimation = idleFrames;
            }

            if (targetAnimation != currentAnimation)
            {
                currentAnimation = targetAnimation;
                currentFrame = 0;
                animationTimer = 0f;
            }

            float currentFps = idleAnimationFps;
            if (currentAnimation == walkFrames || currentAnimation == walkBackFrames)
            {
                currentFps = walkAnimationFps;
            }
            else if (currentAnimation == touchFrames)
            {
                currentFps = touchAnimationFps;
            }

            animationTimer += Time.deltaTime;
            float frameTime = 1f / currentFps;
            if (animationTimer >= frameTime)
            {
                animationTimer -= frameTime;
                currentFrame = (currentFrame + 1) % currentAnimation.Length;
            }

            if (currentAnimation[currentFrame] != null)
            {
                spriteRenderer.sprite = currentAnimation[currentFrame];
            }

            spriteRenderer.flipX = facingLeft;
        }
    }
}
