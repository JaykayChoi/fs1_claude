#if FS1_INCLUDE_LOCALBACKEND
using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using FS1.Backend;
using FS1.Backend.Dto;
using FS1.Cms;
using FS1.Network;
using FS1.Network.Core;
using FS1.Network.Errors;
using FS1.Network.L2C;

namespace FS1.Backend.Local
{
    // Cargo (선창) domain offline backend — the offline authority for fleet cargo moves
    // (LOCALBACKEND.md §4 Layer 3 / the go server's route/item/{load,unload}_cargo.go). It
    // implements ICargoBackend (LoadCargo / UnloadCargo / UnloadAllCargo) and is the offline
    // twin of those three go handlers.
    //
    // NOT a status loader (no ILocalStatusLoader): cargo has no status-load slot of its own —
    // a fleet's cargo rides the Fleet domain's FleetStatus (the fleets.cargo column, loaded by
    // LocalFleetBackend). This backend is mutation-ONLY. It does NOT own a model: it validates
    // against and mutates the SHARED LocalItemModel (the itemstore) + LocalFleetModel (the
    // fleet's cargo), the same DI singletons the Item/Fleet loaders populate — so the cheat-
    // defense invariant (validate against the in-memory Secure* models the loaders filled,
    // never a Store) holds without this backend ever loading anything itself. The freshness
    // guard reads BOTH models' LoadedForSaveId.
    //
    // The flow mirrors the go handlers and the established LocalFacility/Fleet pattern exactly:
    // validate every gate against the in-memory models BEFORE the first await (the tx), persist
    // in ONE tx (the cargo DB's composite items+fleets write), then AFTER commit (main thread
    // via the resumed SyncContext) mutate the models, refresh the backup, and publish the L2C
    // event AND — because offline publishing bypasses NetworkClientBase.DispatchResponseEffects
    // (the LOCALBACKEND.md GOTCHA) — the matching ItemDiffEvent so ItemStore updates (a load's
    // negative consume delta, an unload's post-state grant). On a tx throw the models are still
    // untouched (mutate-after-commit → model == DB), so the reject leaves them consistent.
    //
    // Reject codes mirror the go handlers, SPECIFIC reason per gate (handle:toast — the player
    // is told why, the game never closes): count <= 0 / non-goods item → InvalidParam; moving
    // (not docked) fleet → PortTooFar; cargoTotal + count > FleetCargoMax → FleetCargoFull;
    // itemstore short / cargo slot missing-or-short → InsufficientItem; storage-capacity
    // overflow on the unload grant → StorageCapacityExceeded. InvalidState is reserved for the
    // offline-only guards with no go analogue — the freshness guard (stale/never-loaded model;
    // the go server's genv is always live) and the tx-throw path — never a routine rejection.
    //
    // GetItem quest tracking on unload (NOT on load — server parity): the server's unload IS an
    // itemstore acquisition, so it accumulates a GetItem TrackDiff in the SAME tx (unload_cargo.go
    // wtrack.AccumulateToDiff keyed on the granted goods item_no, sized to the amount actually
    // moved). The offline path mirrors that via the standard 3-step LocalTrackBackend hook (the
    // Mail/Facility precedent): PrepareGetItemAccumulation BEFORE the tx (snapshot → TrackUpsertData),
    // the upsert written as the LAST step INSIDE LocalCargoDatabase.SaveUnloadCargoAsync's tx, then
    // ApplyAndPublish AFTER commit (model mirror + TrackDiffEvent). A load accumulates nothing
    // (cargo is not an inventory acquire), exactly as the server.
    public sealed class LocalCargoBackend : ICargoBackend
    {
        private readonly LocalBackend backend;
        private readonly ILocalCargoDatabase db;
        private readonly NetworkEventBus eventBus;
        private readonly ICmsProvider cms;

        // The SHARED in-memory itemstore model (the SAME DI singleton LocalItemBackend loads).
        // Cargo moves spend/grant against it: load validates the source stack's sufficiency +
        // reads its average_cost (the blend source), unload grants into it (stack-merge + the
        // blended absolute average_cost). NEVER `new`d here — validated against, never the Store.
        private readonly LocalItemModel itemModel;

        // The SHARED in-memory fleet model (the SAME DI singleton LocalFleetBackend loads,
        // which also owns the fleet's cargo manifest). Cargo moves read/mutate the FirstFleet's
        // cargo through it (ParseCargoSlots / ApplyCargo), validate the docked gate (IsMoving),
        // and publish the updated Fleet DTO.
        private readonly LocalFleetModel fleetModel;

