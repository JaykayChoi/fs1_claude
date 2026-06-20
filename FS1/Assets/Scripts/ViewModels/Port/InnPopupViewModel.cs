using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using FS1.Backend;
using FS1.Cms;
using FS1.Core.Base;
using FS1.Models.Application;
using FS1.Network;
using FS1.Network.Core;
using FS1.Network.Errors;
using FS1.Network.L2C;

namespace FS1.ViewModels.Port
{
    // Inn (여관) hire popup ViewModel. Fetches the current port's hireable-crew
    // snapshot via IPortBackend (crew/port_status), exposes it to the View, and
    // drives the hire mutation (crew/hire). The granted crew + item_diff flow back
    // through NetworkClientBase events → CrewStore / ItemStore, so this VM does not
    // touch the Stores directly (CLIENT_RULE §3 ports-always).
    public sealed class InnPopupViewModel : ViewModelBase
    {
        // One inn card's bindable data. Name comes from the crew's backing item
        // (CmsCrewRow.ItemNoRow.Name); hire cost is HireItemAmount; intimacy comes
        // from the server (0 today). Rarity/skills/gift-price stay as the design's
        // fixed placeholder (no CMS source yet — product decision).
        public sealed class InnCrew
        {
            public CrewNo CrewNo { get; }
            public string Name { get; }
            public int Intimacy { get; }
            public int HireCost { get; }

            // Addressables address for the crew's portrait (CmsCrewRow.Sprite) — the same
            // address the dialogue portraits load. null/empty when the crew has no sprite.
            public string Sprite { get; }

            public InnCrew(CrewNo crewNo, string name, int intimacy, int hireCost, string sprite)
            {
                CrewNo = crewNo;
                Name = name;
                Intimacy = intimacy;
                HireCost = hireCost;
                Sprite = sprite;
            }
        }

        // The outcome of a hire attempt, so the View can route the toast/refresh.
        //  - ExpiredClient: the client pre-check blocked it (no request sent) → the View toasts
        //    the ConstraintMessage + refreshes.
        //  - ExpiredServer: the server rejected with CodeInnExpired → the framework's
        //    ServerErrorService ALREADY toasted it (handle:toast) → the View only refreshes
        //    (no second toast).
        //  - Failed: any other server reject → ServerErrorService already toasted it.
        public enum HireOutcome { Success, ExpiredClient, ExpiredServer, Failed }

        private readonly IPortBackend portBackend;
        private readonly IReadOnlyPortHudState portHudState;
        private readonly IGameClock clock;
        private readonly ICmsProvider cms;

        private readonly ReactiveProperty<IReadOnlyList<InnCrew>> crews =
            new ReactiveProperty<IReadOnlyList<InnCrew>>(Array.Empty<InnCrew>());

        public IReadOnlyReactiveProperty<IReadOnlyList<InnCrew>> Crews => crews;

        // The inn snapshot timestamp (unix seconds) the server last (re)generated.
        public long InnUpdatedSec { get; private set; }

        // False until the first successful fetch (so IsExpired forces an initial load).
        public bool HasData { get; private set; }

        // True when the server returned the TUTORIAL inn — signalled by inn_updated_sec == 0
        // (the server forces this while the owned crew count is 2). The popup hides the refresh
        // countdown, skips the hire-confirm, and (because 0 always reads as expired) re-fetches on
        // every open. Once the tutorial crew is hired (count 3) the server returns a real
        // timestamp and this is false.
        public bool IsTutorialInn => HasData && InnUpdatedSec == 0;

        public InnPopupViewModel(
            IPortBackend portBackend,
            IReadOnlyPortHudState portHudState,
            IGameClock clock,
            ICmsProvider cms)
        {
            this.portBackend = portBackend;
            this.portHudState = portHudState;
            this.clock = clock;
            this.cms = cms;
        }

        // The current port the player is at (PortScene root). default (No 0) when the
        // port HUD state has no current port — a fetch then no-ops on the server guard.
        private PortNo CurrentPortNo =>
            portHudState.CurrentPort != null ? portHudState.CurrentPort.GetCmsType() : default;

