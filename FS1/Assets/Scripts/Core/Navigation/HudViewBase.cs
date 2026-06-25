using FS1.Cms;
using UnityEngine;
using UnityEngine.UIElements;

namespace FS1.Core.Navigation
{
    [RequireComponent(typeof(UIDocument))]
    public abstract class HudViewBase : MonoBehaviour
    {
        protected VisualElement root;
        private UIDocument uiDocument;
        private bool firstEntered;

        protected virtual void Awake()
        {
            uiDocument = GetComponent<UIDocument>();
            root = uiDocument.rootVisualElement;
        }

        protected virtual void OnEnable()
        {
            CmsLocalization.LocaleChanged += OnLocaleChangedInternal;
        }

        protected virtual void OnDisable()
        {
            CmsLocalization.LocaleChanged -= OnLocaleChangedInternal;
        }

        public void OnEnter(object shortcut = null)
        {
            root.style.display = DisplayStyle.Flex;
            // One-time per-instance wiring runs once, after the root is made visible and before
            // the per-entry hook. HUD instances are persistent (DontDestroyOnLoad) and re-entered
            // on every scene load, so element-bound handler wiring placed here cannot stack the way
            // a per-entry OnEnterHud would. Mirror of PopupViewBase.OnFirstOpen.
            if (!firstEntered)
            {
                firstEntered = true;
                OnFirstEnter();
            }
            OnEnterHud(shortcut);
        }

        public object OnLeave()
        {
            object result = OnLeaveHud();
            root.style.display = DisplayStyle.None;
            return result;
        }

        public virtual bool OnBackRequested()
        {
            return false;
        }

        protected abstract void OnEnterHud(object shortcut);
        protected abstract object OnLeaveHud();

        /// <summary>
        /// Called exactly once per instance, on the first <see cref="OnEnter"/>, after the root is
        /// shown and before the first <see cref="OnEnterHud"/>. Override to wire element-bound
        /// (instance-lifetime) handlers once. Per-entry work stays in <see cref="OnEnterHud"/>.
        /// </summary>
        protected virtual void OnFirstEnter()
        {
        }

        /// <summary>
        /// Called when the active locale changes. Override to refresh CMS-text-derived UI.
        /// Fires for every HUD regardless of visibility — guard with display check if needed.
        /// </summary>
        protected virtual void OnLocaleChanged()
        {
        }

        private void OnLocaleChangedInternal()
        {
            OnLocaleChanged();
        }
    }
}