        // The shared facility model — read-only here: LocalStorageGuard reads its
        // PlacedStorageCapacity for the unload grant's storage-capacity gate (the offline mirror
        // of the server's witem.ValidateOptionalDiff storage clause). The SAME DI singleton
        // LocalFacilityBackend maintains; this backend only READS its capacity, never mutates it.
        private readonly LocalFacilityModel facilityModel;

        // The shared Track authority (DI singleton — the SAME instance the status loader fills and
        // Mail/Facility/Cheat accumulate through). An unload grants goods into the itemstore, which
        // the server tracks as a GetItem acquisition; this backend hooks the SAME 3-step mechanism
        // (PrepareGetItemAccumulation → UpsertInTransaction inside the cargo tx → ApplyAndPublish).
        // Injecting the concrete is registration-free (it is registered .As<ILocalStatusLoader>()
        // .AsSelf()), and there is NO circular dependency — LocalTrackBackend does not inject the
        // cargo backend.
        private readonly LocalTrackBackend trackBackend;

        // Serializes the WHOLE of each mutation (validate → tx → mutate → publish) on this
        // instance, exactly like LocalFacility/FleetBackend.mutationLock. Both the itemstore and
        // the cargo are validated BEFORE the first await and mutated AFTER commit, so without
        // this lock two overlapping calls (a rapid double-click while the first awaits its tx)
        // could both validate the same pre-state and both commit — double-spending itemstore on
        // load, or double-granting on unload. Online the go server serializes every request per
        // session; offline this lock plays that role. ONE lock for all three methods because
        // they share the same item + fleet models.
        private readonly System.Threading.SemaphoreSlim mutationLock =
            new System.Threading.SemaphoreSlim(1, 1);

        // The hard-coded total cargo capacity (sum of all slot amounts) — the offline mirror of
        // genv.FleetCargoMax (100). Kept in lockstep with the server constant (a real per-fleet
        // capacity model would replace both together).
        private const long FleetCargoMax = 100;

        public LocalCargoBackend(
            LocalBackend backend, ILocalCargoDatabase db, NetworkEventBus eventBus,
            ICmsProvider cms, LocalItemModel itemModel, LocalFleetModel fleetModel,
            LocalFacilityModel facilityModel, LocalTrackBackend trackBackend)
        {
            this.backend = backend;
            this.db = db;
            this.eventBus = eventBus;
            this.cms = cms;
            this.itemModel = itemModel;
            this.fleetModel = fleetModel;
            this.facilityModel = facilityModel;
            this.trackBackend = trackBackend;
        }

