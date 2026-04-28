package item

import (
	"fmt"
	"fs1/cms"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world/wfacility"
	"fs1/lobbyd/world/witem"

	"github.com/gin-gonic/gin"
)

func GiveInitialItems(c *gin.Context, s *session.FSession) error {
	if len(cms.DefaultItemArr) == 0 {
		return nil
	}

	itemDiff := genv.NewItemDiff()

	for _, v := range cms.DefaultItemArr {
		witem.IncItemGroupToDiff(s, &genv.FItem{
			Row:    v.ItemNoRow,
			Amount: int(v.Amount),
		}, itemDiff)
	}

	if err := witem.ValidateDiff(c, s, itemDiff); err != nil {
		return err
	}

	if err := wdb.SaveInventory(s.UserId(), itemDiff); err != nil {
		return fmt.Errorf("failed to save initial items: %w", err)
	}

	witem.ApplyToInventory(s, itemDiff)

	if len(itemDiff.OverflowItems) != 0 {
		return fmt.Errorf("failed to apply initial items: %v", itemDiff.OverflowItems)
	}

	return nil
}

// GiveInitialFacilities seeds DefaultFacility rows where IsOwned=true into
// the user's facilities table on first login and mirrors them into the session
// store so later requests in the same session see the seeded state.
//
// API write pattern (see .claude/memory/go.md API Coding Flow):
//
//	build changes → save to DB → save to memory → response
//
// Idempotent: if the user already has any facility rows in DB, it returns
// without writing, guarding against setupNewUser retries that could otherwise
// generate duplicate AID rows.
func GiveInitialFacilities(c *gin.Context, s *session.FSession) error {
	_ = c // placeholder to match GiveInitialItems signature

	count, err := wdb.CountFacilities(s.UserId())
	if err != nil {
		return err
	}
	if count > 0 {
		return nil
	}

	if len(cms.DefaultFacilityArr) == 0 {
		return nil
	}

	// 1. build changes
	var items []*genv.FFacilityItem
	for _, df := range cms.DefaultFacilityArr {
		if !df.IsOwned {
			continue
		}
		items = append(items, &genv.FFacilityItem{
			Id:    wfacility.GenId(),
			No:    df.FacilityNo,
			State: cms.FacilityStatePlaced,
			PosX:  df.PosX,
			PosY:  df.PosY,
			Opt:   "{}",
		})
	}

	if len(items) == 0 {
		return nil
	}

	// 2. save to DB
	if err := wdb.SaveFacilities(s.UserId(), items); err != nil {
		return err
	}

	// 3. save to memory (session store). Ensure the collection exists.
	if s.Store().Facility == nil {
		s.Store().Facility = genv.NewFacility()
	}
	for _, item := range items {
		s.Store().Facility.Add(item)
	}

	return nil
}
