using System;
using FS1.Game.World;
using FS1.Game.World.Homestead;
using FS1.Game.World.Coords;
using FS1.Models.Application;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using VContainer;

namespace FS1.Views.World
{
    public sealed class FacilityEditCircularUI : MonoBehaviour
    {
        private IInteractionState interaction;

        [Inject]
        public void Construct(IInteractionState interaction)
        {
            this.interaction = interaction;
        }

        [SerializeField]
        private Button backButton;

        [SerializeField]
        private Button okButton;

        [SerializeField]
        private Button keepButton;

        public Action OnOkClicked;
        public Action OnKeepClicked;
        public Action OnBackClicked;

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

        private void OnDisable()
        {
            interaction?.SetDragBlockedByButton(false);
        }

        private void Update()
        {
            // Pointer.current covers both Mouse (desktop) and Touchscreen (mobile).
            Pointer pointer = Pointer.current;
            if (pointer == null)
            {
                interaction?.SetDragBlockedByButton(false);
                return;
            }

            Vector2 screenPos = pointer.position.ReadValue();
            Camera cam = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay
                ? canvas.worldCamera
                : null;

            bool overButton = IsOverButton(backButton, screenPos, cam)
                           || IsOverButton(okButton, screenPos, cam)
                           || IsOverButton(keepButton, screenPos, cam);

            interaction?.SetDragBlockedByButton(overButton);

            // Fire button action via New Input System — bypasses EventSystem so it works
            // regardless of whether InputSystemUIInputModule is configured in the scene.
            if (overButton && pointer.press.wasPressedThisFrame)
            {
                interaction?.SetEditButtonPressedFrame(Time.frameCount);
                if (IsOverButton(okButton, screenPos, cam))
                {
                    OnOkClicked?.Invoke();
                }
                else if (IsOverButton(keepButton, screenPos, cam))
                {
                    OnKeepClicked?.Invoke();
                }
                else if (IsOverButton(backButton, screenPos, cam))
                {
                    OnBackClicked?.Invoke();
                }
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
            float scale = worldRadius * 1.5f / 200f;    // 크기 조절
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

        private void OnDestroy()
        {
            OnOkClicked = null;
            OnKeepClicked = null;
            OnBackClicked = null;
        }
    }
}
