using System;
using System.Collections.Generic;
using FS1.Cms;
using FS1.Network;
using FS1.Network.Core;
using FS1.Network.Clients;
using FS1.Network.L2C;
using UnityEngine;

namespace FS1.Models
{
    public class FleetStore : IFleetStore, IDisposable
    {
        // Single-fleet client assumption: every fleet operation targets index 1.
        // Multi-fleet support is out of scope; expand here when introduced.
        public const int FirstFleetIdx = 1;

        // Initial speed assigned to the client's local ShipController before
        // the first server FleetStatus arrives. Matches the server's
        // genv.OceanFleetSpeed (the two constants are kept equal — see
        // OceanConstants for the mirroring rule) so the first frame of movement
        // uses the same speed the server will assert in its response. Once a real fleet
        // row populates the cache, ApplyFleetMovement reads (float)fleet.Speed
        // and overrides this default via ShipController.SetSpeed.
        //
        // The canonical value lives in FS1.Core.Ocean.OceanConstants so the
        // Core/Backend layers can reach it without depending on FS1.Models.
        // This field re-exports it for source-compatibility with existing callers.
        public const float OceanFleetSpeedDefault = FS1.Core.Ocean.OceanConstants.OceanFleetSpeed;

        private readonly NetworkEventBus eventBus;
        private readonly ILobbyClient lobby;

        private List<Fleet> fleets = new();

        // Ships ride the fleet domain surface: the full list arrives on
        // FleetStatus.Ships (full replace) and roster changes arrive on
        // FleetAssignCrew.Ships (per-entry upsert — the response carries the
        // target ship plus every ship that lost crews). A ship's AssignedCrewNos
        // is the cabin-ordered roster ([0] = the captain) the server derives from
        // crews; the store never recomputes it. Map-keyed by ship instance id
        // (the FacilityStore precedent) because assignCrew carries an ARRAY of
        // affected ships, each upserting by id; `ships` is the materialized list
        // VIEW the IReadOnlyList consumers iterate, rebuilt on every change.
        private readonly Dictionary<ShipId, Ship> shipsById = new();
        private List<Ship> ships = new();

        // The shipyard snapshot — rides the fleet-status surface (FleetStatus.Shipyard) and is
        // refreshed by fleet/buildShip + fleet/getShip replies. Pure display cache (no Secure*, no
        // validation — the LocalShipyardBackend / go server is the authority); null until the first
        // FleetStatus arrives. The single publisher of shipyard state is the fleet-status surface.
        private Shipyard shipyard;

        public IReadOnlyList<Fleet> Fleets => fleets;
        public IReadOnlyList<Ship> Ships => ships;
        public Shipyard Shipyard => shipyard;

        // The first fleet, matched by fleet No (FirstFleetIdx) — NOT list index — so a
        // future multi-fleet roster cannot pick the wrong entry. Null when no fleet with
        // No == FirstFleetIdx is loaded. Mirrors HomesteadShipArrivalBinder.GetPrimaryFleet.
        public Fleet FirstFleet
        {
            get
            {
                for (int i = 0; i < fleets.Count; i++)
                {
                    if (fleets[i].No.Value == FirstFleetIdx)
                    {
                        return fleets[i];
                    }
                }
                return null;
            }
        }

        public event Action Loaded;
        public event Action FleetTargetUpdated;
        public event Action<FS1.Network.FleetWaypoints> FleetPathReceived;
        // Raised when an assignCrew response changed one or more ships' rosters.
        public event Action ShipUpdated;
        // Raised when the shipyard snapshot changed (status load, buildShip, or getShip).
        public event Action ShipyardChanged;
        // Raised by RefreshFleetCache after a cargo move updates the cached fleet's cargo. See
        // the IFleetStore.FleetCargoChanged doc: a movement-silent signal that cargo CONTENTS
        // changed, so hold-displaying UIs (StoragePopup ship-hold) can re-render.
        public event Action FleetCargoChanged;