        // The inn snapshot is expired (or never loaded) when now has passed
        // InnUpdatedSec + the CMS reset cycle. Mirrors the server's strict check.
        public bool IsExpired()
        {
            if (!HasData)
            {
                return true;
            }
            return clock.GetUnixSec() - InnUpdatedSec >= (long)CrewPortResetCycleHours.Value * 3600L;
        }

        // Seconds remaining until the inn refreshes (InnUpdatedSec + reset cycle − now),
        // clamped to >= 0. Drives the popup header's 시:분:초 countdown. 0 once expired (the
        // next open re-fetches). No data → 0.
        public int RemainingSec()
        {
            if (!HasData)
            {
                return 0;
            }
            long end = InnUpdatedSec + (long)CrewPortResetCycleHours.Value * 3600L;
            long remaining = end - clock.GetUnixSec();
            return remaining > 0 ? (int)remaining : 0;
        }

        // Fetch the current port's inn snapshot. Returns false on a network/server
        // failure (the server error already toasts via the shared error path).
        public async UniTask<bool> FetchAsync()
        {
            NetworkResponse<CrewPortStatus> res = await portBackend.ReqCrewPortStatusAsync(CurrentPortNo);
            if (!res.IsSuccess || res.Data == null)
            {
                return false;
            }
            InnUpdatedSec = res.Data.InnUpdatedSec;
            crews.Value = MapCrews(res.Data.CrewUnhired);
            HasData = true;
            return true;
        }

        // Hire one crew from the inn. Pre-checks expiry client-side (so a doomed
        // request is not sent), and maps the server inn-expired reject so the View
        // can refresh. Success/other failures route through the normal toast path.
        public async UniTask<HireOutcome> HireAsync(CrewNo crewNo)
        {
            // Skip the expiry pre-check for the TUTORIAL inn: it carries inn_updated_sec == 0
            // (which always reads as "expired"), yet it is a valid forced inn — both the server
            // and offline tutorial-hire branches bypass the expiry check, so the client must too.
            // Without this guard the tutorial hire is wrongly blocked with an inn-expired toast.
            if (!IsTutorialInn && IsExpired())
            {
                return HireOutcome.ExpiredClient;
            }
            NetworkResponse<CrewHire> res = await portBackend.ReqCrewHireAsync(CurrentPortNo, crewNo);
            if (res.IsSuccess)
            {
                // The hire response carries the POST-hire inn for this port (inn_crews +
                // inn_updated_sec, the just-hired crew excluded). Overwrite the cache from it so the
                // popup refreshes WITHOUT a crew/port_status round-trip. (For a tutorial hire this is
                // an empty inn with inn_updated 0 ⇒ the normal inn is fetched on the next open.)
                if (res.Data != null)
                {
                    InnUpdatedSec = res.Data.InnUpdatedSec;
                    crews.Value = MapCrews(res.Data.InnCrews);
                    HasData = true;
                }
                return HireOutcome.Success;
            }
            if (res.ErrorData != null && res.ErrorData.Info != null &&
                res.ErrorData.Info.Code == EErrorCode.InnExpired)
            {
                return HireOutcome.ExpiredServer;
            }
            return HireOutcome.Failed;
        }

        private IReadOnlyList<InnCrew> MapCrews(List<CrewUnhired> src)
        {
            if (src == null || src.Count == 0)
            {
                return Array.Empty<InnCrew>();
            }
            var list = new List<InnCrew>(src.Count);
            foreach (CrewUnhired c in src)
            {
                CmsCrewRow row = cms.GetCrew(c.CrewNo);
                string name = row != null && row.ItemNoRow != null
                    ? row.ItemNoRow.Name
                    : c.CrewNo.ToString();
                int hireCost = row != null ? row.HireItemAmount : 0;
                string sprite = row != null ? row.Sprite : null;
                list.Add(new InnCrew(c.CrewNo, name, c.Intimacy, hireCost, sprite));
            }
            return list;
        }
    }
}
