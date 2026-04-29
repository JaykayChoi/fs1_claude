using System.Collections;
using UnityEngine;
using UnityEngine.UIElements;

namespace FS1.Core.Toast
{
    [RequireComponent(typeof(UIDocument))]
    public sealed class ToastMsg : MonoBehaviour
    {
        private const float EnterDuration = 0.26f;
        private const float ExitDuration = 0.26f;

        private static ToastMsg instance;

        private VisualElement container;

        private void Awake()
        {
            instance = this;
        }

        private void OnEnable()
        {
            if (container != null)
            {
                return;
            }
            var root = GetComponent<UIDocument>().rootVisualElement;
            var overlay = root.Q<VisualElement>("toast__overlay");
            overlay.pickingMode = PickingMode.Ignore;
            container = root.Q<VisualElement>("toast__container");
            container.pickingMode = PickingMode.Ignore;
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
            instance.StartCoroutine(instance.ShowToast(message, duration));
        }

        private static float CalculateFontSize(string message)
        {
            int len = message.Length;
            if (len <= 20) return 34f;
            if (len <= 40) return 30f;
            if (len <= 60) return 26f;
            return 22f;
        }

        private IEnumerator ShowToast(string message, float duration)
        {
            var panel = new VisualElement();
            panel.AddToClassList("toast__panel");
            panel.pickingMode = PickingMode.Ignore;

            var label = new Label(message);
            label.AddToClassList("toast__message");
            label.pickingMode = PickingMode.Ignore;
            label.style.fontSize = CalculateFontSize(message);

            var bar = new VisualElement();
            bar.AddToClassList("toast__bar");
            bar.pickingMode = PickingMode.Ignore;
            bar.style.width = Length.Percent(100f);

            panel.Add(label);
            panel.Add(bar);
            container.Add(panel);

            yield return null;

            panel.AddToClassList("toast__panel--visible");

            float elapsed = 0f;
            while (elapsed < duration)
            {
                elapsed += Time.deltaTime;
                float ratio = Mathf.Clamp01(1f - elapsed / duration);
                bar.style.width = Length.Percent(ratio * 100f);
                yield return null;
            }
            bar.style.width = Length.Percent(0f);

            panel.RemoveFromClassList("toast__panel--visible");
            yield return new WaitForSeconds(ExitDuration);

            panel.RemoveFromHierarchy();
        }
    }
}