        public FleetStore(NetworkEventBus eventBus, ILobbyClient lobby)
        {
            this.eventBus = eventBus;
            this.lobby = lobby;
            eventBus.Subscribe<FleetStatus>(HandleFleetStatus);
            eventBus.Subscribe<FleetTarget>(HandleFleetTarget);
            eventBus.Subscribe<FleetArrive>(HandleFleetArrive);
            eventBus.Subscribe<FS1.Network.L2C.FleetPath>(HandleFleetPath);
            eventBus.Subscribe<FleetAssignCrew>(HandleFleetAssignCrew);
            eventBus.Subscribe<FleetChangeFleet>(HandleFleetChangeFleet);
            eventBus.Subscribe<FleetBuildShip>(HandleFleetBuildShip);
            eventBus.Subscribe<FleetGetShip>(HandleFleetGetShip);
            eventBus.Subscribe<TradeBuy>(HandleTradeBuy);
            eventBus.Subscribe<TradeSell>(HandleTradeSell);
            eventBus.Subscribe<ItemLoadCargo>(HandleItemLoadCargo);
            eventBus.Subscribe<ItemUnloadCargo>(HandleItemUnloadCargo);
            eventBus.Subscribe<ItemUnloadAllCargo>(HandleItemUnloadAllCargo);
            // The 4 facility consume responses carry an OPTIONAL Fleet, populated only when the
            // online authority drew the shortfall from the docked 선창 cargo fallback. See
            // RefreshFleetCacheIfPresent for the absent-fleet sentinel.
            eventBus.Subscribe<FacilityBuy>(HandleFacilityBuy);
            eventBus.Subscribe<FacilityStatus>(HandleFacilityStatus);
            eventBus.Subscribe<FacilityAddProducedCount>(HandleFacilityAddProducedCount);
            eventBus.Subscribe<FacilityLevelUpStorage>(HandleFacilityLevelUpStorage);
            lobby.OnSessionExpired += HandleSessionExpired;
        }

        public void Dispose()
        {
            eventBus.Unsubscribe<FleetStatus>(HandleFleetStatus);
            eventBus.Unsubscribe<FleetTarget>(HandleFleetTarget);
            eventBus.Unsubscribe<FleetArrive>(HandleFleetArrive);
            eventBus.Unsubscribe<FS1.Network.L2C.FleetPath>(HandleFleetPath);
            eventBus.Unsubscribe<FleetAssignCrew>(HandleFleetAssignCrew);
            eventBus.Unsubscribe<FleetChangeFleet>(HandleFleetChangeFleet);
            eventBus.Unsubscribe<FleetBuildShip>(HandleFleetBuildShip);
            eventBus.Unsubscribe<FleetGetShip>(HandleFleetGetShip);
            eventBus.Unsubscribe<TradeBuy>(HandleTradeBuy);
            eventBus.Unsubscribe<TradeSell>(HandleTradeSell);
            eventBus.Unsubscribe<ItemLoadCargo>(HandleItemLoadCargo);
            eventBus.Unsubscribe<ItemUnloadCargo>(HandleItemUnloadCargo);
            eventBus.Unsubscribe<ItemUnloadAllCargo>(HandleItemUnloadAllCargo);
            eventBus.Unsubscribe<FacilityBuy>(HandleFacilityBuy);
            eventBus.Unsubscribe<FacilityStatus>(HandleFacilityStatus);
            eventBus.Unsubscribe<FacilityAddProducedCount>(HandleFacilityAddProducedCount);
            eventBus.Unsubscribe<FacilityLevelUpStorage>(HandleFacilityLevelUpStorage);
            lobby.OnSessionExpired -= HandleSessionExpired;
        }

        // FleetStatus carries the FULL fleet AND ship lists — both replace
        // (the status full-replace convention every store follows).
        private void HandleFleetStatus(FleetStatus data)
        {
            fleets = data.Fleets ?? new List<Fleet>();

            shipsById.Clear();
            if (data.Ships != null)
            {
                foreach (Ship ship in data.Ships)
                {
                    shipsById[ship.Id] = ship;
                }
            }
            RebuildShipView();

            // Shipyard rides the fleet-status surface (FleetStatus.Shipyard). A full-replace like
            // the fleet/ship lists — a null value (an older server / an unpopulated status) leaves
            // the cache untouched rather than nulling a previously-loaded shipyard.
            if (data.Shipyard != null)
            {
                shipyard = data.Shipyard;
                ShipyardChanged?.Invoke();
            }

            Loaded?.Invoke();
        }

        // fleet/buildShip reply: the deducted materials (data.ItemDiff) are applied by ItemStore via
        // the endpoint-agnostic ItemDiffEvent bridge (online DispatchResponseEffects; localbackend
        // LocalShipyardBackend publishes it). When a docked-선창 build drew part of its materials from
        // the FirstFleet's cargo the reply ALSO carries the updated Fleet (data.Fleet present only
        // then), so refresh the cached fleet's cargo — a build that consumed 선창 changes cargo
        // CONTENTS with no movement (RefreshFleetCacheIfPresent no-ops when Fleet is absent, i.e. an
        // itemstore-only build). Then refresh the shipyard snapshot.
        private void HandleFleetBuildShip(FleetBuildShip data)
        {
            RefreshFleetCacheIfPresent(data?.Fleet);
            if (data?.Shipyard == null)
            {
                return;
            }
            shipyard = data.Shipyard;
            ShipyardChanged?.Invoke();
        }