        // item/loadCargo — move `count` of goods `itemNo` from the itemstore into the FirstFleet's
        // cargo. Faithful mirror of go handleLoadCargo. Gates IN ORDER (each its own reject code,
        // no state mutated until all pass): count <= 0 → InvalidParam; item not goods →
        // InvalidParam; fleet moving → PortTooFar; cargoTotal + count > FleetCargoMax →
        // FleetCargoFull; itemstore stack < count → InsufficientItem. The destination cargo slot's
        // AverageCost is blended (CargoCostBlend) from the existing slot + the SOURCE stack's
        // average_cost (count units at unitPrice = the source stack's average_cost); the source
        // stack's average_cost is UNCHANGED. NO quest tracking (cargo is not an inventory acquire).
        public async UniTask<NetworkResponse<ItemLoadCargo>> LoadCargoAsync(
            DefaultFleetNo fleetIdx, ItemNo itemNo, int count,
            Action<ItemLoadCargo> onSuccess = null,
            Action<Proto> onError = null)
        {
            await mutationLock.WaitAsync();
            try
            {
                // (1) param — count <= 0 → InvalidParam (go handleLoadCargo gate 1).
                if (count <= 0)
                {
                    return RejectLoad(EErrorCode.InvalidParam, onError);
                }

                // (2) Freshness guard (LOCALBACKEND.md G1) on BOTH shared models — a cargo move
                // validates/mutates the itemstore AND the fleet cargo, so both must have been
                // loaded for the currently active save. null = never loaded; a mismatch = a stale
                // singleton from a different save. The offline-only InvalidState reject.
                if (!ModelsFresh())
                {
                    return RejectLoad(EErrorCode.InvalidState, onError);
                }

                // (3) goods — unknown item / non-goods → InvalidParam (go gate 3). Only the goods
                // category may ride cargo; facility/unique/other types are rejected.
                int itemNoValue = (int)itemNo;
                if (!IsGoods(itemNoValue))
                {
                    return RejectLoad(EErrorCode.InvalidParam, onError);
                }

                // (4) fleet — the SINGLE active fleet is the offline FirstFleet (go
                // wfleet.FirstFleet). No fleet loaded = session corruption (status never ran) →
                // InvalidState (go gate 4's FirstFleet == nil is CodeInvalidState).
                if (!fleetModel.TryGetFirstEntry(out FleetModelEntry fleet))
                {
                    return RejectLoad(EErrorCode.InvalidState, onError);
                }

                // (5) docked — a moving (not docked) fleet rejects PortTooFar (go gate 5).
                if (fleetModel.IsMoving(fleet))
                {
                    return RejectLoad(EErrorCode.PortTooFar, onError);
                }

                // (6) capacity — total cargo (sum of slot amounts) must not exceed FleetCargoMax
                // after the load → FleetCargoFull (go gate 6).
                List<CargoSlot> slots = fleetModel.ParseCargoSlots(fleet);
                long cargoTotal = 0;
                foreach (CargoSlot s in slots)
                {
                    cargoTotal += s.Amount;
                }
                if (cargoTotal + count > FleetCargoMax)
                {
                    return RejectLoad(EErrorCode.FleetCargoFull, onError);
                }

                // (7) sufficiency — the itemstore must hold enough of the goods to move → else
                // InsufficientItem (go gate 7). Validated against the Secure* items model.
                if (!itemModel.HasStack(itemNoValue, count))
                {
                    return RejectLoad(EErrorCode.InsufficientItem, onError);
                }

                // Build the post-load cargo off a COPY (no model mutation until the tx commits).
                // The destination slot's AverageCost blends from the SOURCE stack's average_cost:
                // count units at unitPrice = the source stack's recorded cost. mergeCargo parity.
                int sourceCost = itemModel.StackAverageCost(itemNoValue);
                MergeCargoSlot(slots, itemNoValue, count, sourceCost);
                string newCargoJson = LocalFleetModel.MarshalCargoSlots(slots);

                long userId = backend.ActiveSaveId.Value.Value;

                // (8) Persist (the FIRST await) — itemstore consume + fleet cargo UPDATE in ONE
                // atomic tx. On a DB throw, reject InvalidState — the models are still untouched
                // (mutated only after commit), so model == DB holds.
                try
                {
                    await db.SaveLoadCargoAsync(userId, fleet.FleetIdx, itemNoValue, count, newCargoJson);
                }
                catch
                {
                    return RejectLoad(EErrorCode.InvalidState, onError);
                }

                // (9) After commit (main thread via the resumed SyncContext): mutate the models —
                // deduct the moved goods from the itemstore (the source average_cost is left
                // unchanged: SpendStack only changes amount), apply the new cargo manifest to the
                // fleet — refresh the write-driven backup once per committed tx, then publish.
                ItemModelEntry spent = itemModel.SpendStack(itemNoValue, count);
                fleetModel.ApplyCargo(fleet, slots);
                await backend.BackupVerifiedAsync(backend.OpenedSteamId.Value);

                // The itemstore consume delta (NEGATIVE amount) — the offline ItemDiffEvent bridge
                // (DispatchResponseEffects does not run offline; spends → negative deltas matched
                // by Id). Built from the spent entry's identity/display fields.
                var itemDiff = new List<Item>();
                if (spent != null)
                {
                    itemDiff.Add(new Item
                    {
                        Id = (ItemId)(ulong)spent.Id,
                        No = (ItemNo)spent.No,
                        Amount = (I64Id)(-(long)count),
                        Lv = spent.Lv,
                        Opt = spent.Opt,
                    });
                }

                // Publish the L2C ItemLoadCargo (updated Fleet + the consume ItemDiff) so any
                // direct subscriber ingests it like a server response, AND the ItemDiffEvent so
                // ItemStore reflects the consume (the manual offline bridge).
                // Wire-shape Fleet DTO (go ToProtoFleet parity), NOT the internal calculator-feed
                // ToDto. A cargo move only ever runs on a DOCKED (stationary) fleet, so ToWireDto
                // takes the stationary short-circuit and never touches the tilemap — null is safe.
                Fleet fleetDto = fleetModel.ToWireDto(fleet, null);
                var result = new ItemLoadCargo { Fleet = fleetDto, ItemDiff = itemDiff };
                eventBus.Publish<ItemLoadCargo>(result);
                if (itemDiff.Count > 0)
                {
                    eventBus.Publish(new ItemDiffEvent(itemDiff));
                }
                onSuccess?.Invoke(result);

                return new NetworkResponse<ItemLoadCargo> { IsSuccess = true, Data = result };
            }
            finally
            {
                mutationLock.Release();
            }
        }

