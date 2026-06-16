using System.Collections.Generic;
using FS1.Views.Reward;
using VContainer;
using VContainer.Unity;

namespace FS1.Factories
{
    /// <summary>
    /// Owns the lazily-instantiated <see cref="RewardPopupView"/> prefab. Callers request
    /// <see cref="Open"/> with the acquired rewards to show and never touch the
    /// Container/prefab directly. The view is cached and reused across calls (marked
    /// DontDestroyOnLoad so a single instance serves every scene).
    ///
    /// Built for any item-acquisition path; currently opened only from the main-quest
    /// reward claim (MainViewModel). A null/empty reward list is a no-op (nothing acquired
    /// to celebrate).
    /// </summary>
    // NOT sealed and Open is virtual purely so the diagnostic test
    // RunRewardPresentationServiceTests can subclass it to CAPTURE the mapped
    // RewardEntry list RewardPresentationService.ShowFromDiff opens with, without
    // instantiating the real prefab (which needs an IObjectResolver + a live UIDocument).
    // No production code overrides Open — the runtime behavior is unchanged.
    public class RewardPopupFactory
    {
        private readonly IObjectResolver resolver;
        private readonly RewardPopupView prefab;
        private RewardPopupView cachedView;

        public RewardPopupFactory(IObjectResolver resolver, RewardPopupView prefab)
        {
            this.resolver = resolver;
            this.prefab = prefab;
        }

        public virtual void Open(IReadOnlyList<RewardEntry> entries)
        {
            if (entries == null || entries.Count == 0)
            {
                return;
            }

            if (cachedView == null)
            {
                cachedView = resolver.Instantiate(prefab);
                UnityEngine.Object.DontDestroyOnLoad(cachedView.gameObject);
                // Start hidden so the freshly-instantiated panel does not flash before the
                // first open (PopupViewBase contract).
                cachedView.HideUntilOpened();
            }
            cachedView.OpenPopup(entries);
        }
    }
}
