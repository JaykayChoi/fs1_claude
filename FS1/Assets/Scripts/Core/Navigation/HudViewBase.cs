using FS1.Cms;
using UnityEngine;
using UnityEngine.UIElements;

namespace FS1.Core.Navigation
{
    [RequireComponent(typeof(UIDocument))]
    public abstract class HudViewBase : MonoBehaviour, IHudView
    {
        protected VisualElement root;
        private UIDocument uiDocument;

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