        // item/unloadCargo — move `count` of `itemNo` from the FirstFleet's cargo back into the
        // itemstore. Faithful mirror of go handleUnloadCargo. Gates IN ORDER: count <= 0 →
        // InvalidParam; non-goods → InvalidParam; moving → PortTooFar; cargo slot missing or
        // amount < count → InsufficientItem; storage-capacity overflow → StorageCapacityExceeded.
        // The itemstore stack's average_cost is BLENDED (CargoCostBlend) from its current
        // amount/cost + the count units at the cargo slot's AverageCost (the incoming cost),
        // written ABSOLUTELY. The cargo slot is decremented (dropped at 0). The unload IS an
        // itemstore acquisition, so it accumulates a GetItem TrackDiff in the same tx (the server's
        // wtrack.AccumulateToDiff keyed on the granted goods item_no, sized to count).
        public async UniTask<NetworkResponse<ItemUnloadCargo>> UnloadCargoAsync(
            DefaultFleetNo fleetIdx, ItemNo itemNo, int count,
            Action<ItemUnloadCargo> onSuccess = null,
            Action<Proto> onError = null)
        {
            await mutationLock.WaitAsync();
            try
            {
                // (1) param.
                if (count <= 0)
                {
                    return RejectUnload(EErrorCode.InvalidParam, onError);
                }

                // (2) Freshness guard on both shared models.
                if (!ModelsFresh())
                {
                    return RejectUnload(EErrorCode.InvalidState, onError);
                }

                // (3) goods.
                int itemNoValue = (int)itemNo;
                if (!IsGoods(itemNoValue))
                {
                    return RejectUnload(EErrorCode.InvalidParam, onError);
                }

                // (4) fleet (FirstFleet).
                if (!fleetModel.TryGetFirstEntry(out FleetModelEntry fleet))
                {
                    return RejectUnload(EErrorCode.InvalidState, onError);
                }

                // (5) docked.
                if (fleetModel.IsMoving(fleet))
                {
                    return RejectUnload(EErrorCode.PortTooFar, onError);
                }

                // (6) cargo sufficiency — the slot must exist and hold at least count → else
                // InsufficientItem (go handleUnloadCargo gate 6).
                List<CargoSlot> slots = fleetModel.ParseCargoSlots(fleet);
                CargoSlot slot = FindSlot(slots, itemNoValue);
                if (slot == null || slot.Amount < count)
                {
                    return RejectUnload(EErrorCode.InsufficientItem, onError);
                }

                // (7) storage — the unload is an itemstore acquisition, so the grant must pass the
                // storage-capacity gate (go gate 7, auto via ValidateDiff). The net Goods increase
                // is `count` of itemNoValue; LocalStorageGuard validates used + net <= capacity
                // against the Secure* item/facility models. The offline analog of the server's
                // central storage clause; a New Goods-granting path MUST add this call.
                var grantForGate = new Dictionary<int, long> { { itemNoValue, count } };
                long used = LocalStorageGuard.UsedGoods(itemModel, cms);
                long net = LocalStorageGuard.NetGoodsDelta(grantForGate, cms);
                long capacity = facilityModel.PlacedStorageCapacity(cms);
                if (!LocalStorageGuard.Check(used, net, capacity))
                {
                    return RejectUnload(EErrorCode.StorageCapacityExceeded, onError);
                }

                // Compute the BLENDED absolute average_cost for the itemstore grant: blend the
                // itemstore stack's CURRENT (amount, cost) with the incoming count units at the
                // cargo slot's AverageCost. The shared formula (CargoCostBlend) is identical to
                // the server's finalizeItemActionInc blend. `owned` is the pre-grant amount.
                long owned = itemModel.OwnedAmount(itemNoValue);
                int oldCost = itemModel.StackAverageCost(itemNoValue);
                int blendedCost = CargoCostBlend.Blend(owned, oldCost, count, slot.AverageCost);

                // Decrement the cargo slot off a COPY (drop at 0) — no model mutation until commit.
                DecrementSlot(slots, itemNoValue, count);
                string newCargoJson = LocalFleetModel.MarshalCargoSlots(slots);

                long userId = backend.ActiveSaveId.Value.Value;
                var grants = new List<CargoGrant>
                {
                    new CargoGrant { ItemNo = itemNoValue, Count = count, AverageCost = blendedCost },
                };

                // GetItem 적립 (the server's unload_cargo.go wtrack.AccumulateToDiff mirror): the
                // unload grants `count` of the goods item_no into the itemstore, so accumulate it
                // PRE-mutation and thread the upsert into the SAME cargo tx (R2 offline same-tx).
                TrackUpsertData trackUpsert = trackBackend.PrepareGetItemAccumulation(
                    new Dictionary<int, long> { { itemNoValue, count } },
                    out TrackAccumulationResult trackResult);

                // (8) Persist (the FIRST await) — itemstore grant (+ absolute average_cost) + fleet
                // cargo UPDATE + the GetItem track upsert in ONE atomic tx. On a DB throw, reject
                // InvalidState (models untouched). The DB returns each granted stack's post-state row.
                List<ItemRow> granted;
                try
                {
                    granted = await db.SaveUnloadCargoAsync(
                        userId, fleet.FleetIdx, grants, newCargoJson, trackUpsert);
                }
                catch
                {
                    return RejectUnload(EErrorCode.InvalidState, onError);
                }

                // (9) After commit: mirror the DB grant post-state into the itemstore model (amount
                // + blended cost), apply the new cargo manifest to the fleet, refresh the backup,
                // then publish the L2C ItemUnloadCargo (updated Fleet + grant ItemDiff), the matching
                // ItemDiffEvent (post-state grants — the offline bridge), AND the GetItem TrackDiff.
                List<Item> itemDiff = ApplyGrantsAndBuildDiff(granted);
                fleetModel.ApplyCargo(fleet, slots);
                await backend.BackupVerifiedAsync(backend.OpenedSteamId.Value);

                // Wire-shape Fleet DTO (go ToProtoFleet parity), NOT the internal calculator-feed
                // ToDto. A cargo move only ever runs on a DOCKED (stationary) fleet, so ToWireDto
                // takes the stationary short-circuit and never touches the tilemap — null is safe.
                Fleet fleetDto = fleetModel.ToWireDto(fleet, null);
                var result = new ItemUnloadCargo { Fleet = fleetDto, ItemDiff = itemDiff };
                eventBus.Publish<ItemUnloadCargo>(result);
                if (itemDiff.Count > 0)
                {
                    eventBus.Publish(new ItemDiffEvent(itemDiff));
                }
                // GetItem 적립 반영: track 모델 미러 + TrackDiffEvent publish (커밋 후). null/no-change
                // 면 no-op (PrepareGetItemAccumulation 이 null 결과를 돌려준 호출과 짝).
                trackBackend.ApplyAndPublish(trackResult);
                onSuccess?.Invoke(result);

                return new NetworkResponse<ItemUnloadCargo> { IsSuccess = true, Data = result };
            }
            finally
            {
                mutationLock.Release();
            }
        }

