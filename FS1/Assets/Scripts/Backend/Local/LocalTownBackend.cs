#if FS1_INCLUDE_LOCALBACKEND
using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using FS1.Backend;
using FS1.Backend.Dto;
using FS1.Backend.Local.World;
using FS1.Cms;
using FS1.Network;
using FS1.Network.Core;
using FS1.Network.Errors;
using FS1.Network.L2C;

namespace FS1.Backend.Local
{
    // SERVER-PARITY: go/lobbyd/route/town/invest.go#handleInvest — change both sides
    // Town (상업 발전/투자) domain localbackend — the localbackend authority for the gold-consuming
    // commerce investment. It implements ITownBackend (Invest) and is the localbackend twin of the go
    // handler route/town/invest.go.
    //
    // PURE COMPOSITION — no own price/economy model. Town owns no NEW persisted economy state: the
    // commerce exp + the per-port accumulator live in the SHARED Secure* LocalTownCommerceModel /
    // LocalTownInvestAccumModel the town loaders populate (the SAME singletons the economy seam reads/
    // writes), and the gold rides the SHARED LocalItemModel. This backend validates against those
    // in-memory models (never a Store), charges gold in its own one-table tx (LocalTownDatabase), then
    // applies the commerce/accum effect through the economy seam.
    //
    // FLOW (faithful mirror of go handleInvest + the LocalTradeBackend pattern): validate every gate
    // against the in-memory models BEFORE the first await (the gold tx), persist the gold debit in ONE
    // tx, then AFTER commit (main thread via the resumed SyncContext) deduct the gold from the
    // itemstore, apply the commerce/accum gain through economy.Invest (its own post-commit best-effort
    // Redis-mirror persistence — the gold is already durable), refresh the backup, and publish the L2C
    // event AND — because localbackend publishing bypasses NetworkClientBase.DispatchResponseEffects
    // (the LOCALBACKEND.md GOTCHA) — the matching ItemDiffEvent so ItemStore applies the gold debit
    // (a negative-amount delta). NO TrackDiff: invest SPENDS gold (it never grants an item), so the go
    // handler accumulates none (it passes wdb.SaveInventory a nil trackDiff) and the localbackend emits
    // none either (server parity).
    //
    // GATES IN ORDER, each its OWN specific reject code (handle:toast — the player is told why, the
    // game never closes), no state mutated until all pass (mirror of go handleInvest):
    //   1. param    — goldCount <= 0 → InvalidParam
    //   2. fresh    — freshness guard on the shared item/commerce/accum models → InvalidState
    //   3. cms      — unknown port → InvalidParam
    //   4. min/max  — investValue (= goldCount × InvestItemPointValue) outside the user's accum-tier
    //                 [min, max] (InvestBounds) → TownInvestBelowMin / TownInvestAboveMax
    //   5. gold     — insufficient gold for goldCount → InsufficientItem
    // InvalidState is reserved for the localbackend-only guards with no routine-rejection analogue —
    // the freshness guard (stale/never-loaded model) and the tx-throw path.
    public sealed class LocalTownBackend : ITownBackend
    {
        private readonly LocalBackend backend;
        private readonly ILocalTownDatabase db;
        private readonly NetworkEventBus eventBus;
        private readonly ICmsProvider cms;

        // The SHARED in-memory itemstore model (the SAME DI singleton LocalItemBackend loads). Invest
        // spends the GOLD stack against it. NEVER `new`d here — validated against, never the Store.
        private readonly LocalItemModel itemModel;

        // The localbackend witem mirror — the gold affordability gate (CheckCost) + the post-commit
        // gold debit (ConsumeStackItemToDiff) route through it so the gold arithmetic shares the one
        // copy every consumer uses.
        private readonly LocalItemWorld itemWorld;

        // The economy seam — the commerce-exp gain + the accumulator apply (the byte-identical mirror
        // of go genv.TownWorldStore.Invest, self-contained: it mutates the commerce/accum models AND
        // write-through persists them). This backend charges the gold first, then calls economy.Invest
        // AFTER the gold tx commits (mirror of go's post-commit genv.TownWorldStore.Invest).
        private readonly ILocalBackendTradeEconomy economy;

        // The SHARED in-memory commerce (상업 레벨 + exp) authority the economy's Invest mutates (the SAME
        // DI singleton the town commerce loader populates). Held for its LoadedForSaveId in the
        // freshness guard (the town loaders run LAST in the login sweep, so commerce can lag item by a
        // beat on a save switch — without this a stale commerce would gate/apply against the PREVIOUS
        // save).
        private readonly LocalTownCommerceModel commerceModel;

