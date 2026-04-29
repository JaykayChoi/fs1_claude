using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace FS1.Core.Toast
{
    [RequireComponent(typeof(UIDocument))]
    public sealed class ToastMsg : MonoBehaviour
    {
        private const float FadeDuration = 0.15f;

        private static ToastMsg instance;

        private VisualElement overlay;
        private VisualElement panel;
        private Label messageLabel;
        private readonly Queue<(string message, float duration)> pendingToasts = new();
        private bool isShowing;

        private void Awake()
        {
            instance = this;
        }

        private void Start()
        {
            var root = GetComponent<UIDocument>().rootVisualElement;
            overlay = root.Q<VisualElement>("toast__overlay");
            panel = root.Q<VisualElement>("toast__panel");
            messageLabel = root.Q<Label>("toast__message");
            overlay.style.display = DisplayStyle.None;
        }

        private void OnDestroy()
        {
            if (instance == this)
            {
                instance = null;
            }
        }

        public static void Show(string message, float duration = 3f)
        {
            if (instance == null)
            {
                Debug.LogWarning("[ToastMsg] No ToastMsg instance available.");
                return;
            }
            instance.Enqueue(message, duration);
        }

        private void Enqueue(string message, float duration)
        {
            pendingToasts.Enqueue((message, duration));
            if (!isShowing)
            {
                StartCoroutine(ProcessQueue());
            }
        }

        private IEnumerator ProcessQueue()
        {
            isShowing = true;
            while (pendingToasts.Count > 0)
            {
                var (message, duration) = pendingToasts.Dequeue();
                yield return ShowCoroutine(message, duration);
            }
            isShowing = false;
        }

        private IEnumerator ShowCoroutine(string message, float duration)
        {
            messageLabel.text = message;
            overlay.style.display = DisplayStyle.Flex;

            yield return null;

            panel.AddToClassList("toast__panel--visible");
            yield return new WaitForSeconds(FadeDuration + duration);

            panel.RemoveFromClassList("toast__panel--visible");
            yield return new WaitForSeconds(FadeDuration);

            overlay.style.display = DisplayStyle.None;
        }
    }
}
