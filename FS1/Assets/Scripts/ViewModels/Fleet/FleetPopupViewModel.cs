using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using FS1.Backend;
using FS1.Cms;
using FS1.Core.Base;
using FS1.Models;
using FS1.Network;

namespace FS1.ViewModels.Fleet
{
    /// <summary>
    /// Read-only presentation model for the 함대 편성(FleetPopup) popup. Drives the dock/fleet tab
    /// strip, the left pane (a dock ship list OR a 10-slot fleet grid with level-gated lock slots),
    /// the right ship-detail pane (FAKE stats + the ship's navigator roster), and the 항해사 선택
    /// (navigator picker) overlay.
    ///
    /// Real data: the user's ships (id / ship_no / fleet_idx / assigned crew roster — FleetStore),
    /// the crew roster + per-crew ship assignment (CrewStore), the crew display name/icon and ship
    /// navigator capacity (CMS), and the user's captain level (Exp item amount → CmsEx). The per-ship
    /// stats (속도=Knot / 선창=CargoCapacity / 전투력=CombatPower) and the header 전투력 total are
    /// CMS-driven (CmsShipRow.Knot / CargoCapacity / CombatPower) — this is the CLIENT DISPLAY path
    /// only. Combat power is NOT serialized in any fleet DTO: the go server and localbackend each
    /// compute it on demand when needed (a future port-entry condition), so the client sums it here
    /// independently from fleetStore.Ships + CMS, mode-agnostically.
    ///
    /// Display-only: it never mutates a store. The ONE mutation is <see cref="IFleetBackend.ChangeFleetAsync"/>
    /// (compose a ship into fleet 1 with its selected crew, or remove it back to the dock); the
    /// response refreshes FleetStore/CrewStore, which raise <see cref="IFleetStore.ShipUpdated"/> etc.
    /// → <see cref="FleetChanged"/> so the popup re-renders. The View observes the interactive UI
    /// state (<see cref="CurrentTab"/>, <see cref="SelectedShipRaw"/>, <see cref="PickerOpen"/>) via
    /// ReactiveProperty and the store-data changes via <see cref="FleetChanged"/>. Registered as a DI
    /// singleton; the View re-reads live state on every open.
    /// </summary>
    public sealed class FleetPopupViewModel : ViewModelBase
    {
        // Fleet index this popup composes into. Single-fleet client (FleetStore.FirstFleetIdx == 1);
        // the 2함대 tab is a not-yet-available guard.
        private const int ComposeFleetIdx = FleetStore.FirstFleetIdx;

        // The dock is fleet_idx 0 (ships with no fleet). Removing a ship targets this index.
        private const int DockFleetIdx = 0;

        // The 10 fleet slots: slot 0 (index 0) is always unlocked; slots 1..9 open at these captain
        // levels (index i-1 → the level gating slot i). Matches the reference design's per-slot
        // unlock ladder. A locked slot renders a "선장 Lv N 달성 시 개방" note and no ship.
        private static readonly int[] SlotUnlockLevels = { 5, 10, 15, 20, 25, 30, 35, 40, 45 };

        // ConstraintMessage key toasted when the player taps the 2함대 tab (a not-yet-available
        // feature). The key may not exist in the table yet — CmsLocalization.Get returns the fallback.
        public const string SecondFleetBlockKey = "Loc_FeatureNotYetAvailable";

        // ConstraintMessage key toasted when composing a dock ship into fleet 1 would exceed the
        // fleet's unlocked slots (the pre-flight guard for the go/localbackend FleetSlotLocked
        // reject — see TryGetComposeBlockKey). Mirrors the SecondFleetBlockKey client-guard pattern.
        public const string ComposeBlockKey = "Loc_FleetSlotLocked";

        // ConstraintMessage key toasted when a fleet-composition change (compose / crew placement /
        // remove) is attempted while the 1함대 is NOT moored at the settlement (homestead) port —
        // the fleet must be docked at 정착지 to be reconfigured (see TryGetFleetChangeBlockKey).
        public const string NotAtSettlementBlockKey = "Loc_FleetNotAtSettlement";

        private readonly IFleetStore fleetStore;
        private readonly ICrewStore crewStore;
        private readonly IItemStore itemStore;
        private readonly ICmsProvider cms;
        private readonly IFleetBackend fleetBackend;

