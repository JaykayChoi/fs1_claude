using UnityEngine;
using UnityEngine.InputSystem;
using FS1.Core.Config;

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

        [SerializeField]
        private GameConfig gameConfig;

        [SerializeField]
        private AutoCharacterMover autoMover;

        private const string SheetPath = "Art/Characters/SDNPCAnim_Mari";
        private const int FrameWidth = 150;
        private const int FrameHeight = 162;
        private const int SheetColumns = 5;
        private const float SpritePPU = 200f;

        private void Awake()
        {
            rb = GetComponent<Rigidbody2D>();
            rb.gravityScale = 0f;
            rb.freezeRotation = true;
            rb.collisionDetectionMode = CollisionDetectionMode2D.Continuous;

            var collider = GetComponent<CircleCollider2D>();
            // Tiny radius so the character fits well inside a single iso cell
            // (cellSize 1x0.5 → diamond inradius ≈ 0.224). Larger radii bleed
            // into adjacent diamonds via CompositeCollider2D and block legit
            // moves. Offset positions the circle at the visual feet location.
            collider.radius = 0.05f;
            collider.offset = new Vector2(0f, -0.3f);

            spriteRenderer = GetComponent<SpriteRenderer>();
            if (spriteRenderer == null)
            {
                spriteRenderer = gameObject.AddComponent<SpriteRenderer>();
            }

            spriteRenderer.sortingLayerName = "Objects";

            LoadSprites();
            currentAnimation = idleFrames;
        }

        private void LoadSprites()
        {
            var texture = Resources.Load<Texture2D>(SheetPath);
            if (texture == null)
            {
                return;
            }

            int index = 0;
            idleFrames = SliceFrames(texture, ref index, 3);
            walkFrames = SliceFrames(texture, ref index, 6);
            walkBackFrames = SliceFrames(texture, ref index, 6);
            touchFrames = SliceFrames(texture, ref index, 4);
        }

        private Sprite[] SliceFrames(Texture2D texture, ref int index, int count)
        {
            var frames = new Sprite[count];
            for (int i = 0; i < count; i++)
            {
                int col = index % SheetColumns;
                int row = index / SheetColumns;
                float x = col * FrameWidth;
                float y = texture.height - (row + 1) * FrameHeight;
                frames[i] = Sprite.Create(
                    texture,
                    new Rect(x, y, FrameWidth, FrameHeight),
                    new Vector2(0.5f, 0.5f),
                    SpritePPU
                );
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

            if (Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame)
            {
                var mouseWorld = UnityEngine.Camera.main.ScreenToWorldPoint(
                    Mouse.current.position.ReadValue());
                var dist = Vector2.Distance(mouseWorld, transform.position);
                if (dist < 1.5f)
                {
                    isTouching = true;
                    touchTimer = 0f;
                    currentFrame = 0;
                    animationTimer = 0f;
                }
            }

            UpdateAnimation();

            // Y-sort: use foot position for sorting (pivot is center, feet are ~0.8 below).
            float footY = transform.position.y - 0.8f;
            spriteRenderer.sortingOrder = -(Mathf.RoundToInt(footY * 100f));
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

        // Auto: autoMover 방향 사용 (키보드 입력 차단). Manual: InputAction 사용.
        private Vector2 GetRawMoveInput()
        {
            if (gameConfig != null
                && gameConfig.controlMode == ControlMode.Auto)
            {
                return autoMover != null
                    ? autoMover.GetMoveDirection()
                    : Vector2.zero;
            }

            if (moveAction == null)
            {
                return Vector2.zero;
            }

            return moveAction.ReadValue<Vector2>();
        }

        // QuarterView: WASD → isometric 2:1 grid axis
        // W(0,1)→NE(0.5,0.25)  A(-1,0)→NW(-0.5,0.25)
        // S(0,-1)→SW(-0.5,-0.25)  D(1,0)→SE(0.5,-0.25)
        private Vector2 ApplyViewRemapping(Vector2 input)
        {
            if (input.sqrMagnitude < 0.01f)
            {
                return input;
            }

            if (gameConfig == null || gameConfig.viewMode != ViewMode.QuarterView)
            {
                return input;
            }

            float wx = (input.x + input.y) * 0.5f;
            float wy = (input.y - input.x) * 0.25f;
            return new Vector2(wx, wy).normalized;
        }

        private void UpdateAnimation()
        {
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