        // item/unloadAllCargo — move the cargo hold back into the itemstore in ONE atomic tx,
        // filling the warehouse up to its remaining capacity (PARTIAL FILL) rather than rejecting
        // the whole batch on overflow. Faithful mirror of go handleUnloadAllCargo: the moved Goods
        // total is clamped to the storage headroom (capacity − used Goods, clamped at 0), spent
        // greedily in slot order — each goods slot moves min(slot.Amount, remaining room), its
        // leftover stays in the hold, and once the room is exhausted the remaining slots stay
        // loaded. E.g. warehouse 84/100 with 58 in cargo moves only 16 and leaves 42. Each moved
        // chunk grants with its slot's OWN AverageCost as the incoming cost (per-slot blend, sized
        // to the amount actually moved). An already-empty hold is an idempotent no-op success
        // (current Fleet snapshot, no tx); a full warehouse that can admit nothing rejects
        // StorageCapacityExceeded with no write. Gates: moving → PortTooFar; zero headroom →
        // StorageCapacityExceeded. No per-item param/goods gate (the whole hold moves); non-goods
        // cargo is defensively kept in the hold. Each moved chunk accumulates a GetItem TrackDiff
        // in the same tx, keyed on its slot's item_no, sized to the amount ACTUALLY moved (the
        // server's per-slot wtrack.AccumulateToDiff over `move`, not the full slot).
        public async UniTask<NetworkResponse<ItemUnloadAllCargo>> UnloadAllCargoAsync(
            DefaultFleetNo fleetIdx,
            Action<ItemUnloadAllCargo> onSuccess = null,
            Action<Proto> onError = null)
        {
            await mutationLock.WaitAsync();
            try
            {
                // (1) Freshness guard on both shared models.
                if (!ModelsFresh())
                {
                    return RejectUnloadAll(EErrorCode.InvalidState, onError);
                }

                // (2) fleet (FirstFleet).
                if (!fleetModel.TryGetFirstEntry(out FleetModelEntry fleet))
                {
                    return RejectUnloadAll(EErrorCode.InvalidState, onError);
                }

                // (3) docked.
                if (fleetModel.IsMoving(fleet))
                {
                    return RejectUnloadAll(EErrorCode.PortTooFar, onError);
                }

                List<CargoSlot> slots = fleetModel.ParseCargoSlots(fleet);

                // (4) Already empty → idempotent no-op success (no tx, current Fleet snapshot).
                // The empty ItemDiff matches the server's empty-diff reply (go gate: len==0).
                if (slots.Count == 0)
                {
                    Fleet emptyDto = fleetModel.ToWireDto(fleet, null);
                    var noop = new ItemUnloadAllCargo
                    {
                        Fleet = emptyDto,
                        ItemDiff = new List<Item>(),
                    };
                    eventBus.Publish<ItemUnloadAllCargo>(noop);
                    onSuccess?.Invoke(noop);
                    return new NetworkResponse<ItemUnloadAllCargo> { IsSuccess = true, Data = noop };
                }

                // Remaining placed-storage capacity in Goods units — the scalar spent greedily
                // across cargo slots, the offline mirror of go witem.GoodsHeadroom (capacity −
                // used Goods, clamped at 0). Read ONCE against the Secure* models before the tx.
                long capacity = facilityModel.PlacedStorageCapacity(cms);
                long room = capacity - LocalStorageGuard.UsedGoods(itemModel, cms);
                if (room < 0)
                {
                    room = 0;
                }

                // Build the merged grant (only the units that fit) AND the new cargo manifest (the
                // leftovers) in one pass. Each goods slot moves min(slot.Amount, remaining room);
                // its unmoved remainder stays in the hold, and once room is exhausted later goods
                // slots stay fully loaded. Each moved chunk grants with its slot's OWN AverageCost
                // as the incoming cost (per-slot blend, sized to the amount ACTUALLY moved). Each
                // slot is a distinct item_no in a well-formed cargo, so owned/oldCost are read per
                // slot from the live model (not mutated until post-commit, so reads stay pre-grant).
                // Non-goods cargo (defensive — a fleet should only ever hold goods) is never gated
                // and is kept in the hold as-is rather than dropped/granted (go parity).
                var grants = new List<CargoGrant>(slots.Count);
                var keptSlots = new List<CargoSlot>();
                foreach (CargoSlot s in slots)
                {
                    if (!IsGoods(s.ItemNo))
                    {
                        keptSlots.Add(s);
                        continue;
                    }

                    long move = System.Math.Min(s.Amount, room);
                    if (move > 0)
                    {
                        long owned = itemModel.OwnedAmount(s.ItemNo);
                        int oldCost = itemModel.StackAverageCost(s.ItemNo);
                        int blendedCost = CargoCostBlend.Blend(owned, oldCost, move, s.AverageCost);
                        grants.Add(new CargoGrant
                        {
                            ItemNo = s.ItemNo,
                            Count = move,
                            AverageCost = blendedCost,
                        });
                        room -= move;
                    }

                    // The unmoved remainder stays in the hold; a fully-moved slot is dropped (so an
                    // empty hold marshals to SQL NULL).
                    long leftover = s.Amount - move;
                    if (leftover > 0)
                    {
                        keptSlots.Add(new CargoSlot
                        {
                            ItemNo = s.ItemNo,
                            Amount = leftover,
                            AverageCost = s.AverageCost,
                        });
                    }
                }

                // Nothing fit (warehouse already full) → storage-cap toast, no write. Mirrors the
                // go handler: a partial fill that admits zero units rejects rather than committing
                // an empty move. No separate LocalStorageGuard.Check — the room clamp above
                // guarantees the granted Goods total never pushes used over capacity, so the gate's
                // invariant is honored by construction (exactly as the go handler skips ValidateDiff).
                if (grants.Count == 0)
                {
                    return RejectUnloadAll(EErrorCode.StorageCapacityExceeded, onError);
                }

                long userId = backend.ActiveSaveId.Value.Value;

                // The cargo keeps only the leftovers (an empty list marshals to SQL NULL).
                string newCargoJson = LocalFleetModel.MarshalCargoSlots(keptSlots);

                // GetItem 적립 (the server's per-slot wtrack.AccumulateToDiff over `move`): each moved
                // chunk grants its slot's item_no into the itemstore, sized to the amount ACTUALLY
                // moved (grant.Count), so fold the grants into {item_no: moved} and accumulate
                // PRE-mutation. Each slot is a distinct item_no in a well-formed cargo, but fold
                // defensively in case two slots share a no.
                var accGrants = new Dictionary<int, long>(grants.Count);
                foreach (CargoGrant g in grants)
                {
                    accGrants.TryGetValue(g.ItemNo, out long running);
                    accGrants[g.ItemNo] = running + g.Count;
                }
                TrackUpsertData trackUpsert = trackBackend.PrepareGetItemAccumulation(
                    accGrants, out TrackAccumulationResult trackResult);

                // (6) Persist (the FIRST await) — every grant + the cargo-clear UPDATE + the GetItem
                // track upsert in ONE tx.
                List<ItemRow> granted;
                try
                {
                    granted = await db.SaveUnloadCargoAsync(
                        userId, fleet.FleetIdx, grants, newCargoJson, trackUpsert);
                }
                catch
                {
                    return RejectUnloadAll(EErrorCode.InvalidState, onError);
                }

                // (7) After commit: mirror every grant into the itemstore model, empty the fleet's
                // cargo, refresh the backup, publish the L2C ItemUnloadAllCargo + the merged
                // ItemDiffEvent + the GetItem TrackDiff.
                List<Item> itemDiff = ApplyGrantsAndBuildDiff(granted);
                fleetModel.ApplyCargo(fleet, keptSlots);
                await backend.BackupVerifiedAsync(backend.OpenedSteamId.Value);

                // Wire-shape Fleet DTO (go ToProtoFleet parity), NOT the internal calculator-feed
                // ToDto. A cargo move only ever runs on a DOCKED (stationary) fleet, so ToWireDto
                // takes the stationary short-circuit and never touches the tilemap — null is safe.
                Fleet fleetDto = fleetModel.ToWireDto(fleet, null);
                var result = new ItemUnloadAllCargo { Fleet = fleetDto, ItemDiff = itemDiff };
                eventBus.Publish<ItemUnloadAllCargo>(result);
                if (itemDiff.Count > 0)
                {
                    eventBus.Publish(new ItemDiffEvent(itemDiff));
                }
                // GetItem 적립 반영: track 모델 미러 + TrackDiffEvent publish (커밋 후). null/no-change 면 no-op.
                trackBackend.ApplyAndPublish(trackResult);
                onSuccess?.Invoke(result);

                return new NetworkResponse<ItemUnloadAllCargo> { IsSuccess = true, Data = result };
            }
            finally
            {
                mutationLock.Release();
            }
        }

