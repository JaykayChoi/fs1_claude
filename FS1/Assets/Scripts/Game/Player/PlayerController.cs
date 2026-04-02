using UnityEngine;
using UnityEngine.InputSystem;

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

        private const string BasePath = "Art/Characters/";

        private void Awake()
        {
            rb = GetComponent<Rigidbody2D>();
            rb.gravityScale = 0f;
            rb.freezeRotation = true;
            rb.collisionDetectionMode = CollisionDetectionMode2D.Continuous;

            var collider = GetComponent<CircleCollider2D>();
            collider.radius = 0.4f;

            spriteRenderer = GetComponent<SpriteRenderer>();
            if (spriteRenderer == null)
            {
                spriteRenderer = gameObject.AddComponent<SpriteRenderer>();
            }

            spriteRenderer.sortingOrder = 10;

            LoadSprites();
            currentAnimation = idleFrames;
        }

        private void LoadSprites()
        {
            idleFrames = LoadFrames("mari-idle-", 3);
            walkFrames = LoadFrames("mari-walk-", 6);
            walkBackFrames = LoadFrames("mari-walk-back-", 6);
            touchFrames = LoadFrames("mari-touch-", 4);
        }

        private Sprite[] LoadFrames(string prefix, int count)
        {
            var frames = new Sprite[count];
            for (int i = 0; i < count; i++)
            {
                string path = BasePath + prefix + (i + 1).ToString("D2");
                var texture = Resources.Load<Texture2D>(path);
                if (texture != null)
                {
                    frames[i] = Sprite.Create(
                        texture,
                        new Rect(0, 0, texture.width, texture.height),
                        new Vector2(0.5f, 0.5f),
                        100
                    );
                }
            }

            return frames;
        }

        private void OnEnable()
        {
            var playerInput = GetComponent<PlayerInput>();
            if (playerInput != null)
            {
                moveAction = playerInput.actions["Move"];
            }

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
        }

        private void FixedUpdate()
        {
            if (moveAction == null)
            {
                return;
            }

            moveInput = moveAction.ReadValue<Vector2>();

            if (moveInput.sqrMagnitude > 0.01f)
            {
                moveInput.Normalize();
                var newPosition = rb.position + moveInput * moveSpeed * Time.fixedDeltaTime;
                rb.MovePosition(newPosition);
            }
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
