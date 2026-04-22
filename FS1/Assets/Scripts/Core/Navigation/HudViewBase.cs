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
    }
}
