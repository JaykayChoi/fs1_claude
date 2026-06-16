using System;
using System.Collections.Generic;
using FS1.Cms;
using FS1.Core.Toast;
using FS1.Models;
using VContainer.Unity;

namespace FS1.Models.Application
{
    // Common unlock system. Reads CmsUnlockRow via ICmsProvider, dispatches the row to the
    // evaluator matching its EUnlockType, and exposes the resulting per-UnlockNo state plus a
    // single change signal. Also owns the "evaluate-or-toast" primitive (TryActivate) so every
    // consumer reuses one localized locked-feedback path instead of duplicating it.
    public interface IUnlockService
    {
        // Current lock + visible-when-locked state for an unlock. Fails closed (locked + hidden)
        // when the CMS row is missing; honors the row's visible-when-locked flag for an unknown
        // unlock type that has no registered evaluator yet.
        UnlockState Evaluate(UnlockNo no);

        // Runs onUnlocked when the unlock is open and returns true; otherwise shows the localized
        // "아직 사용할 수 없는 기능입니다." toast and returns false so the caller suppresses its real action.
        bool TryActivate(UnlockNo no, Action onUnlocked);

        // Raised when any unlock state may have changed — MainQuest identity/state advanced, or
        // the full track status loaded. Subscribers re-read Evaluate for the unlocks they show.
        event Action UnlockChanged;
    }

    public sealed class UnlockService : IUnlockService, IInitializable, IDisposable
    {
        private const string LocTable = "CommonUI";
        private const string LocFeatureNotYetAvailable = "Loc_FeatureNotYetAvailable";
        private const string FallbackFeatureNotYetAvailable = "아직 사용할 수 없는 기능입니다.";

        private readonly ICmsProvider cms;
        private readonly ITrackStore trackStore;
        private readonly Dictionary<EUnlockType, IUnlockEvaluator> evaluators;

        public event Action UnlockChanged;

        // Evaluators are multi-registered (As<IUnlockEvaluator>) and injected as the whole
        // collection — same shape as ConsoleCommandRegistry(IEnumerable<IConsoleCommand>). The
        // ctor only indexes them (pure, no side effects — DI Rule 3); the event subscription
        // happens in Initialize, so registering this as a RegisterEntryPoint guarantees it runs
        // at container build (before the first TrackStatus arrives).
        public UnlockService(
            ICmsProvider cms,
            ITrackStore trackStore,
            IEnumerable<IUnlockEvaluator> evaluators)
        {
            this.cms = cms;
            this.trackStore = trackStore;
            this.evaluators = new Dictionary<EUnlockType, IUnlockEvaluator>();
            foreach (IUnlockEvaluator evaluator in evaluators)
            {
                this.evaluators[evaluator.Type] = evaluator;
            }
        }

        public void Initialize()
        {
            // Subscribe to MainQuestChanged ONLY. Unlock state depends only on MainQuest
            // identity/state, which changes on exactly the identity paths (status/accept/reward/
            // complete) — all of which raise MainQuestChanged. Loaded always co-fires
            // MainQuestChanged on a status load, so also subscribing to Loaded would only
            // double-raise UnlockChanged on that one path — redundant, so it is omitted.
            // Deliberately NOT ProgressChanged either: that also fires on item/facility ticks that
            // never change unlock state. (MainViewModel's quest render subscribes ProgressChanged
            // for count ticks — the opposite need.)
            trackStore.MainQuestChanged += Raise;
        }

        public void Dispose()
        {
            trackStore.MainQuestChanged -= Raise;
        }

        public UnlockState Evaluate(UnlockNo no)
        {
            CmsUnlockRow row = cms.GetUnlock(no);
            if (row == null)
            {
                // No CMS row → permanently locked + hidden (fail-closed).
                return UnlockState.Locked(false);
            }
            if (!evaluators.TryGetValue(row.UnlockType, out IUnlockEvaluator evaluator))
            {
                // Unknown / not-yet-implemented unlock type → locked, but honor the row's
                // visible-when-locked flag so a designer can still surface the element.
                return UnlockState.Locked(row.IsVisibleWhenLocked);
            }
            return evaluator.IsUnlocked(row)
                ? UnlockState.Unlocked
                : UnlockState.Locked(row.IsVisibleWhenLocked);
        }

        public bool TryActivate(UnlockNo no, Action onUnlocked)
        {
            if (Evaluate(no).IsUnlocked)
            {
                onUnlocked?.Invoke();
                return true;
            }
            ToastMsg.Show(
                CmsLocalization.Get(LocTable, LocFeatureNotYetAvailable, FallbackFeatureNotYetAvailable));
            return false;
        }

        private void Raise()
        {
            UnlockChanged?.Invoke();
        }
    }
}