        // fleet/getShip reply: the newly-built ship joins the ship cache (upsert by id) and the
        // shipyard snapshot advances (build slot cleared, exp/level raised).
        private void HandleFleetGetShip(FleetGetShip data)
        {
            if (data == null)
            {
                return;
            }
            if (data.Ship != null)
            {
                shipsById[data.Ship.Id] = data.Ship;
                RebuildShipView();
                ShipUpdated?.Invoke();
            }
            if (data.Shipyard != null)
            {
                shipyard = data.Shipyard;
                ShipyardChanged?.Invoke();
            }
        }

        // assignCrew response: upsert every affected ship (target + roster losers).
        // Empty/absent ship list means this assignCrew touched no ships (e.g. a
        // facility-side assignment) — nothing to apply here.
        private void HandleFleetAssignCrew(FleetAssignCrew data)
        {
            if (data?.Ships == null || data.Ships.Count == 0)
            {
                return;
            }
            foreach (Ship ship in data.Ships)
            {
                shipsById[ship.Id] = ship;
            }
            RebuildShipView();
            ShipUpdated?.Invoke();
        }

        // changeFleet response: the single moved Ship carries its new fleet_idx AND its new
        // roster (dock↔fleet move). Upsert it by id and raise the same ShipUpdated signal the
        // assignCrew path raises. changeFleet returns ONLY this one moved Ship, and that is
        // sufficient because the client never triggers a cross-ship crew steal through changeFleet:
        // the navigator picker forbids selecting a crew already aboard a different ship (it marks it
        // 승선중 / non-selectable), so no roster-loser ship exists to go stale here. (Contrast the
        // assignCrew path, whose response DOES carry every affected ship.) Absent Ship = nothing to apply.
        private void HandleFleetChangeFleet(FleetChangeFleet data)
        {
            if (data?.Ship == null)
            {
                return;
            }
            shipsById[data.Ship.Id] = data.Ship;
            RebuildShipView();
            ShipUpdated?.Invoke();
        }

        private void RebuildShipView()
        {
            ships = new List<Ship>(shipsById.Values);
        }

        // FleetTarget responses always carry a single fleet (the one whose
        // target was set). Match by No against the cached fleet; if the cache
        // is empty or has no match, seed it with the server reply so consumers
        // can still react.
        private void HandleFleetTarget(FleetTarget data)
        {
            ApplySingleFleetReply(data?.Fleet);
        }

        // FleetArrive responses also carry a single updated fleet (PosXY now
        // equals TargetXY; the wire MoveStartUnixSec is 0 — the authority's
        // stationary short-circuit zeroes it even though the stored row keeps
        // the arrival time). Same cache-update + notification path as
        // FleetTarget.
        private void HandleFleetArrive(FleetArrive data)
        {
            ApplySingleFleetReply(data?.Fleet);
        }

        private void ApplySingleFleetReply(Fleet fleet)
        {
            if (fleet == null)
            {
                Debug.LogWarning("[FleetStore] ApplySingleFleetReply called with null fleet — skipped");
                return;
            }

            bool replaced = false;
            for (int i = 0; i < fleets.Count; i++)
            {
                if (fleets[i].No.Equals(fleet.No))
                {
                    fleets[i] = fleet;
                    replaced = true;
                    break;
                }
            }

            if (!replaced)
            {
                fleets = new List<Fleet> { fleet };
            }

            FleetTargetUpdated?.Invoke();
        }

        // trade/buy and item/{load,unload,unloadAll}Cargo all return an updated Fleet whose
        // cargo totals changed but whose movement state (pos/target) did not. They share ONE
        // silent cache-refresh body (RefreshFleetCache): replace the cached fleet in place so the
        // next capacity check (e.g. the next MarketBuyPopup / StoragePopup open) computes the
        // correct remaining capacity, WITHOUT raising FleetTargetUpdated (a movement signal). The
        // popups read CargoUsed live on open, so no event is needed; without this refresh the
        // store would keep the pre-move cargo and the next move could fail the server capacity gate.
        private void HandleTradeBuy(TradeBuy data) => RefreshFleetCache(data?.Fleet);

