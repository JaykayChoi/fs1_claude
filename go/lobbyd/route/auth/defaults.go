package auth

import (
	"fmt"
	"fs1/cms"
	"fs1/common/timeop"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world/wfacility"
	"fs1/lobbyd/world/wfleet"
	"fs1/lobbyd/world/witem"
	"fs1/lobbyd/world/wmail"

	"github.com/gin-gonic/gin"
)

// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/LocalSaveDatabase.cs#LocalSaveDatabase — change both sides
// SERVER-PARITY (INTENTIONAL DIVERGENCE): localbackend places the equivalent new-save seed in its DB
// layer as ONE composite transaction (LocalSaveDatabase.CreateNewSaveAsync fanning out to each
// domain's SeedDefaults on one conn), NOT here in the route/business layer threading separate
// per-domain wdb.Save* calls. Composer placement diverges; the per-domain primitive shape matches.
//
// giveDefaults seeds DefaultItem/DefaultFacility/DefaultFleet/DefaultShip
// rows for a newly created account in lock order: items → facilities →
// fleets → ships.
func giveDefaults(c *gin.Context, s *session.FSession) error {
	if err := giveDefaultItems(c, s); err != nil {
		return err
	}
	if err := giveDefaultFacilities(c, s); err != nil {
		return err
	}
	if err := giveDefaultFleets(c, s); err != nil {
		return err
	}
	if err := giveDefaultShips(c, s); err != nil {
		return err
	}
	return giveDefaultMails(c, s)
}

func giveDefaultItems(c *gin.Context, s *session.FSession) error {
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

	// default~ grants are an explicit GetItem-hook exemption (GO_RULE.md) — no track
	// accumulation rides this save, so trackDiff is nil.
	if err := wdb.SaveInventory(s.UserId(), itemDiff, nil, nil); err != nil {
		return fmt.Errorf("failed to save default items: %w", err)
	}

	witem.ApplyToInventory(s, itemDiff)

	if len(itemDiff.OverflowItems) != 0 {
		return fmt.Errorf("failed to apply default items: %v", itemDiff.OverflowItems)
	}

	return nil
}

// giveDefaultFacilities seeds DefaultFacility rows where IsOwned=true.
// Idempotent: returns without writing if the user already has facility rows.
func giveDefaultFacilities(c *gin.Context, s *session.FSession) error {
	_ = c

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

	var items []*genv.FFacilityItem
	for _, df := range cms.DefaultFacilityArr {
		if !df.IsOwned {
			continue
		}
		item := &genv.FFacilityItem{
			Id:    wfacility.GenId(),
			No:    df.FacilityNo,
			State: cms.FacilityStatePlaced,
			PosX:  df.PosX,
			PosY:  df.PosY,
		}
		// Seed each default facility with its type's initial opt — mirrors
		// handleBuy, so a storage-type default (none exists in CMS today) would
		// seed {"level":1} instead of a level-0 "{}" that silently grants zero
		// capacity. SetOpt (not a literal Opt field) keeps the parsed
		// storageLevel cache consistent with the blob.
		item.SetOpt(wfacility.InitialOpt(cms.Facility[df.FacilityNo]))
		items = append(items, item)
	}

	if len(items) == 0 {
		return nil
	}

	if err := wdb.SaveFacilities(s.UserId(), items); err != nil {
		return err
	}

	if s.Store().Facility == nil {
		s.Store().Facility = genv.NewFacility()
	}
	for _, item := range items {
		s.Store().Facility.Add(item)
	}

	return nil
}

// giveDefaultFleets seeds DefaultFleet rows. fleet_idx == DefaultFleet.No;
// pos and target_pos both come from the DefaultFleet row (fleet starts at
// rest); move_start_dt is set to the seed time because the column is NOT NULL.
//
// Idempotent: returns without writing if the user already has fleet rows.
func giveDefaultFleets(c *gin.Context, s *session.FSession) error {
	_ = c

	count, err := wdb.CountFleets(s.UserId())
	if err != nil {
		return err
	}
	if count > 0 {
		return nil
	}

	if len(cms.DefaultFleetArr) == 0 {
		return nil
	}

	now := timeop.UnixSecNow()
	items := make([]*genv.FFleetItem, 0, len(cms.DefaultFleetArr))
	for _, df := range cms.DefaultFleetArr {
		items = append(items, &genv.FFleetItem{
			Idx:           df.No,
			PosX:          df.PosX,
			PosY:          df.PosY,
			TargetPosX:    df.PosX,
			TargetPosY:    df.PosY,
			MoveStartTime: now,
		})
	}

	if len(items) == 0 {
		return nil
	}

	if err := wdb.SaveFleets(s.UserId(), items); err != nil {
		return err
	}

	if s.Store().Fleet == nil {
		s.Store().Fleet = genv.NewFleet()
	}
	for _, item := range items {
		s.Store().Fleet.Add(item)
	}

	return nil
}

// giveDefaultShips seeds DefaultShip rows. ship_id is minted from the wfleet
// ship sqflake namespace (mirrors giveDefaultFacilities / wfacility.GenId);
// fleet_idx comes straight from the CMS row.
//
// Deliberately NO crew assignment at seed time — the user removed
// default_ship.assigned_crew_nos from the CMS schema; new users start with
// zero assigned crews.
//
// Idempotent: returns without writing if the user already has ship rows.
func giveDefaultShips(c *gin.Context, s *session.FSession) error {
	_ = c

	count, err := wdb.CountShips(s.UserId())
	if err != nil {
		return err
	}
	if count > 0 {
		return nil
	}

	if len(cms.DefaultShipArr) == 0 {
		return nil
	}

	items := make([]*genv.FShipItem, 0, len(cms.DefaultShipArr))
	for _, ds := range cms.DefaultShipArr {
		items = append(items, &genv.FShipItem{
			Id:       wfleet.GenShipId(),
			No:       ds.ShipNo,
			FleetIdx: ds.FleetIdx,
		})
	}

	if err := wdb.SaveShips(s.UserId(), items); err != nil {
		return err
	}

	// Ships live under the fleet store (store.Fleet.Ships). giveDefaultFleets
	// ran first, but guard the fleet store defensively before nesting ships.
	if s.Store().Fleet == nil {
		s.Store().Fleet = genv.NewFleet()
	}
	if s.Store().Fleet.Ships == nil {
		s.Store().Fleet.Ships = genv.NewShip()
	}
	for _, item := range items {
		s.Store().Fleet.Ships.Add(item)
	}

	return nil
}

// giveDefaultMails seeds DefaultMail CMS entries as real mails for a newly
// created account. Each CMS default_mail row is converted to a genv.FMail
// with a sqflake ID, persisted to DB, and added to the in-memory mailbox.
//
// NOTE: No pushd notification here — pushd session is not registered at
// account creation time. The client will see default mails on first
// mail/status call after login.
func giveDefaultMails(c *gin.Context, s *session.FSession) error {
	_ = c

	if len(cms.DefaultMailArr) == 0 {
		return nil
	}

	for _, v := range cms.DefaultMailArr {
		if v.MailNoRow == nil {
			continue
		}
		mail := wmail.CreateMailFromCms(v.MailNoRow)

		if err := wdb.SaveMail(s.UserId(), mail); err != nil {
			return fmt.Errorf("failed to save default mail: %w", err)
		}

		// Lazy-init mailbox if this is the first mail being created
		if s.Store().Mailbox == nil {
			s.Store().Mailbox = &genv.FMailbox{Mails: make(map[cms.FMailId]*genv.FMail)}
		}
		s.Store().Mailbox.Mails[mail.Id] = mail
	}

	return nil
}