        // Interactive UI state the View observes. Current tab (Dock / Fleet1) — the 2함대 tab never
        // becomes current (it only toasts). Selection is by ship id (0 = none): both a dock ship and
        // an in-fleet ship carry an id, so one property serves both panes. Picker open flag toggles
        // the navigator-selection overlay.
        private readonly ReactiveProperty<FleetTab> currentTab = new(FleetTab.Fleet1);
        private readonly ReactiveProperty<ulong> selectedShipRaw = new(0);
        private readonly ReactiveProperty<bool> pickerOpen = new(false);

        // The navigator picker's working state (valid only while pickerOpen). The target ship the
        // roster is being composed for, the fleet index the confirm will move it into, the
        // formation slot (the fleet slot NUMBER: 1..10, front slot = 1 — 0 is the dock) the confirm
        // will place it at — CAPTURED at picker open so it stays stable through the flow — and the
        // running selected-crew set (order preserved — [0] becomes the captain server-side).
        private ShipId pickerTargetShip;
        private int pickerTargetFleetIdx;
        private int pickerTargetFormationIdx;
        private readonly List<CrewNo> pickerSelected = new();

        private bool observing;

        public FleetPopupViewModel(
            IFleetStore fleetStore, ICrewStore crewStore, IItemStore itemStore, ICmsProvider cms,
            IFleetBackend fleetBackend)
        {
            this.fleetStore = fleetStore;
            this.crewStore = crewStore;
            this.itemStore = itemStore;
            this.cms = cms;
            this.fleetBackend = fleetBackend;
        }

        /// <summary>The active tab (Dock or Fleet1). The View re-renders the left pane on change.</summary>
        public IReadOnlyReactiveProperty<FleetTab> CurrentTab => currentTab;

        /// <summary>The selected ship's raw id (0 = none). The View re-renders the detail pane on change.</summary>
        public IReadOnlyReactiveProperty<ulong> SelectedShipRaw => selectedShipRaw;

        /// <summary>Whether the navigator-selection overlay is open.</summary>
        public IReadOnlyReactiveProperty<bool> PickerOpen => pickerOpen;

        /// <summary>
        /// Raised when the underlying fleet/crew/item data changed (a roster move, a crew grant, an
        /// item change that shifts the captain level). The View rebuilds the whole popup. Folds the
        /// store events subscribed in <see cref="BeginObserving"/>.
        /// </summary>
        public event Action FleetChanged;

        // ── Store observation (drives the popup's live refresh) ──────────────────────────

        /// <summary>
        /// Start mirroring the fleet/crew/item store events onto <see cref="FleetChanged"/>.
        /// Idempotent. Called by the View on popup open; paired with <see cref="StopObserving"/>.
        /// Subscription lives in a method, never the ctor (DI_GUIDE Rule 3).
        /// </summary>
        public void BeginObserving()
        {
            if (observing)
            {
                return;
            }
            fleetStore.Loaded += OnStoreChanged;
            fleetStore.ShipUpdated += OnStoreChanged;
            crewStore.Loaded += OnStoreChanged;
            itemStore.ItemsChanged += OnStoreChanged;
            observing = true;
        }

        /// <summary>Stop mirroring the store events (see <see cref="BeginObserving"/>). Idempotent.</summary>
        public void StopObserving()
        {
            if (!observing)
            {
                return;
            }
            fleetStore.Loaded -= OnStoreChanged;
            fleetStore.ShipUpdated -= OnStoreChanged;
            crewStore.Loaded -= OnStoreChanged;
            itemStore.ItemsChanged -= OnStoreChanged;
            observing = false;
        }

        private void OnStoreChanged()
        {
            FleetChanged?.Invoke();
        }

        // ── Tab + selection ──────────────────────────────────────────────────────────────

        /// <summary>Switch tab (Dock / Fleet1). Clears the selection + closes the picker (fresh pane).</summary>
        public void SetTab(FleetTab tab)
        {
            if (tab == FleetTab.Fleet2)
            {
                // The 2함대 tab is a not-yet-available guard — never becomes current (the View toasts).
                return;
            }
            ClosePicker();
            selectedShipRaw.Value = 0;
            currentTab.Value = tab;
        }

        /// <summary>Select a ship by id (dock ship or in-fleet ship). Closes the picker.</summary>
        public void Select(ShipId shipId)
        {
            ClosePicker();
            selectedShipRaw.Value = shipId.Value;
        }

