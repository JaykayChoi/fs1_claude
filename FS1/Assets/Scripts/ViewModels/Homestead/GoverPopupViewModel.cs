using System;
using Cysharp.Threading.Tasks;
using FS1.Backend;
using FS1.Cms;
using FS1.Core.Base;
using FS1.Models;
using FS1.Network.Core;
using FS1.Network.L2C;

namespace FS1.ViewModels.Homestead
{
    /// <summary>
    /// Presentation model for the 공관(Gover) tile-expansion popup. Pure C# — reads the next
    /// <see cref="CmsTileExpansionRow"/> from CMS keyed by the LIVE
    /// <see cref="IAccountStore.HomesteadExpansionCount"/>, the player's level from their total
    /// Exp (<see cref="CmsEx.UserLevelFromExp"/>), and the cost item's held amount from
    /// <see cref="IItemStore"/>. It drives the single expand action through
    /// <see cref="IUserBackend.ExpandTileAsync"/>. Holds no UI types; the View binds
    /// <see cref="Display"/> and the shared <c>ItemIconView</c> to it.
    ///
    /// The request carries NO client-supplied count — the backend owns the count and re-derives
    /// the next step, and on success <see cref="IAccountStore.HomesteadExpansionCount"/> advances
    /// LIVE via the L2C.ExpandTile event (the owned area auto-refreshes). This VM does NOT push
    /// the count anywhere; it only recomputes its display snapshot when the count or the
    /// inventory changes while the popup is open, so the button/labels stay current.
    /// </summary>
    public sealed class GoverPopupViewModel : ViewModelBase
    {
        // ConstraintMessage key toasted when the player presses 영토 확장 without enough of the
        // cost item — the CLIENT guard that blocks a request the go server/localbackend authority
        // would reject with InsufficientItem, so no doomed request is sent (LOCALIZATION §B2).
        // The two authority rejects (level-too-low, already-at-max) are gated by DISABLING the
        // button, so only the currency case needs a press-time toast.
        private const string CurrencyShortBlockKey = "Loc_TileExpansionInsufficientItem";

        // A frame-stable snapshot of everything the View renders. Recomputed from CMS + the two
        // live stores on every relevant store change; the View re-renders on Display.ValueChanged.
        public readonly struct GoverDisplay
        {
            // A next TileExpansion step exists (curr+1 has a CMS row). False = already at max.
            public bool HasNext { get; init; }
            // No next step — the owned area is fully expanded (button reads "최대 확장 완료").
            public bool MaxReached { get; init; }
            // Player level is below the next step's UserLevelLimit (button disabled, lock overlay).
            public bool Locked { get; init; }
            // Player cannot cover the cost item's amount (button enabled → press toasts the guard).
            public bool CurrencyShort { get; init; }
            // The expand action is allowed right now (has next, not locked, can afford).
            public bool CanExpand { get; init; }

            public int CurrentCount { get; init; }
            public int NextCount { get; init; }

            // OwnedTiles = the current total owned tiles = currentSide². AddedTiles = the tiles
            // this one expansion GAINS = nextSide² − currentSide² (the count of new border tiles the
            // owned-area square gains when its side grows by the step's ExpansionTileLength). This
            // is the design's "확장 가능 타일 보유 {owned} / +{N}" semantic: {owned} is what the
            // player holds now, +{N} is what this expansion adds — chosen over showing the raw
            // ExpansionTileLength (a side-length delta, not a tile count) because the design's big
            // "+N 타일" reads as a tile COUNT to the player.
            public int OwnedTiles { get; init; }
            public int AddedTiles { get; init; }

            public int CurrentLevel { get; init; }
            public int RequiredLevel { get; init; }

            // Cost item icon (address + rarity for the shared ItemIconView) + amounts.
            public string ItemIconAddress { get; init; }
            public EItemGrade ItemGrade { get; init; }
            public string ItemName { get; init; }
            public int ItemAmount { get; init; }
            public long ItemHeld { get; init; }
        }

        private ICmsProvider cms;
        private IUserBackend userBackend;
        private IItemStore itemStore;
        private IAccountStore accountStore;
        // Subscription/disposal guards: the VM is re-created on every popup open, with Dispose()
        // on the old one — sub/unsub must be balanced and Dispose idempotent.
        private bool subscribed;
        private bool disposed;

        private readonly ReactiveProperty<GoverDisplay> display =
            new ReactiveProperty<GoverDisplay>(default);
        public IReadOnlyReactiveProperty<GoverDisplay> Display => display;

        public void Initialize(
            ICmsProvider cms,
            IUserBackend userBackend,
            IItemStore itemStore,
            IAccountStore accountStore)
        {
            this.cms = cms;
            this.userBackend = userBackend;
            this.itemStore = itemStore;
            this.accountStore = accountStore;

            Subscribe();
            Recompute();
        }

        // Re-read CMS + stores and refresh the snapshot. Called on the store edges and by the View
        // on a locale change (the cost item NAME is locale-aware).
        public void Refresh()
        {
            Recompute();
        }

