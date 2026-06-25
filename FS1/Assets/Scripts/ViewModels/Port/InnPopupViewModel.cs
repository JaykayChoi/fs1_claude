using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using FS1.Backend;
using FS1.Cms;
using FS1.Core.Base;
using FS1.Models;
using FS1.Models.Application;
using FS1.Network;
using FS1.Network.Core;
using FS1.Network.Errors;
using FS1.Network.L2C;

namespace FS1.ViewModels.Port
{
    // Inn (여관) hire popup ViewModel. Reads the current port's hireable-crew snapshot from
    // CrewStore (the per-port inn cache, fed by the crew/port_status + crew/hire L2C events) and
    // exposes it to the View, and drives the hire mutation (crew/hire). It holds NO server-state
    // cache of its own — the snapshot lives in the Store (CLIENT_RULE §6); the freshness check +
    // the gated fetch live in IPortInnService (shared with the PortScene-entry warmup so a port
    // round-trip the client already has is never re-issued). The granted crew + item_diff flow
    // back through NetworkClientBase events → CrewStore / ItemStore.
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
        //  - CannotAfford: the client affordability pre-check blocked it (gold < HireItemAmount;
        //    no request sent) → the View toasts the "골드가 부족합니다" ConstraintMessage.
        //  - Failed: any other server reject → ServerErrorService already toasted it.
        public enum HireOutcome { Success, ExpiredClient, ExpiredServer, CannotAfford, Failed }

        private readonly ICrewStore crewStore;
        private readonly IPortInnService portInnService;
        private readonly IPortBackend portBackend;
        private readonly IReadOnlyPortHudState portHudState;
        private readonly ICmsProvider cms;

        // Read-only display cache for the client-side affordability pre-check: a hire costs
        // CmsCrewRow.HireItemAmount of the data-driven CmsCrewRow.HireItemNo (the same item the go
        // server / localbackend consume), so an unaffordable hire is blocked here instead of
        // round-tripping into a server insufficient-item reject.
        private readonly IItemStore itemStore;

        private readonly ReactiveProperty<IReadOnlyList<InnCrew>> crews =
            new ReactiveProperty<IReadOnlyList<InnCrew>>(Array.Empty<InnCrew>());

        public IReadOnlyReactiveProperty<IReadOnlyList<InnCrew>> Crews => crews;

        public InnPopupViewModel(
            ICrewStore crewStore,
            IPortInnService portInnService,
            IPortBackend portBackend,
            IReadOnlyPortHudState portHudState,
            ICmsProvider cms,
            IItemStore itemStore)
        {
            this.crewStore = crewStore;
            this.portInnService = portInnService;
            this.portBackend = portBackend;
            this.portHudState = portHudState;
            this.cms = cms;
            this.itemStore = itemStore;
        }

        // The current port the player is at (PortScene root). default (No 0) when the
        // port HUD state has no current port — a fetch then no-ops on the server guard.
        private PortNo CurrentPortNo =>
            portHudState.CurrentPort != null ? portHudState.CurrentPort.GetCmsType() : default;

        // The cached inn snapshot for the current port, or null when none is held yet.
        private PortInn CurrentInn =>
            crewStore.TryGetPortInn(CurrentPortNo, out PortInn inn) ? inn : null;

        // The inn snapshot timestamp (unix seconds) the server last (re)generated; 0 when none.
        public long InnUpdatedSec => CurrentInn?.InnUpdatedSec ?? 0L;

        // False until a snapshot for the current port is cached.
        public bool HasData => CurrentInn != null;

        // True when the cached inn is the TUTORIAL inn — signalled by inn_updated_sec == 0
        // (the server forces this while the owned crew count is the default). The popup hides the
        // refresh countdown, skips the hire-confirm, and (because 0 always reads as expired)
        // re-fetches on every open. Once the tutorial crew is hired the server returns a real
        // timestamp and this is false.
        // INVARIANT: the `HasData &&` conjunct is load-bearing — InnUpdatedSec also returns 0 when
        // NO snapshot is cached, so without HasData a never-loaded port would falsely read as the
        // tutorial inn. Keep both conditions.
        public bool IsTutorialInn => HasData && InnUpdatedSec == 0;

        // The inn snapshot is expired (or never loaded). Mirrors the server's strict check via
        // the shared service. Port-agnostic by design — it is the hire-time pre-check (a hire can
        // only target the loaded port). The popup's open-time fetch gate is FetchAsync, which is
        // port-aware (CurrentInn reads the current port).
        public bool IsExpired()
        {
            PortInn inn = CurrentInn;
            return inn == null || portInnService.IsExpired(inn.InnUpdatedSec);
        }