        /// <summary>
        /// Focus a specific ship on open (e.g. from a homestead ship click): switch to the tab that
        /// contains it (Dock when fleet_idx == 0, else Fleet1) and select it. No-op when the ship is
        /// not in the cache. Used by <c>FleetPopupFactory.Open(focusShipId)</c>.
        /// </summary>
        public void FocusShip(ShipId shipId)
        {
            Ship ship = FindShip(shipId.Value);
            if (ship == null)
            {
                return;
            }
            ClosePicker();
            currentTab.Value = ship.FleetIdx == DockFleetIdx ? FleetTab.Dock : FleetTab.Fleet1;
            selectedShipRaw.Value = shipId.Value;
        }

        /// <summary>True when a valid ship is selected (its Ship still exists in the store).</summary>
        public bool HasSelection => FindShip(selectedShipRaw.Value) != null;

        // The selected Ship (null when nothing valid is selected).
        private Ship SelectedShip => FindShip(selectedShipRaw.Value);

        private Ship FindShip(ulong rawId)
        {
            if (rawId == 0)
            {
                return null;
            }
            foreach (Ship ship in fleetStore.Ships)
            {
                if (ship.Id.Value == rawId)
                {
                    return ship;
                }
            }
            return null;
        }

        // ── Header (fleet combat power) ──────────────────────────────────────────────────

        /// <summary>
        /// Current-fleet 전투력 for the header = Σ member ships' CMS CombatPower over fleet
        /// <see cref="ComposeFleetIdx"/> (no crew term — the requirement defines fleet power as the
        /// ship-CombatPower sum only). A ship whose CMS row is missing contributes 0 (skipped).
        /// Client-display only: nothing on the wire carries combat power (see the class doc), so this
        /// reads fleetStore.Ships + CMS directly.
        /// </summary>
        public int CurrentFleetPower
        {
            get
            {
                int power = 0;
                foreach (Ship ship in fleetStore.Ships)
                {
                    if (ship.FleetIdx != ComposeFleetIdx)
                    {
                        continue;
                    }
                    CmsShipRow row = cms.GetShip(ship.No);
                    if (row != null)
                    {
                        power += row.CombatPower;
                    }
                }
                return power;
            }
        }

        // ── Left pane — dock ship list ───────────────────────────────────────────────────

        /// <summary>
        /// The dock ships (fleet_idx == 0), in store order. Each carries its id, display name
        /// (placeholder ship-no name), a CMS one-line stat summary, and whether it currently has any
        /// assigned crew.
        /// </summary>
        public List<ShipCardVm> BuildDockShips()
        {
            var list = new List<ShipCardVm>();
            foreach (Ship ship in fleetStore.Ships)
            {
                if (ship.FleetIdx != DockFleetIdx)
                {
                    continue;
                }
                int crewCount = ship.AssignedCrewNos?.Count ?? 0;
                list.Add(new ShipCardVm(
                    id: ship.Id,
                    name: ShipName(ship),
                    statLine: StatLine(ship.No.Value),
                    hasCrew: crewCount > 0,
                    crewCount: crewCount));
            }
            return list;
        }

        /// <summary>Number of dock ships (for the left-pane count caption).</summary>
        public int DockShipCount => BuildDockShips().Count;

        // ── Left pane — fleet 10-slot grid ───────────────────────────────────────────────

        /// <summary>
        /// The 10 fleet slots for fleet <see cref="ComposeFleetIdx"/>. Slot 0 is always unlocked;
        /// slots 1..9 unlock at <see cref="SlotUnlockLevels"/> vs the captain level. Each slot k is:
        /// Locked (level-gated, shows a req note); Filled (the fleet ship whose FleetFormationIdx ==
        /// k sits here); Empty (unlocked, no ship, AND k is the lowest empty unlocked slot — the one
        /// active 편성 target); or EmptyDisabled (unlocked + empty but NOT the lowest — a dimmed,
        /// non-composable placeholder). Ships place by FleetFormationIdx (NOT store order), mirroring
        /// the go/server fleet grid. A stray out-of-range or duplicate formation is skipped
        /// gracefully (first-wins) so a corrupt value never crashes the grid.
        /// </summary>
        public List<SlotVm> BuildFleetSlots()
        {
            var slots = new List<SlotVm>(10);

            // Map slot NUMBER (1-based) -> the fleet ship occupying it (first-wins on a stray
            // duplicate; an out-of-range formation is dropped). FleetFormationIdx IS the 1-based
            // slot number (formation 1 -> slot 1); dock ships carry 0 and are not in this fleet.
            var byFormation = new Dictionary<int, Ship>();
            foreach (Ship ship in fleetStore.Ships)
            {
                if (ship.FleetIdx != ComposeFleetIdx)
                {
                    continue;
                }
                int formation = ship.FleetFormationIdx;
                if (formation < 1 || formation > 10)
                {
                    continue;
                }
                if (!byFormation.ContainsKey(formation))
                {
                    byFormation[formation] = ship;
                }
            }

            int level = CaptainLevel;
            int firstEmpty = FirstEmptyFormationSlot;
            for (int i = 0; i < 10; i++)
            {
                int slotNo = i + 1; // 1-based slot number == the ship's FleetFormationIdx
                if (!IsSlotUnlocked(i, level))
                {
                    slots.Add(SlotVm.Locked(slotNo, $"선장 Lv {SlotUnlockLevels[i - 1]} 달성 시 개방"));
                    continue;
                }
                if (byFormation.TryGetValue(slotNo, out Ship ship))
                {
                    int crewCount = ship.AssignedCrewNos?.Count ?? 0;
                    slots.Add(SlotVm.Filled(slotNo, ship.Id, ShipName(ship), crewCount));
                }
                else if (slotNo == firstEmpty)
                {
                    slots.Add(SlotVm.Empty(slotNo));
                }
                else
                {
                    slots.Add(SlotVm.EmptyDisabled(slotNo));
                }
            }
            return slots;
        }