        // All THREE shared models a cargo move touches must have been loaded for the currently
        // active save — the offline freshness guard (LOCALBACKEND.md G1). A move validates/mutates
        // the itemstore (itemModel) AND the fleet cargo (fleetModel), and the unload path reads the
        // warehouse capacity from facilityModel.PlacedStorageCapacity — so a stale/never-loaded
        // facility model would gate the unload against the WRONG save's capacity (a save switch
        // where item+fleet reloaded but facility did not yet). Requiring all three fresh rejects
        // that window rather than admitting/denying an unload by a stale ceiling; the facility
        // model is loaded at login like the others, so this never spuriously rejects in the normal
        // flow. SaveId's == lifts to nullable, so null (never-loaded) and mismatch (stale) both fail.
        private bool ModelsFresh()
        {
            SaveId? active = backend.ActiveSaveId;
            return itemModel.LoadedForSaveId != null
                && itemModel.LoadedForSaveId == active
                && fleetModel.LoadedForSaveId != null
                && fleetModel.LoadedForSaveId == active
                && facilityModel.LoadedForSaveId != null
                && facilityModel.LoadedForSaveId == active;
        }

        // True when the item_no resolves to a Goods-type CMS row — the offline mirror of go
        // item.isGoodsItem. Only the goods category may ride cargo; an unknown item_no (null row)
        // or a non-goods type is rejected.
        private bool IsGoods(int itemNo)
        {
            CmsItemRow row = cms.GetItem(itemNo);
            return row != null && row.ItemType == EItemType.Goods;
        }

