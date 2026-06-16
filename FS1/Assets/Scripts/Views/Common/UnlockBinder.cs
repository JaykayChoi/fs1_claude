using System;
using UnityEngine.UIElements;
using FS1.Cms;
using FS1.ViewModels.Main;

namespace FS1.Views.Common
{
    // Wires one HUD <Button> to a CMS unlock. It OWNS the button's click and is the SINGLE
    // writer of its visibility target's hidden class:
    //   - Click: routes through MainViewModel.TryActivate, so the real action runs only when
    //     unlocked; otherwise the localized "not yet available" toast shows. The caller MUST
    //     remove any pre-existing `.clicked += realHandler` and pass the real action as
    //     onUnlocked, or a locked tap would double-fire (toast AND the real action).
    //   - Visibility: Refresh() recomputes the visibility target's hidden class from the unlock's
    //     visible-when-locked flag, folded with an optional section-owned predicate (e.g.
    //     bottom-tray-open). Folding into one writer keeps unlock from fighting the section's own
    //     hide logic.
    //
    // The click target and the visibility target may differ: the homestead nav buttons are
    // clicked on the <Button> but shown/hidden on their wrapping column (so the label hides too).
    // Chat is NOT wired through this binder — it is a VisualElement opened via ClickEvent and
    // owned by ChatSection.
    public sealed class UnlockBinder : IDisposable
    {
        private const string HiddenClass = "hidden";

        private readonly Button clickTarget;
        private readonly VisualElement visibilityTarget;
        private readonly UnlockNo unlockNo;
        private readonly MainViewModel viewModel;
        private readonly Action onUnlocked;
        private readonly Func<bool> extraHidden;
        private readonly Action clickHandler;

        private UnlockBinder(
            Button clickTarget,
            VisualElement visibilityTarget,
            UnlockNo unlockNo,
            MainViewModel viewModel,
            Action onUnlocked,
            Func<bool> extraHidden)
        {
            this.clickTarget = clickTarget;
            this.visibilityTarget = visibilityTarget;
            this.unlockNo = unlockNo;
            this.viewModel = viewModel;
            this.onUnlocked = onUnlocked;
            this.extraHidden = extraHidden;

            clickHandler = OnClicked;
            clickTarget.clicked += clickHandler;
            viewModel.UnlockChanged += Refresh;
            Refresh();
        }

        // Binds a Button. visibilityTarget defaults to the button itself when null. Returns null
        // (and binds nothing) when the button could not be found, so callers can null-guard
        // Dispose/Refresh uniformly.
        public static UnlockBinder Bind(
            Button clickTarget,
            VisualElement visibilityTarget,
            UnlockNo unlockNo,
            MainViewModel viewModel,
            Action onUnlocked,
            Func<bool> extraHidden = null)
        {
            if (clickTarget == null)
            {
                return null;
            }
            return new UnlockBinder(
                clickTarget,
                visibilityTarget ?? clickTarget,
                unlockNo,
                viewModel,
                onUnlocked,
                extraHidden);
        }

        // Recompute the visibility target's hidden class. Single writer: folds the unlock term
        // with the section's pre-existing hide predicate so the two never fight.
        public void Refresh()
        {
            bool extra = extraHidden != null && extraHidden();
            bool hide = extra || !viewModel.IsUnlockVisible(unlockNo);
            visibilityTarget?.EnableInClassList(HiddenClass, hide);
        }

        public void Dispose()
        {
            if (clickTarget != null)
            {
                clickTarget.clicked -= clickHandler;
            }
            if (viewModel != null)
            {
                viewModel.UnlockChanged -= Refresh;
            }
        }

        private void OnClicked()
        {
            viewModel.TryActivate(unlockNo, onUnlocked);
        }
    }
}