        // Client-guard pre-flight for the 영토 확장 button: the ConstraintMessage key to toast when
        // pressing would be rejected, or null when allowed. Only the currency case surfaces here —
        // level-too-low and already-at-max are gated by disabling the button (never pressed).
        public string GetExpandBlockKey()
        {
            return display.Value.CurrencyShort ? CurrencyShortBlockKey : null;
        }

        // user/expandTile — expand the owned area by one step. Returns true on success (the View
        // then closes the popup; the count auto-propagates via the L2C.ExpandTile event). Does NOT
        // toast on a reject: ServerErrorService already toasts the authority's specific reason
        // (TileExpansionLevelRequired / InsufficientItem / TileExpansionMaxReached), so toasting
        // here would double-notify.
        public async UniTask<bool> ExpandAsync()
        {
            if (userBackend == null)
            {
                return false;
            }
            NetworkResponse<ExpandTile> resp = await userBackend.ExpandTileAsync();
            return resp.IsSuccess;
        }

        private void Recompute()
        {
            int curr = accountStore?.HomesteadExpansionCount ?? 0;
            int next = curr + 1;
            int currentSide = SideLength(curr);
            int ownedTiles = currentSide * currentSide;

            bool hasNext = cms != null && cms.ContainsTileExpansion(next);
            if (!hasNext)
            {
                display.Value = new GoverDisplay
                {
                    HasNext = false,
                    MaxReached = true,
                    CurrentCount = curr,
                    NextCount = next,
                    OwnedTiles = ownedTiles,
                    CurrentLevel = CmsEx.UserLevelFromExp(ExpItemAmount()),
                };
                return;
            }

            CmsTileExpansionRow row = cms.GetTileExpansion(next);
            long totalExp = ExpItemAmount();
            int level = CmsEx.UserLevelFromExp(totalExp);
            bool locked = level < row.UserLevelLimit;
            long held = ItemHeld(row.ItemNo);
            bool currencyShort = held < row.ItemAmount;

            int nextSide = currentSide + row.ExpansionTileLength;
            int addedTiles = (nextSide * nextSide) - (currentSide * currentSide);

            CmsItemRow itemRow = row.ItemNoRow;
            display.Value = new GoverDisplay
            {
                HasNext = true,
                MaxReached = false,
                Locked = locked,
                CurrencyShort = currencyShort,
                CanExpand = !locked && !currencyShort,
                CurrentCount = curr,
                NextCount = next,
                OwnedTiles = ownedTiles,
                AddedTiles = addedTiles,
                CurrentLevel = level,
                RequiredLevel = row.UserLevelLimit,
                ItemIconAddress = itemRow?.Image,
                ItemGrade = itemRow?.ItemGrade ?? EItemGrade.Common,
                ItemName = itemRow?.Name ?? string.Empty,
                ItemAmount = row.ItemAmount,
                ItemHeld = held,
            };
        }

        // The owned-area side length for a given expansion count = the initial side + the sum of
        // each applied step's ExpansionTileLength. Mirrors OwnedAreaService.SumExpansionTileLength
        // (TileExpansion is 1-indexed by No, so step k = row No k); clamps at the last existing row
        // so an over-count never index-faults.
        private int SideLength(int count)
        {
            int side = HomesteadInitialOwnedAreaSideLengthInTiles.Value;
            if (cms == null)
            {
                return side;
            }
            for (int step = 1; step <= count; step++)
            {
                if (!cms.ContainsTileExpansion(step))
                {
                    break;
                }
                side += cms.GetTileExpansion(step).ExpansionTileLength;
            }
            return side;
        }

        // The player's cumulative total Exp = the amount of the Exp item held (0 when no Exp item
        // is defined). The client mirror of the go server's total-Exp read (CmsEx.ExpItemNo guard).
        private long ExpItemAmount()
        {
            if (itemStore == null)
            {
                return 0;
            }
            int expNo = CmsEx.ExpItemNo;
            if (expNo == 0)
            {
                return 0;
            }
            return itemStore.GetItemAmount(new ItemNo(expNo));
        }

        private long ItemHeld(int itemNo)
        {
            if (itemStore == null || itemNo == 0)
            {
                return 0;
            }
            return itemStore.GetItemAmount(new ItemNo(itemNo));
        }

        private void Subscribe()
        {
            if (subscribed)
            {
                return;
            }
            if (accountStore != null)
            {
                accountStore.HomesteadExpansionCountChanged += OnStoreChanged;
            }
            if (itemStore != null)
            {
                itemStore.ItemsChanged += OnStoreChanged;
            }
            subscribed = true;
        }

        private void Unsubscribe()
        {
            if (!subscribed)
            {
                return;
            }
            if (accountStore != null)
            {
                accountStore.HomesteadExpansionCountChanged -= OnStoreChanged;
            }
            if (itemStore != null)
            {
                itemStore.ItemsChanged -= OnStoreChanged;
            }
            subscribed = false;
        }

        // The expansion count or the inventory changed — recompute so the button/labels stay
        // current (e.g. spending the cost item elsewhere flips CurrencyShort while the popup is open).
        private void OnStoreChanged()
        {
            Recompute();
        }

        public override void Dispose()
        {
            if (disposed)
            {
                return;
            }
            disposed = true;
            Unsubscribe();
            display.Dispose();
        }
    }
}