        // Mirrors every DB-granted post-state row into the shared itemstore model (amount +
        // blended absolute average_cost via ApplyGrantWithCost) and builds the POSITIVE post-state
        // ItemDiff for the ItemDiffEvent/L2C response. Post-state (not a delta) because ItemStore's
        // grant path upserts by Id to the post-state amount — the established offline grant bridge
        // (LocalItemModel.ApplyGrant + the mail/cheat grant pattern). One entry per granted row.
        private List<Item> ApplyGrantsAndBuildDiff(List<ItemRow> granted)
        {
            var itemDiff = new List<Item>(granted != null ? granted.Count : 0);
            if (granted == null)
            {
                return itemDiff;
            }
            foreach (ItemRow row in granted)
            {
                ItemModelEntry entry = itemModel.ApplyGrantWithCost(
                    row.ItemId, row.ItemNo, row.Amount, row.AverageCost, row.Lv, row.Opt);
                itemDiff.Add(itemModel.ToDto(entry));
            }
            return itemDiff;
        }

        // ── Pure cargo-slot helpers (the offline mirrors of genv.MergeCargo / decrementCargoSlot /
        // findCargoSlot). Operate on the parsed slot copy — no model state until ApplyCargo. ──

        // Merges `addAmount` units of `itemNo` (acquired at `unitPrice`) into the slot list — an
        // existing slot's amount grows and its AverageCost re-blends (CargoCostBlend), else a new
        // slot is appended. The offline mirror of genv.MergeCargo. Caller guarantees addAmount > 0.
        private static void MergeCargoSlot(
            List<CargoSlot> slots, int itemNo, long addAmount, int unitPrice)
        {
            foreach (CargoSlot s in slots)
            {
                if (s.ItemNo == itemNo)
                {
                    s.AverageCost = CargoCostBlend.Blend(s.Amount, s.AverageCost, addAmount, unitPrice);
                    s.Amount += addAmount;
                    return;
                }
            }
            slots.Add(new CargoSlot { ItemNo = itemNo, Amount = addAmount, AverageCost = unitPrice });
        }