        /// <summary>
        /// The lowest unlocked fleet slot NUMBER (1-based) with no fleet ship at that formation, or
        /// -1 when every unlocked slot is occupied. This IS the FleetFormationIdx the client sends
        /// when composing a dock ship into the fleet (the single active 편성 target). Formation is
        /// 1-based (slot 1 = formation 1), matching the CMS DefaultShip seed + the go server contract
        /// "the client only ever offers the lowest empty unlocked slot".
        /// </summary>
        public int FirstEmptyFormationSlot
        {
            get
            {
                int level = CaptainLevel;
                var occupied = new HashSet<int>();
                foreach (Ship ship in fleetStore.Ships)
                {
                    if (ship.FleetIdx == ComposeFleetIdx)
                    {
                        occupied.Add(ship.FleetFormationIdx);
                    }
                }
                for (int i = 0; i < 10; i++)
                {
                    int slotNo = i + 1; // 1-based slot number == candidate FleetFormationIdx
                    if (IsSlotUnlocked(i, level) && !occupied.Contains(slotNo))
                    {
                        return slotNo;
                    }
                }
                return -1;
            }
        }

        /// <summary>Count of ships assigned to fleet <see cref="ComposeFleetIdx"/> (for the count caption).</summary>
        public int FleetShipCount
        {
            get
            {
                int n = 0;
                foreach (Ship ship in fleetStore.Ships)
                {
                    if (ship.FleetIdx == ComposeFleetIdx)
                    {
                        n++;
                    }
                }
                return n;
            }
        }

        /// <summary>Number of currently-unlocked fleet slots (for the "N / M 편성" count caption).</summary>
        public int UnlockedSlotCount
        {
            get
            {
                int level = CaptainLevel;
                int n = 0;
                for (int i = 0; i < 10; i++)
                {
                    if (IsSlotUnlocked(i, level))
                    {
                        n++;
                    }
                }
                return n;
            }
        }

        private bool IsSlotUnlocked(int index, int captainLevel)
        {
            if (index == 0)
            {
                return true;
            }
            return captainLevel >= SlotUnlockLevels[index - 1];
        }

        /// <summary>
        /// The captain (user) level from the cumulative Exp item amount (CmsEx). 0 when no Exp item is
        /// defined in CMS or no rows exist — every slot &gt;0 then reads as locked, which is the
        /// correct fail-closed default.
        /// </summary>
        public int CaptainLevel
        {
            get
            {
                int expItemNo = CmsEx.ExpItemNo;
                long totalExp = expItemNo != 0 ? itemStore.GetItemAmount(new ItemNo(expItemNo)) : 0;
                return CmsEx.UserLevelFromExp(totalExp);
            }
        }

        // ── Right pane — selected ship detail ────────────────────────────────────────────