        // trade/sell is the inverse of buy: the response Fleet carries the post-sale cargo (a slot
        // decremented, or removed when fully sold). Refresh the cache the same silent way so the
        // MarketPopup sell list — which reads FirstFleet.Cargos — reflects the reduced/removed
        // quantity the moment TradeStore raises GoodsChanged (FleetStore is subscribed BEFORE
        // TradeStore, so the cargo is already refreshed when the sell-list rebuild reads it).
        private void HandleTradeSell(TradeSell data) => RefreshFleetCache(data?.Fleet);

        private void HandleItemLoadCargo(ItemLoadCargo data) => RefreshFleetCache(data?.Fleet);

        private void HandleItemUnloadCargo(ItemUnloadCargo data) => RefreshFleetCache(data?.Fleet);

        private void HandleItemUnloadAllCargo(ItemUnloadAllCargo data) => RefreshFleetCache(data?.Fleet);

        // facility/{buy,changeProduction-status,addProducedCount,levelUpStorage} responses carry an
        // OPTIONAL Fleet that is populated ONLY when the consume drew its material shortfall from the
        // docked 선창 cargo fallback (otherwise the field is the absent sentinel — see
        // RefreshFleetCacheIfPresent). When present, the cached fleet's cargo totals changed exactly
        // like a load/unload, so this syncs the cache the same silent (movement-free) way. The
        // localbackend does the same draw but resyncs the fleet through FacilityStatus/FleetStatus,
        // not this field.
        private void HandleFacilityBuy(FacilityBuy data) => RefreshFleetCacheIfPresent(data?.Fleet);

        private void HandleFacilityStatus(FacilityStatus data) => RefreshFleetCacheIfPresent(data?.Fleet);

        private void HandleFacilityAddProducedCount(FacilityAddProducedCount data) =>
            RefreshFleetCacheIfPresent(data?.Fleet);

        private void HandleFacilityLevelUpStorage(FacilityLevelUpStorage data) =>
            RefreshFleetCacheIfPresent(data?.Fleet);

        // Guarded variant of RefreshFleetCache for the OPTIONAL facility Fleet field. The field is a
        // reference type that deserializes NON-null even when the server omitted it, carrying the
        // fleet_idx==0 "absent" sentinel (the DefaultFleet No is 1, so a real fleet never has No 0).
        // Skip both null and that sentinel — a cargo draw did NOT happen, so the cache must not be
        // overwritten with an empty/zeroed fleet; only a genuinely populated fleet (No != 0) syncs.
        private void RefreshFleetCacheIfPresent(Fleet fleet)
        {
            if (fleet == null || fleet.No.Value == 0)
            {
                return;
            }
            RefreshFleetCache(fleet);
        }

        // Silently replace the cached fleet matching `fleet.No`, or seed a single-element list if
        // none is cached yet. nil fleet (a response without a Fleet) is a no-op. Raises NO event —
        // see the cargo/buy handlers above for why this is a pure cache refresh.
        private void RefreshFleetCache(Fleet fleet)
        {
            if (fleet == null)
            {
                return;
            }
            bool replaced = false;
            for (int i = 0; i < fleets.Count; i++)
            {
                if (fleets[i].No.Equals(fleet.No))
                {
                    fleets[i] = fleet;
                    replaced = true;
                    break;
                }
            }
            if (!replaced)
            {
                fleets = new List<Fleet> { fleet };
            }
            // Notify hold-displaying UIs that cargo contents changed. Fires AFTER the cache is
            // updated (this runs inside PublishL2CResponse, so a subscriber rebuilding from
            // FirstFleet.Cargos sees the fresh cargo — unlike the response onSuccess callback,
            // which the transport invokes BEFORE PublishL2CResponse). Still movement-silent.
            FleetCargoChanged?.Invoke();
        }

        private void HandleFleetPath(FS1.Network.L2C.FleetPath data)
        {
            if (data?.Path == null) return;
            if (fleets.Count > 0 && fleets[0].No.Equals(data.Path.No))
            {
                FleetPathReceived?.Invoke(data.Path);
            }
        }

        public void Clear()
        {
            fleets = new List<Fleet>();
            shipsById.Clear();
            ships = new List<Ship>();
            shipyard = null;
        }

        private void HandleSessionExpired()
        {
            Clear();
            Debug.Log("[FleetStore] Session expired, data cleared");
        }
    }
}