        // Removes `amount` units of `itemNo` from its slot, dropping the slot when it reaches 0
        // (so an empty fleet marshals to NULL). The offline mirror of decrementCargoSlot. Caller
        // has validated the slot exists with >= amount.
        private static void DecrementSlot(List<CargoSlot> slots, int itemNo, long amount)
        {
            for (int i = 0; i < slots.Count; i++)
            {
                if (slots[i].ItemNo == itemNo)
                {
                    slots[i].Amount -= amount;
                    if (slots[i].Amount <= 0)
                    {
                        slots.RemoveAt(i);
                    }
                    return;
                }
            }
        }

        // Returns the slot for itemNo, or null when the fleet holds none. Mirror of findCargoSlot.
        private static CargoSlot FindSlot(List<CargoSlot> slots, int itemNo)
        {
            foreach (CargoSlot s in slots)
            {
                if (s.ItemNo == itemNo)
                {
                    return s;
                }
            }
            return null;
        }

        // Typed reject helpers — thin wrappers over the shared LocalReject.Create, one per L2C
        // payload (NetworkResponse is generic on the payload). LocalReject resolves the code's
        // Handle and publishes the Proto on the bus so ServerErrorService toasts it, matching the
        // online HandleError path.
        private NetworkResponse<ItemLoadCargo> RejectLoad(EErrorCode code, Action<Proto> onError)
        {
            return LocalReject.Create<ItemLoadCargo>(eventBus, code, onError);
        }

        private NetworkResponse<ItemUnloadCargo> RejectUnload(EErrorCode code, Action<Proto> onError)
        {
            return LocalReject.Create<ItemUnloadCargo>(eventBus, code, onError);
        }

        private NetworkResponse<ItemUnloadAllCargo> RejectUnloadAll(
            EErrorCode code, Action<Proto> onError)
        {
            return LocalReject.Create<ItemUnloadAllCargo>(eventBus, code, onError);
        }
    }
}
#endif