        // The SHARED in-memory per-port personal-investment ACCUMULATOR authority (the SAME DI singleton
        // the town accum loader populates) — READ here for the per-action min/max bound (InvestBounds)
        // BEFORE charging, and mutated by economy.Invest after commit. Held for its LoadedForSaveId in
        // the freshness guard.
        private readonly LocalTownInvestAccumModel accumModel;

        // Serializes the WHOLE of each mutation (validate → tx → mutate → publish) on this instance,
        // exactly like LocalTradeBackend.mutationLock. The gold is validated BEFORE the first await and
        // mutated AFTER commit, so without this lock two overlapping calls (a rapid double-click while
        // the first awaits its tx) could both validate the same pre-state and both commit.
        private readonly System.Threading.SemaphoreSlim mutationLock =
            new System.Threading.SemaphoreSlim(1, 1);

        public LocalTownBackend(
            LocalBackend backend, ILocalTownDatabase db, NetworkEventBus eventBus, ICmsProvider cms,
            LocalItemModel itemModel, LocalItemWorld itemWorld, ILocalBackendTradeEconomy economy,
            LocalTownCommerceModel commerceModel, LocalTownInvestAccumModel accumModel)
        {
            this.backend = backend;
            this.db = db;
            this.eventBus = eventBus;
            this.cms = cms;
            this.itemModel = itemModel;
            this.itemWorld = itemWorld;
            this.economy = economy;
            this.commerceModel = commerceModel;
            this.accumModel = accumModel;
        }

        // SERVER-PARITY: go/lobbyd/route/town/invest.go#handleInvest — change both sides
        // town/invest — spend `goldCount` gold at `portNo` to raise the port's commerce + the user's
        // per-port accumulator. Faithful mirror of go handleInvest.
        public async UniTask<NetworkResponse<TownInvest>> InvestAsync(
            PortNo portNo, long goldCount,
            Action<TownInvest> onSuccess = null,
            Action<Proto> onError = null)
        {
            await mutationLock.WaitAsync();
            try
            {
                // (1) param — goldCount <= 0 → InvalidParam (go invest gate 1; the gold the player
                // spends, NOT investValue).
                if (goldCount <= 0)
                {
                    return Reject(EErrorCode.InvalidParam, onError);
                }

                // (2) Freshness guard (LOCALBACKEND.md G1) on the shared models a invest reads/mutates —
                // the gold stack (itemModel), the commerce (commerceModel), the accumulator (accumModel).
                // Localbackend-only InvalidState (go's genv is always live).
                if (!ModelsFresh())
                {
                    return Reject(EErrorCode.InvalidState, onError);
                }

                // (3) cms — unknown port → InvalidParam (go invest gate 3).
                CmsPortRow port = cms.GetPort(portNo);
                if (port == null)
                {
                    return Reject(EErrorCode.InvalidParam, onError);
                }

                // (4) investValue is the gold→invest-point conversion the bound + accum + exp gain key
                // on (go: goldCount × InvestItemPointValue). long throughout.
                long investValue = goldCount * InvestItemPointValue.Value;

                // (5) min/max — the per-action bound is derived from the user's CURRENT accumulated
                // investment at this port (read once here; economy.Invest re-reads it under the same
                // mutationLock to apply). below → TownInvestBelowMin, above → TownInvestAboveMax (go
                // invest gate 4; handle:toast).
                long accum = accumModel.GetAccum(portNo.Value);
                (long minVal, long maxVal) = InvestBounds(accum);
                if (investValue < minVal)
                {
                    return Reject(EErrorCode.TownInvestBelowMin, onError);
                }
                if (investValue > maxVal)
                {
                    return Reject(EErrorCode.TownInvestAboveMax, onError);
                }

                // (6) gold — the itemstore gold stack must cover goldCount (the gold spent, NOT
                // investValue) → else InsufficientItem (go invest gate 5, the witem CheckCost path).
                // Validated against the Secure* items model.
                int goldItemNo = (int)ItemNoGold.Value;
                if (!itemWorld.CheckCost(goldItemNo, goldCount))
                {
                    return Reject(EErrorCode.InsufficientItem, onError);
                }

                long userId = backend.ActiveSaveId.Value.Value;

                // (7) Persist (the FIRST await) — the gold debit in ONE atomic tx (the localbackend
                // mirror of go's wdb.SaveInventory). On a DB throw, reject InvalidState — the models
                // are still untouched (mutated only after commit), so model == DB holds.
                try
                {
                    await db.SaveInvestAsync(userId, goldItemNo, goldCount);
                }
                catch
                {
                    return Reject(EErrorCode.InvalidState, onError);
                }

                // (8) After commit (main thread via the resumed SyncContext): deduct the gold from the
                // itemstore (the witem mirror spends the stack amount only — gold average_cost left at
                // 0, R5), then apply the commerce/accum gain through the economy seam, refresh the
                // write-driven backup once for the committed tx, and publish.
                //
                // The gold consume delta (NEGATIVE amount) via the Money-guarded currency door
                // (SpendCurrency — gold is Money, never in 선창; the guard makes it impossible to
                // warehouse-only-consume a Goods material through this path). Feeds the localbackend
                // ItemDiffEvent bridge (DispatchResponseEffects does not run in localbackend; a spend →
                // negative delta matched by Id).
                List<Item> itemDiff = itemWorld.SpendCurrency(goldItemNo, goldCount);

                // Apply the commerce-exp gain + the accumulator (economy.Invest is self-contained: it
                // mutates the shared commerce/accum models AND write-through persists them). Post-commit
                // + BEST-EFFORT, mirroring go invest.go's post-commit genv.TownWorldStore.Invest: the gold is
                // already debited durably above, so a persist blip here only skips the commerce move —
                // it can never leave gold and commerce inconsistent inside a half-failed tx. On a throw
                // the in-memory commerce/accum models were already advanced (economy.Invest mutates them
                // before its DB awaits), so the response is rebuilt from those models — the response
                // always carries the intended new (level, exp, accum), exactly like go returns the
                // computed FInvestResult even on a write error.
                InvestResult res;
                try
                {
                    res = await economy.Invest(portNo, goldCount);
                }
                catch
                {
                    res = new InvestResult(
                        commerceModel.GetLevel(portNo.Value),
                        commerceModel.GetExp(portNo.Value),
                        accumModel.GetAccum(portNo.Value));
                }

                await backend.BackupVerifiedAsync(backend.OpenedSteamId.Value);

                var result = new TownInvest
                {
                    Level = res.Level,
                    Exp = res.Exp,
                    Accum = (I64Id)res.Accum,
                    ItemDiff = itemDiff,
                };
                eventBus.Publish<TownInvest>(result);
                if (itemDiff.Count > 0)
                {
                    eventBus.Publish(new ItemDiffEvent(itemDiff));
                }
                onSuccess?.Invoke(result);

                return new NetworkResponse<TownInvest> { IsSuccess = true, Data = result };
            }
            finally
            {
                mutationLock.Release();
            }
        }