        /// <summary>
        /// The detail-pane view-model for the current selection: CMS stats + the ship's navigator
        /// roster (assigned crew, from the ship's AssignedCrewNos) + capacity. Null when nothing valid
        /// is selected (the View then shows the empty hint).
        /// </summary>
        public ShipDetailVm BuildSelectedDetail()
        {
            Ship ship = SelectedShip;
            if (ship == null)
            {
                return null;
            }
            bool inDock = ship.FleetIdx == DockFleetIdx;
            int capacity = ShipCapacity(ship);

            var navRoster = new List<NavBoxVm>();
            if (ship.AssignedCrewNos != null)
            {
                foreach (CrewNo crewNo in ship.AssignedCrewNos)
                {
                    CmsCrewRow crewRow = cms.GetCrew(crewNo);
                    CmsItemRow item = crewRow?.ItemNoRow;
                    navRoster.Add(new NavBoxVm(
                        no: crewNo,
                        iconAddress: item?.Image,
                        grade: item?.ItemGrade ?? EItemGrade.Common));
                }
            }

            return new ShipDetailVm(
                shipId: ship.Id,
                name: ShipName(ship),
                inDock: inDock,
                stats: BuildStats(ship.No.Value),
                navRoster: navRoster,
                navCapacity: capacity,
                canAddNav: navRoster.Count < capacity);
        }

        // ── Navigator picker ─────────────────────────────────────────────────────────────

        /// <summary>
        /// Pre-flight guard for composing the selected ship into fleet <see cref="ComposeFleetIdx"/>.
        /// Returns the <see cref="ComposeBlockKey"/> ConstraintMessage key when the compose would
        /// exceed the fleet's unlocked slots (so the View toasts and never sends the doomed request),
        /// or null when it is allowed. Only a DOCK ship being composed ADDS a ship to the fleet;
        /// editing an in-fleet ship's roster (nav ＋) and 함대에서 제외 (move to dock) consume no new
        /// slot, so they are never blocked. Mirrors the go/localbackend FleetSlotLocked reject and the
        /// ProductionPopupViewModel client-guard convention (LOCALIZATION.md § B2).
        /// </summary>
        public string TryGetComposeBlockKey()
        {
            Ship ship = SelectedShip;
            if (ship == null || ship.FleetIdx != DockFleetIdx)
            {
                return null;
            }
            // No lowest-empty unlocked slot (FirstEmptyFormationSlot < 0) means the level-gated
            // fleet has no open slot to compose into (the FleetSlotLocked case).
            return FirstEmptyFormationSlot < 0 ? ComposeBlockKey : null;
        }

        /// <summary>
        /// Pre-flight guard for ANY fleet-composition change (compose, crew placement edit, remove).
        /// Returns the <see cref="NotAtSettlementBlockKey"/> ConstraintMessage key when the 1함대 is
        /// NOT moored at the settlement (homestead) port — reconfiguring a fleet requires it to be
        /// docked at 정착지 — or null when the change is allowed. The View checks this before opening
        /// the picker / issuing a remove, toasts the key, and returns (no changeFleet request sent).
        /// Uses the shared FleetDockStatus.IsDockedAtPort judgment (same as MainViewModel / the
        /// homestead dock visual).
        /// </summary>
        public string TryGetFleetChangeBlockKey()
        {
            CmsPortRow homePort = cms.GetPort(PortNoHomestead.Value);
            bool docked = homePort != null && FleetDockStatus.IsDockedAtPort(
                fleetStore.FirstFleet, homePort.PosX, homePort.PosY);
            return docked ? null : NotAtSettlementBlockKey;
        }

        /// <summary>
        /// Open the navigator picker for the currently-selected ship. A DOCK ship composes into
        /// fleet <see cref="ComposeFleetIdx"/>; an in-fleet ship keeps its current fleet index. The
        /// working selection is preloaded with the ship's current roster (empty for a bare dock ship).
        /// No-op when nothing valid is selected.
        /// </summary>
        public void OpenPickerForSelected()
        {
            Ship ship = SelectedShip;
            if (ship == null)
            {
                return;
            }
            pickerTargetShip = ship.Id;
            if (ship.FleetIdx == DockFleetIdx)
            {
                // A dock ship composes into the fleet at the current lowest-empty unlocked slot —
                // captured NOW so it is stable through the picker flow (the compose target).
                pickerTargetFleetIdx = ComposeFleetIdx;
                pickerTargetFormationIdx = FirstEmptyFormationSlot;
            }
            else
            {
                // An in-fleet roster edit keeps the ship at its CURRENT fleet + formation position.
                pickerTargetFleetIdx = ship.FleetIdx;
                pickerTargetFormationIdx = ship.FleetFormationIdx;
            }
            pickerSelected.Clear();
            if (ship.AssignedCrewNos != null)
            {
                pickerSelected.AddRange(ship.AssignedCrewNos);
            }
            pickerOpen.Value = true;
        }

        /// <summary>Close the navigator picker without composing (discards the working selection).</summary>
        public void ClosePicker()
        {
            pickerOpen.Value = false;
        }

