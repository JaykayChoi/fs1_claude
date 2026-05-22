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

        // Push the current view onto the history stack and switch to `target`.
        // Documented in .claude/rules/UI_RULE.md §"In-scene HUD". The null-guard
        // protects against a race where Open() runs before MainView.Start has
        // called SetRoot(this) — without the guard, currentView.OnLeave() NREs.
        public void NavigateTo(HudViewBase target)
        {
            if (target == null)
            {
                return;
            }

            if (currentView != null)
            {
                // OnLeave returns a shortcut object the view wants to restore on
                // GoBack — stash it alongside the view reference.
                history.Push((currentView, currentView.OnLeave()));
            }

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