        // ALL shared models an invest reads/mutates must have been loaded for the currently active save
        // — the localbackend freshness guard (LOCALBACKEND.md G1). An invest validates/mutates the gold
        // stack (itemModel), reads the accum for the bound + mutates commerce/accum via the economy
        // seam (commerceModel / accumModel). The town loaders run LAST in the login sweep, so on a save
        // switch these can lag item by a beat — without these checks an invest could gate/apply against
        // the PREVIOUS save's values. SaveId's == lifts to nullable, so null (never-loaded) and mismatch
        // (stale) both fail.
        private bool ModelsFresh()
        {
            SaveId? active = backend.ActiveSaveId;
            return itemModel.LoadedForSaveId != null
                && itemModel.LoadedForSaveId == active
                && commerceModel.LoadedForSaveId != null
                && commerceModel.LoadedForSaveId == active
                && accumModel.LoadedForSaveId != null
                && accumModel.LoadedForSaveId == active;
        }

        // The per-action [min, max] bound (on investValue) for a user whose current accumulated
        // investment at the port is `accum` — the localbackend mirror of go investBounds (UWO
        // GetInvestableMinMaxPoint):
        //   min = clamp( InvestMinBase + InvestMinPerAccumStep × floor(accum / InvestAccumStep),
        //                <= InvestMinLimit )
        //   max = min × InvestMaxMultiple
        // All long — accum can reach InvestAccumHardCap and min × InvestMaxMultiple must not overflow.
        // The minimum grows step-wise with how much the user has already invested here (a bigger
        // investor must commit more per action), capped at InvestMinLimit; the maximum is a fixed
        // multiple of the minimum.
        private static (long minVal, long maxVal) InvestBounds(long accum)
        {
            long steps = accum / InvestAccumStep.Value;
            long minVal = InvestMinBase.Value + (long)InvestMinPerAccumStep.Value * steps;
            long limit = InvestMinLimit.Value;
            if (minVal > limit)
            {
                minVal = limit;
            }
            long maxVal = minVal * InvestMaxMultiple.Value;
            return (minVal, maxVal);
        }

        // Typed reject helper — the shared LocalReject.Create resolves the code's Handle and publishes
        // the Proto on the bus so ServerErrorService toasts it, matching the online HandleError path.
        private NetworkResponse<TownInvest> Reject(EErrorCode code, Action<Proto> onError)
        {
            return LocalReject.Create<TownInvest>(eventBus, code, onError);
        }
    }
}
#endif
