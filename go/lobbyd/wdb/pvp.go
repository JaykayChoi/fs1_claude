package wdb

import (
	"fs1/cms"
	"fs1/lobbyd/genv"
)

func EnterPvpArena(userId cms.FUserId, itemDiff *genv.FItemDiff,
	dbConsume *FConsumeItemTicket, trackDiff *genv.FTrackDiff) error {

	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	saveInventoryBatch(userId, itemDiff, batch)
	saveTrackDiffBatch(userId, trackDiff, batch)
	consumeItemTicketBatch(userId, dbConsume, batch)

	return batch.End()
}