        /// <summary>The target ship's navigator capacity (MaxAssignableCrew) while the picker is open.</summary>
        public int PickerCapacity => ShipCapacity(FindShip(pickerTargetShip.Value));

        /// <summary>The running count of crew selected in the picker.</summary>
        public int PickerSelectedCount => pickerSelected.Count;

        /// <summary>
        /// The picker candidate list: every ship-assignable crew (CmsCrewRow.CrewAssignType == Ship).
        /// Each carries selected/selectable state and a 승선중 marker + other-ship name when the crew is
        /// already aboard a DIFFERENT ship (blocked). A crew is selectable when it is not already
        /// selected here, not on another ship, and the running count is below capacity.
        /// </summary>
        public List<NavOptionVm> BuildNavOptions()
        {
            var list = new List<NavOptionVm>();
            int capacity = PickerCapacity;
            bool full = pickerSelected.Count >= capacity;
            foreach (Crew crew in crewStore.Crews)
            {
                CmsCrewRow crewRow = cms.GetCrew(crew.No);
                if (crewRow == null || crewRow.CrewAssignType != ECrewAssignType.Ship)
                {
                    continue;
                }

                bool selected = ContainsCrew(pickerSelected, crew.No);
                // Aboard a DIFFERENT ship than the picker target → blocked (승선중). The target ship's
                // own roster is not "elsewhere" — those crew are preselected and toggleable.
                ulong assignedId = crew.AssignedId.Value;
                bool onAnotherShip = assignedId != 0 && assignedId != pickerTargetShip.Value;
                bool selectable = !selected && !onAnotherShip && !full;

                CmsItemRow item = crewRow.ItemNoRow;
                list.Add(new NavOptionVm(
                    no: crew.No,
                    name: item?.Name ?? string.Empty,
                    iconAddress: item?.Image,
                    grade: item?.ItemGrade ?? EItemGrade.Common,
                    selected: selected,
                    onAnotherShip: onAnotherShip,
                    otherShipName: onAnotherShip ? OtherShipName(assignedId) : string.Empty,
                    selectable: selectable));
            }
            return list;
        }

        /// <summary>
        /// Toggle a crew in the picker's working selection. Deselect always works; select is blocked
        /// when the crew is on another ship or the selection is already at capacity (the picker View
        /// re-reads state after each toggle).
        /// </summary>
        public void ToggleCrew(CrewNo crewNo)
        {
            int idx = IndexOfCrew(pickerSelected, crewNo);
            if (idx >= 0)
            {
                pickerSelected.RemoveAt(idx);
                return;
            }
            if (IsCrewOnAnotherShip(crewNo))
            {
                return;
            }
            if (pickerSelected.Count >= PickerCapacity)
            {
                return;
            }
            pickerSelected.Add(crewNo);
        }

        /// <summary>
        /// Confirm the picker. With ≥1 crew selected, calls <see cref="IFleetBackend.ChangeFleetAsync"/>
        /// to move the target ship into <see cref="pickerTargetFleetIdx"/> with the selected roster
        /// (the compose-only-with-crew rule). With 0 selected, does NOTHING but close the picker (no
        /// compose). The response refreshes the stores → <see cref="FleetChanged"/>.
        /// </summary>
        public async UniTask ConfirmPickerAsync()
        {
            if (!pickerOpen.Value)
            {
                return;
            }
            ShipId target = pickerTargetShip;
            int fleetIdx = pickerTargetFleetIdx;
            int formationIdx = pickerTargetFormationIdx;
            var crewNos = new List<CrewNo>(pickerSelected);
            ClosePicker();

            if (crewNos.Count == 0)
            {
                // 0 crew selected → no compose (enforces "compose only with ≥1 crew").
                return;
            }
            await fleetBackend.ChangeFleetAsync(
                new DefaultFleetNo(fleetIdx), formationIdx, target, crewNos);
        }

        /// <summary>
        /// Remove the selected in-fleet ship back to the dock via
        /// <see cref="IFleetBackend.ChangeFleetAsync"/> (fleet 0, empty roster). No-op unless a valid
        /// in-fleet ship is selected.
        /// </summary>
        public async UniTask RemoveSelectedFromFleetAsync()
        {
            Ship ship = SelectedShip;
            if (ship == null || ship.FleetIdx == DockFleetIdx)
            {
                return;
            }
            // Remove-to-dock forces formation 0 (the dock always sits at position 0; the go/local
            // authority ignores the value for fleet 0, but 0 is passed for clarity).
            await fleetBackend.ChangeFleetAsync(
                new DefaultFleetNo(DockFleetIdx), 0, ship.Id, new List<CrewNo>());
        }