        // Seconds remaining until the inn refreshes (InnUpdatedSec + reset cycle − now),
        // clamped to >= 0. Drives the popup header's 시:분:초 countdown. 0 when no data.
        public int RemainingSec()
        {
            PortInn inn = CurrentInn;
            return inn != null ? portInnService.RemainingSec(inn.InnUpdatedSec) : 0;
        }

        // Ensure the current port's inn is fresh (the service skips the server call when the
        // cached snapshot is still within the reset cycle), then re-read it into the bindable
        // list. Returns false on a network/server failure (the error already toasts via the
        // shared path). Safe to call on every popup open — a fresh cache costs only a dictionary
        // lookup, not a round-trip.
        public async UniTask<bool> FetchAsync()
        {
            bool ok = await portInnService.EnsureFreshAsync(CurrentPortNo);
            RefreshFromStore();
            return ok;
        }

        // Re-read the current port's cached snapshot into the bindable crew list. No entry for
        // this port → empty list (renders the "no crews" state), never a stale list. Internal
        // mechanism — callers go through FetchAsync / HireAsync (which gate + re-read), never a
        // raw store pump.
        private void RefreshFromStore()
        {
            PortInn inn = CurrentInn;
            crews.Value = MapCrews(inn?.Crews);
        }

        // Hire one crew from the inn. Pre-checks expiry client-side (so a doomed request is not
        // sent), and maps the server inn-expired reject so the View can refresh. Success/other
        // failures route through the normal toast path.
        public async UniTask<HireOutcome> HireAsync(CrewNo crewNo)
        {
            // Skip the expiry pre-check for the TUTORIAL inn: it carries inn_updated_sec == 0
            // (which always reads as "expired"), yet it is a valid forced inn — both the server
            // and localbackend tutorial-hire branches bypass the expiry check, so the client must too.
            // Without this guard the tutorial hire is wrongly blocked with an inn-expired toast.
            if (!IsTutorialInn && IsExpired())
            {
                return HireOutcome.ExpiredClient;
            }
            // Affordability pre-check (non-tutorial only): a hire the player cannot pay for would
            // only earn a server insufficient-item reject — block it client-side with a toast
            // instead. The tutorial inn is bypassed for the same reason as the expiry check: the
            // tutorial hire is a forced, free flow both the go server and localbackend honor
            // without the normal cost.
            if (!IsTutorialInn && !CanAfford(crewNo))
            {
                return HireOutcome.CannotAfford;
            }
            NetworkResponse<CrewHire> res = await portBackend.ReqCrewHireAsync(CurrentPortNo, crewNo);
            if (res.IsSuccess)
            {
                // The hire response carries the POST-hire inn for this port; CrewStore.HandleCrewHire
                // already overwrote the cached snapshot from it (the just-hired crew excluded), so
                // just re-read the Store — no crew/port_status round-trip. (For a tutorial hire the
                // response inn is empty + inn_updated 0 ⇒ the normal inn is fetched on the next open
                // via FetchAsync → IsExpired.)
                RefreshFromStore();
                return HireOutcome.Success;
            }
            if (res.ErrorData != null && res.ErrorData.Info != null &&
                res.ErrorData.Info.Code == EErrorCode.InnExpired)
            {
                return HireOutcome.ExpiredServer;
            }
            return HireOutcome.Failed;
        }

        // True when the player holds at least the crew's HireItemAmount of its HireItemNo. The
        // cost ITEM is data-driven (CmsCrewRow.HireItemNo) and read exactly like the go server /
        // localbackend hire check (HireItemNo != 0 && HireItemAmount > 0), so a non-gold hire
        // currency never checks the wrong wallet. A missing CMS row or HireItemNo == 0 / cost <= 0
        // is treated as free, so a data gap never blocks a hire (the server stays authoritative for
        // that edge). Reads the display cache only — never a validation source.
        private bool CanAfford(CrewNo crewNo)
        {
            CmsCrewRow row = cms.GetCrew(crewNo);
            if (row == null)
            {
                return true;
            }
            int costItemNo = row.HireItemNo;
            int cost = row.HireItemAmount;
            if (costItemNo == 0 || cost <= 0)
            {
                return true;
            }
            return itemStore.GetItemAmount(new ItemNo(costItemNo)) >= cost;
        }

        private IReadOnlyList<InnCrew> MapCrews(IReadOnlyList<CrewUnhired> src)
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
