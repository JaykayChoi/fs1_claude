package wmainquest

import (
	"fmt"
	"fs1/cms"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world/witem"
	"fs1/proto/co"
	"fs1/serr"
)

// EnsureMainQuest lazy-loads the user's main quest progress into the session store.
// If already loaded (non-nil), the cached value is returned immediately.
// On first call, loads from DB and caches in s.Store().MainQuest.
//
// A brand-new user with no DB row gets genv.NewMainQuest() (No=1, Count=0, Rewarded=false).
func EnsureMainQuest(s *session.FSession) (*genv.FMainQuest, error) {
	if s.Store().MainQuest != nil {
		return s.Store().MainQuest, nil
	}
	mq, err := wdb.GetMainQuest(s.UserId())
	if err != nil {
		return nil, err
	}
	s.Store().MainQuest = mq
	return mq, nil
}

// OnFacilityProduced updates the in-memory main quest progress when a facility
// produces an item. This is the hook point for TrackingTypeProduction quests.
//
// Returns true (dirty) if mq.Count changed and the caller must persist via
// wdb.SaveMainQuestProgress. Returns false (no-op) in all other cases.
//
// The function is intentionally lenient: if MainQuest is not yet loaded in the
// store (nil), it skips silently. The next mainquest/status call will load
// the state and detect any progress gap — this prevents a facility-produce
// failure cascade when the quest subsystem is not yet initialized.
//
// Call site: facility produce/collect handler (not yet implemented as of this commit).
// Wire in as:
//
//	if dirty := wmainquest.OnFacilityProduced(s, producedItemNo, producedCount); dirty {
//	    wdb.SaveMainQuestProgress(s.UserId(), s.Store().MainQuest)
//	}
func OnFacilityProduced(s *session.FSession, itemNo cms.FItemNo, count int32) (dirty bool) {
	mq := s.Store().MainQuest
	if mq == nil {
		// Not loaded — cannot accumulate. Status call will reconcile.
		return false
	}
	if mq.Rewarded {
		// Current quest already rewarded; awaiting client reward claim for next quest.
		return false
	}

	row, ok := cms.MainQuest[mq.MainQuestNo]
	if !ok {
		// No CMS row — quest chain is complete or data error; skip silently.
		return false
	}
	if row.TrackingType != cms.TrackingTypeProduction {
		return false
	}
	// ConditionValue1 is the required item_no for Production quests.
	if cms.FItemNo(row.ConditionValue1) != itemNo {
		return false
	}

	prev := mq.Count
	mq.Count += count
	if mq.Count > row.QuestCount {
		// Cap at QuestCount to prevent overflow and keep Count semantically correct.
		mq.Count = row.QuestCount
	}
	return mq.Count != prev
}

// CanReward checks whether the current main quest can be rewarded.
// Returns nil on success, or a serr-wrapped error on failure.
//
// TrackingType-specific completion logic:
//   - Production: mq.Count must reach row.QuestCount (accumulated via OnFacilityProduced).
//   - HasItem:    Live inventory snapshot check — the user must currently hold
//     at least row.QuestCount units of the item identified by row.ConditionValue1.
//     Requires s.Store().Inven to be loaded (CodeInvalidState if nil).
//   - GetItem:    mq.Count must reach row.QuestCount (accumulated via item pipeline).
func CanReward(s *session.FSession, mq *genv.FMainQuest) error {
	if mq.Rewarded {
		return serr.New(serr.CodeInvalidState, fmt.Errorf("already rewarded"))
	}

	row, ok := cms.MainQuest[mq.MainQuestNo]
	if !ok {
		return serr.New(serr.CodeInvalidState, fmt.Errorf("no cms row for current main_quest_no"))
	}

	switch row.TrackingType {
	case cms.TrackingTypeProduction:
		if mq.Count < row.QuestCount {
			return serr.New(serr.CodeInvalidState, fmt.Errorf("production count not met"))
		}

	case cms.TrackingTypeHasItem:
		// HasItem is a point-in-time check: does the user currently own enough?
		// Inventory must be loaded; client should call item/status before reward.
		inven := s.Store().Inven
		if inven == nil {
			return serr.New(serr.CodeInvalidState, fmt.Errorf("inventory not loaded; call item/status first"))
		}
		targetItemNo := cms.FItemNo(row.ConditionValue1)
		var currentAmount int64
		if ig, ok := inven.MapByItemNo[targetItemNo]; ok {
			currentAmount = int64(ig.GetAmount())
		}
		if !cms.CheckHasItemCondition(currentAmount, row.QuestCount) {
			return serr.New(serr.CodeInvalidState, fmt.Errorf("has_item condition not met"))
		}

	case cms.TrackingTypeGetItem:
		if mq.Count < row.QuestCount {
			return serr.New(serr.CodeInvalidState, fmt.Errorf("get_item count not met"))
		}

	default:
		return serr.New(serr.CodeInvalidState, fmt.Errorf("unhandled tracking type"))
	}
	return nil
}

// ApplyReward grants the CMS-defined reward items and advances the quest chain.
//
// Mutates mq in place:
//   - Rewarded = true
//   - MainQuestNo = nextNo (next CMS arr index, or 0 if this was the last quest)
//   - Count = 0
//
// Returns the item diff (for DB save + memory apply) and the proto representation
// of the item delta for the response packet. Returns an error if CMS data is missing
// or item diff construction fails.
//
// Caller must:
//  1. wdb.SaveInventory(userId, itemDiff)
//  2. wdb.SaveMainQuestReward(userId, nextNo)   -- lock order: items before main_quests
//  3. witem.ApplyToInventory(s, itemDiff)
func ApplyReward(s *session.FSession, mq *genv.FMainQuest) (itemDiff *genv.FItemDiff, protoDiff []co.FItem, nextNo cms.FMainQuestNo, err error) {
	row, ok := cms.MainQuest[mq.MainQuestNo]
	if !ok {
		return nil, nil, 0, serr.New(serr.CodeInvalidState, fmt.Errorf("no cms row for current main_quest_no"))
	}

	// Build item reward diff from the CMS reward list.
	// RewardItemNosRows is the resolved slice of *FItemRow; RewardItemAmounts is the
	// parallel slice of amounts. Both are guaranteed equal-length by codegen.
	itemDiff = genv.NewItemDiff()
	for i, itemRow := range row.RewardItemNosRows {
		amount := int32(0)
		if i < len(row.RewardItemAmounts) {
			amount = row.RewardItemAmounts[i]
		}
		witem.IncItemGroupToDiff(s, &genv.FItem{
			Row:    itemRow,
			Amount: int(amount),
		}, itemDiff)
	}

	// Determine the next quest no.
	// cms.MainQuestArr is ordered by No; find the first row with No > current.
	nextNo = cms.FMainQuestNo(0) // 0 = chain complete
	for _, r := range cms.MainQuestArr {
		if r.No > mq.MainQuestNo {
			nextNo = r.No
			break
		}
	}

	// Mutate the in-memory struct before the caller writes to DB.
	// The caller is responsible for persisting these values.
	mq.Rewarded = true
	mq.MainQuestNo = nextNo
	mq.Count = 0

	protoDiff = witem.DiffToProtoDiffWithoutState(itemDiff)
	return itemDiff, protoDiff, nextNo, nil
}
