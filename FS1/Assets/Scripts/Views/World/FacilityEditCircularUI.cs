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

        [SerializeField]
        private Button rotationButton;

        [SerializeField]
        private Button sellButton;

        public Action OnOkClicked;
        public Action OnKeepClicked;
        public Action OnBackClicked;
        public Action OnRotationClicked;

        private Canvas canvas;

        // Keep is disabled (greyed via the Button's ColorTint transition) for facilities
        // whose CMS row has IsKeepable=false; the pointer handler below also skips invoking
        // OnKeepClicked while disabled. Set per edit-entry by FacilityEditController.
        private bool keepInteractable = true;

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

            // sellButton is an always-disabled placeholder (wired later). It is included
            // here so hovering/tapping it blocks the facility drag like a real button,
            // even though it triggers no action below.
            bool overButton = IsOverButton(backButton, screenPos, cam)
                           || IsOverButton(okButton, screenPos, cam)
                           || IsOverButton(keepButton, screenPos, cam)
                           || IsOverButton(rotationButton, screenPos, cam)
                           || IsOverButton(sellButton, screenPos, cam);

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
                    if (keepInteractable)
                    {
                        OnKeepClicked?.Invoke();
                    }
                }
                else if (IsOverButton(rotationButton, screenPos, cam))
                {
                    OnRotationClicked?.Invoke();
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

        // Enable/disable the Keep button for the currently-edited facility. Disabled =
        // greyed by the Button's ColorTint (interactable=false) AND ignored by the pointer
        // handler. Called by FacilityEditController on edit entry from CMS IsKeepable.
        public void SetKeepInteractable(bool value)
        {
            keepInteractable = value;
            if (keepButton != null)
            {
                keepButton.interactable = value;
            }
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
            OnRotationClicked = null;
        }
    }
}
