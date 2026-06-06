package cms

// IsAccumulatingMainQuestTrackingType reports whether the given tracking type
// requires server-side event accumulation (i.e., the count grows over time via
// explicit hook calls such as OnFacilityProduced).
//
// Non-accumulating types (HasItem) are instead checked as a live snapshot at
// reward-claim time — no ongoing accumulation is needed.
//
// This is a minimal FS1 port of IsAccumulatingTrackingType from the old_japchae
// reference (reference/old_japchae/go/cms/support_track.go), scoped to only the
// three tracking types present in the FS1 MainQuest CMS schema.
func IsAccumulatingMainQuestTrackingType(t ETrackingType) bool {
	switch t {
	case TrackingTypeProduction, TrackingTypeGetItem:
		// Production: incremented when a facility finishes producing an item.
		// GetItem: incremented when any item is acquired (generic pipeline).
		return true
	case TrackingTypeHasItem:
		// HasItem: point-in-time snapshot — "does the user currently own >= N units?"
		// No accumulation; checked at the moment the reward is requested.
		return false
	default:
		return false
	}
}

// CheckHasItemCondition reports whether the given item amount satisfies the
// HasItem quest condition defined by (cond1, cond2).
//
//   - cond1 = required minimum amount (from FMainQuestRow.QuestCount for HasItem quests)
//   - cond2 = secondary condition (currently unused for HasItem in FS1 MainQuest)
//
// The item_no matching is done by the caller before invoking this function;
// this helper checks only the amount threshold.
func CheckHasItemCondition(itemAmount int64, requiredAmount int32) bool {
	return itemAmount >= int64(requiredAmount)
}