        public override void Dispose()
        {
            StopObserving();
            currentTab.Dispose();
            selectedShipRaw.Dispose();
            pickerOpen.Dispose();
            base.Dispose();
        }

        // ── Helpers ──────────────────────────────────────────────────────────────────────

        // The ship's navigator capacity (CMS MaxAssignableCrew); 0 when the row is missing.
        private int ShipCapacity(Ship ship)
        {
            if (ship == null)
            {
                return 0;
            }
            return cms.GetShip(ship.No)?.MaxAssignableCrew ?? 0;
        }

        // Placeholder display name derived from the ship's CMS row (its localized Name). The ship
        // INSTANCE has no per-ship name, so every ship of a given ship_no shows the same CMS name.
        private string ShipName(Ship ship)
        {
            return cms.GetShip(ship.No)?.Name ?? $"함선 {ship.No.Value}";
        }

        // The display name of the ship a crew is currently aboard (for the 승선중 marker); empty when
        // the ship is not in the cache.
        private string OtherShipName(ulong shipRawId)
        {
            Ship ship = FindShip(shipRawId);
            return ship != null ? ShipName(ship) : string.Empty;
        }

        private bool IsCrewOnAnotherShip(CrewNo crewNo)
        {
            foreach (Crew crew in crewStore.Crews)
            {
                if (crew.No.Value == crewNo.Value)
                {
                    ulong assignedId = crew.AssignedId.Value;
                    return assignedId != 0 && assignedId != pickerTargetShip.Value;
                }
            }
            return false;
        }

        private static bool ContainsCrew(List<CrewNo> list, CrewNo crewNo)
        {
            return IndexOfCrew(list, crewNo) >= 0;
        }

