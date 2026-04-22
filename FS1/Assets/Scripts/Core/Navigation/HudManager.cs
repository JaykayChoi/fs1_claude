using System.Collections.Generic;
using UnityEngine;

namespace FS1.Core.Navigation
{
    public sealed class HudManager : MonoBehaviour
    {
        private readonly Stack<(HudViewBase view, object shortcut)> history = new();
        private HudViewBase currentView;

        public bool CanGoBack => history.Count > 0;

        public void SetRoot(HudViewBase root)
        {
            currentView = root;
        }

        public void NavigateTo(HudViewBase target)
        {
            object shortcut = currentView.OnLeave();
            history.Push((currentView, shortcut));
            currentView = target;
            target.OnEnter(null);
        }

        public bool GoBack()
        {
            if (history.Count == 0)
            {
                return false;
            }

            currentView.OnLeave();
            (HudViewBase prev, object shortcut) = history.Pop();
            currentView = prev;
            prev.OnEnter(shortcut);
            return true;
        }

        public bool HandleBackButton()
        {
            if (currentView != null && currentView.OnBackRequested())
            {
                return true;
            }

            return GoBack();
        }

        public void ForceCloseAll()
        {
            if (history.Count == 0)
            {
                return;
            }

            HudViewBase root = null;
            foreach (var entry in history)
            {
                root = entry.view;
            }

            currentView.OnLeave();
            history.Clear();
            currentView = root;
            root.OnEnter(null);
        }
    }
}
