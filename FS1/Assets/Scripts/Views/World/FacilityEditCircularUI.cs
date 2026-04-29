using System;
using FS1.Game.World;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace FS1.Views.World
{
    public sealed class FacilityEditCircularUI : MonoBehaviour
    {
        [SerializeField]
        private Button backButton;

        [SerializeField]
        private Button okButton;

        [SerializeField]
        private Button keepButton;

        /// <summary>Raised when any of the three action buttons is pressed.</summary>
        public Action OnAnyButtonClicked;

        private Canvas canvas;

        private void Awake()
        {
            gameObject.SetActive(false);
            canvas = GetComponent<Canvas>();
            if (canvas != null)
            {
                canvas.sortingLayerName = "Objects";
                canvas.sortingOrder = 100;
            }
            // Ensure GraphicRaycaster exists so UGUI button events fire.
            if (GetComponent<GraphicRaycaster>() == null)
            {
                gameObject.AddComponent<GraphicRaycaster>();
            }
        }

        private void OnEnable()
        {
            if (backButton != null)
            {
                backButton.onClick.AddListener(HandleButtonClicked);
            }
            if (okButton != null)
            {
                okButton.onClick.AddListener(HandleButtonClicked);
            }
            if (keepButton != null)
            {
                keepButton.onClick.AddListener(HandleButtonClicked);
            }
        }

        private void OnDisable()
        {
            if (backButton != null)
            {
                backButton.onClick.RemoveListener(HandleButtonClicked);
            }
            if (okButton != null)
            {
                okButton.onClick.RemoveListener(HandleButtonClicked);
            }
            if (keepButton != null)
            {
                keepButton.onClick.RemoveListener(HandleButtonClicked);
            }
            FacilityClickHandler.IsDragBlockedByButton = false;
        }

        private void Update()
        {
            if (Mouse.current == null)
            {
                FacilityClickHandler.IsDragBlockedByButton = false;
                return;
            }

            Vector2 screenPos = Mouse.current.position.ReadValue();
            Camera cam = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay
                ? canvas.worldCamera
                : null;

            bool overButton = IsOverButton(backButton, screenPos, cam)
                           || IsOverButton(okButton, screenPos, cam)
                           || IsOverButton(keepButton, screenPos, cam);

            FacilityClickHandler.IsDragBlockedByButton = overButton;

            // Fire button action via New Input System — bypasses EventSystem so it works
            // regardless of whether InputSystemUIInputModule is configured in the scene.
            if (overButton && Mouse.current.leftButton.wasPressedThisFrame)
            {
                HandleButtonClicked();
            }
        }

        private static bool IsOverButton(Button button, Vector2 screenPos, Camera cam)
        {
            if (button == null)
            {
                return false;
            }
            return RectTransformUtility.RectangleContainsScreenPoint(
                (RectTransform)button.transform, screenPos, cam);
        }

        public void Show(Vector3 worldPosition, float worldRadius, int sortingOrder)
        {
            transform.position = worldPosition;
            float scale = worldRadius * 2f / 200f;
            transform.localScale = Vector3.one * scale;
            if (canvas != null)
            {
                canvas.sortingOrder = sortingOrder;
                // Set worldCamera here (not Awake) so Camera.main is guaranteed available.
                if (canvas.worldCamera == null)
                {
                    canvas.worldCamera = UnityEngine.Camera.main;
                }
            }
            gameObject.SetActive(true);
        }

        public void Hide()
        {
            gameObject.SetActive(false);
        }

        public void FollowPosition(Vector3 worldPosition)
        {
            transform.position = worldPosition;
        }

        private void HandleButtonClicked()
        {
            OnAnyButtonClicked?.Invoke();
        }

        private void OnDestroy()
        {
            OnAnyButtonClicked = null;
        }
    }
}