        private static int IndexOfCrew(List<CrewNo> list, CrewNo crewNo)
        {
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i].Value == crewNo.Value)
                {
                    return i;
                }
            }
            return -1;
        }

        // Display-only reference ceilings for the stat mini-bars (StatVm.Percent). These are NOT
        // CMS-authoritative caps — CmsShipRow has no per-stat max — only a sane upper bound so the
        // bar fill reads reasonably for the current ship data; a value at/over the ceiling clamps to
        // a full bar. Kept next to the sole StatLine/BuildStats users, not promoted to CMS.
        private const int SpeedBarMax = 30;         // Knot ceiling
        private const int CargoBarMax = 100;        // CargoCapacity ceiling
        private const int CombatPowerBarMax = 1000; // CombatPower ceiling

        // A one-line CMS stat summary for a dock ship card: 속도=Knot / 선창=CargoCapacity /
        // 전투력=CombatPower. Empty values (missing CMS row) read as 0.
        private string StatLine(int shipNo)
        {
            CmsShipRow row = cms.GetShip(new ShipNo(shipNo));
            int speed = row?.Knot ?? 0;
            int cargo = row?.CargoCapacity ?? 0;
            int power = row?.CombatPower ?? 0;
            return $"속도 {speed} · 선창 {cargo} · 전투력 {power}";
        }

        // The 3 CMS detail stats (속도=Knot / 선창=CargoCapacity / 전투력=CombatPower). 내구/화포 are
        // dropped — CmsShipRow carries no durability/cannon field. A missing CMS row reads all-zero.
        private List<StatVm> BuildStats(int shipNo)
        {
            CmsShipRow row = cms.GetShip(new ShipNo(shipNo));
            int speed = row?.Knot ?? 0;
            int cargo = row?.CargoCapacity ?? 0;
            int power = row?.CombatPower ?? 0;
            return new List<StatVm>(3)
            {
                new StatVm("속도", $"{speed} kn", Percent(speed, SpeedBarMax)),
                new StatVm("선창", $"{cargo} 칸", Percent(cargo, CargoBarMax)),
                new StatVm("전투력", power.ToString(), Percent(power, CombatPowerBarMax)),
            };
        }

        // Map a value into an integer percent [0,100] of max (for the stat mini-bars).
        private static int Percent(int value, int max)
        {
            if (max <= 0)
            {
                return 0;
            }
            int pct = (int)((value / (float)max) * 100f);
            if (pct < 0)
            {
                return 0;
            }
            return pct > 100 ? 100 : pct;
        }

        /// <summary>The three fleet tabs. Fleet2 is a not-yet-available guard (toasts, never current).</summary>
        public enum FleetTab
        {
            Dock,
            Fleet1,
            Fleet2,
        }

        /// <summary>One dock ship card (real ship data + CMS stat line).</summary>
        public readonly struct ShipCardVm
        {
            public ShipId Id { get; }
            public string Name { get; }
            public string StatLine { get; }
            public bool HasCrew { get; }
            public int CrewCount { get; }

            public ShipCardVm(ShipId id, string name, string statLine, bool hasCrew, int crewCount)
            {
                Id = id;
                Name = name;
                StatLine = statLine;
                HasCrew = hasCrew;
                CrewCount = crewCount;
            }
        }

        /// <summary>One fleet grid slot. State is Locked / Empty / Filled.</summary>
        public readonly struct SlotVm
        {
            public enum SlotState
            {
                Locked,
                Empty,
                EmptyDisabled,
                Filled,
            }

            public int SlotNo { get; }
            public SlotState State { get; }
            public ShipId ShipId { get; }
            public string Name { get; }
            public int CrewCount { get; }
            public string LockedNote { get; }

            private SlotVm(
                int slotNo, SlotState state, ShipId shipId, string name, int crewCount,
                string lockedNote)
            {
                SlotNo = slotNo;
                State = state;
                ShipId = shipId;
                Name = name;
                CrewCount = crewCount;
                LockedNote = lockedNote;
            }

            public static SlotVm Locked(int slotNo, string note) =>
                new SlotVm(slotNo, SlotState.Locked, default, null, 0, note);

            public static SlotVm Empty(int slotNo) =>
                new SlotVm(slotNo, SlotState.Empty, default, null, 0, null);

            // An unlocked-but-not-the-lowest-empty slot: dimmed, no ＋/편성, non-clickable.
            public static SlotVm EmptyDisabled(int slotNo) =>
                new SlotVm(slotNo, SlotState.EmptyDisabled, default, null, 0, null);

            public static SlotVm Filled(int slotNo, ShipId shipId, string name, int crewCount) =>
                new SlotVm(slotNo, SlotState.Filled, shipId, name, crewCount, null);
        }

        /// <summary>One CMS detail stat (label + display value + bar percent).</summary>
        public readonly struct StatVm
        {
            public string Label { get; }
            public string DisplayValue { get; }
            public int Percent { get; }

            public StatVm(string label, string displayValue, int percent)
            {
                Label = label;
                DisplayValue = displayValue;
                Percent = percent;
            }
        }

        /// <summary>The selected ship's detail (CMS stats + real navigator roster + capacity).</summary>
        public sealed class ShipDetailVm
        {
            public ShipId ShipId { get; }
            public string Name { get; }
            public bool InDock { get; }
            public IReadOnlyList<StatVm> Stats { get; }
            public IReadOnlyList<NavBoxVm> NavRoster { get; }
            public int NavCapacity { get; }
            public bool CanAddNav { get; }

            public int NavSelectedCount => NavRoster.Count;

            public ShipDetailVm(
                ShipId shipId, string name, bool inDock, IReadOnlyList<StatVm> stats,
                IReadOnlyList<NavBoxVm> navRoster, int navCapacity, bool canAddNav)
            {
                ShipId = shipId;
                Name = name;
                InDock = inDock;
                Stats = stats;
                NavRoster = navRoster;
                NavCapacity = navCapacity;
                CanAddNav = canAddNav;
            }
        }

        /// <summary>One assigned-crew icon box in the detail navigator section (real crew icon).</summary>
        public readonly struct NavBoxVm
        {
            public CrewNo No { get; }
            public string IconAddress { get; }
            public EItemGrade Grade { get; }

            public NavBoxVm(CrewNo no, string iconAddress, EItemGrade grade)
            {
                No = no;
                IconAddress = iconAddress;
                Grade = grade;
            }
        }

        /// <summary>One candidate crew row in the navigator picker (real crew data + picker state).</summary>
        public readonly struct NavOptionVm
        {
            public CrewNo No { get; }
            public string Name { get; }
            public string IconAddress { get; }
            public EItemGrade Grade { get; }
            public bool Selected { get; }
            public bool OnAnotherShip { get; }
            public string OtherShipName { get; }
            public bool Selectable { get; }

            public NavOptionVm(
                CrewNo no, string name, string iconAddress, EItemGrade grade, bool selected,
                bool onAnotherShip, string otherShipName, bool selectable)
            {
                No = no;
                Name = name;
                IconAddress = iconAddress;
                Grade = grade;
                Selected = selected;
                OnAnotherShip = onAnotherShip;
                OtherShipName = otherShipName;
                Selectable = selectable;
            }
        }
    }
}
