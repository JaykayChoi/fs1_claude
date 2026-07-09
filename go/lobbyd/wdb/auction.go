package wdb

// Auction persistence over the uwo-style hot/cold table split:
//
//	auctions       — ACTIVE listings only. Structurally bounded (≤ users × max slots): a
//	                 sale MOVES the row into auction_sales inside the buy transaction, so
//	                 the hot table never grows with trade volume. Row existence == listed.
//	auction_sales  — the sale archive (state sold → done). Cold: per-seller point lookups
//	                 only (board history, receiveProceeds); browse/rebuild never touch it.
//
// Both are GLOBAL tables (PK = listing id — a marketplace is browsed across users), unlike
// the per-user (user_id, id) domains.
//
// Concurrency contract (GO_RULE.md §RDB Locking Order — auctions = rank 20, auction_sales
// = rank 21, LAST): every Save* appends its value writes (vaults/items via
// saveInventoryBatch, then main_quests via saveTrackDiffBatch) FIRST and the auction
// statements last. The conditional statement on the ACTIVE row IS the race guard — for buy
// the guard is the conditional DELETE itself (row existence == still listed; the loser
// matches 0 rows, ModifySingle fails, the whole tx rolls back), followed by the archive
// INSERT which only the winner reaches. Routes classify a guard failure by re-reading both
// tables (route/auction — classifyGuardError). Do NOT reorder the auction statements to
// the front and do NOT replace them with SELECT ... FOR UPDATE — see the GO_RULE entry.
//
// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/LocalAuctionDatabase.cs#LocalAuctionDatabase — change both sides

import (
	"database/sql"
	"errors"
	"fs1/cms"
	"fs1/common/dbe"
	"fs1/common/timeop"
	"fs1/lobbyd/genv"
	"time"
)

const gAuctionColumns = `id, server_id, seller_user_id, seller_name, bidder_user_id,
	product_category, product_no, price, count, extra, create_dt, expiration_dt`

const gAuctionSaleColumns = `id, server_id, seller_user_id, buyer_user_id, state,
	product_category, product_no, price, count, extra, create_dt, expiration_dt, transaction_dt`

// LoadAuction reads one ACTIVE listing by id. Returns (nil, nil) when the row does not
// exist (cancelled, sold-and-archived, or never created) — callers map that to
// CodeAuctionNotFound / CodeAuctionAlreadySold via the archive lookup.
//
// NOT server_id-filtered by design: the listing id is globally unique, and the world-scope
// check belongs to the caller (buy compares p.ServerId against the session's). Any new
// caller MUST apply that comparison — a raw id lookup without it is a cross-server read.
func LoadAuction(id cms.FAuctionProductId) (*genv.FAuctionProduct, error) {
	row := gDbe.QueryRow(`SELECT `+gAuctionColumns+` FROM auctions WHERE id = ?`, id)
	p, err := scanAuction(row)
	if err != nil {
		if errors.Is(err, sql.ErrNoRows) {
			return nil, nil
		}
		return nil, err
	}
	return p, nil
}

// LoadAuctionSale reads one ARCHIVED sale by id (sold or done). Returns (nil, nil) when
// absent. Same server-scope caveat as LoadAuction — receiveProceeds compares p.ServerId.
func LoadAuctionSale(id cms.FAuctionProductId) (*genv.FAuctionProduct, error) {
	row := gDbe.QueryRow(`SELECT `+gAuctionSaleColumns+` FROM auction_sales WHERE id = ?`, id)
	p, err := scanAuctionSale(row)
	if err != nil {
		if errors.Is(err, sql.ErrNoRows) {
			return nil, nil
		}
		return nil, err
	}
	return p, nil
}

// LoadAuctionsBySeller builds the seller's board from BOTH tables: every active listing
// (expired included — they still occupy slots), every SOLD sale awaiting receiveProceeds,
// and DONE history no older than historyCutoff (transaction_dt >= cutoff; the
// AuctionHistoryLimitDay window).
//
// NOT server_id-filtered: it relies on the topology invariant that a user_id is globally
// unique and lives on exactly ONE server, so every row of a seller already shares that
// server. If user ids ever stop being globally unique (e.g. a per-world DB split that
// restarts sequences), these loaders must gain a server_id filter.
func LoadAuctionsBySeller(userId cms.FUserId, historyCutoff time.Time) (*genv.FAuctionBoard, error) {
	board := genv.NewAuctionBoard()

	// Active listings (hot table).
	rows, err := gDbe.Query(
		`SELECT `+gAuctionColumns+` FROM auctions WHERE seller_user_id = ?`, userId)
	if err != nil && !errors.Is(err, sql.ErrNoRows) {
		return nil, err
	}
	if rows != nil {
		defer rows.Close()
		for rows.Next() {
			p, err := scanAuction(rows)
			if err != nil {
				return nil, err
			}
			board.MyProducts[p.Id] = p
		}
		if err := rows.Err(); err != nil {
			return nil, err
		}
	}

	// Sales awaiting settlement + recent DONE history (cold table, indexed point-range).
	saleRows, err := gDbe.Query(
		`SELECT `+gAuctionSaleColumns+` FROM auction_sales
		 WHERE seller_user_id = ? AND (state = ? OR (state = ? AND transaction_dt >= ?))`,
		userId, cms.AuctionStateSold, cms.AuctionStateDone, historyCutoff)
	if err != nil && !errors.Is(err, sql.ErrNoRows) {
		return nil, err
	}
	if saleRows != nil {
		defer saleRows.Close()
		for saleRows.Next() {
			p, err := scanAuctionSale(saleRows)
			if err != nil {
				return nil, err
			}
			board.MyProducts[p.Id] = p
		}
		if err := saleRows.Err(); err != nil {
			return nil, err
		}
	}

	return board, nil
}

// LoadListedAuctions returns the server's ACTIVE, not-yet-expired listings — the
// source-of-truth set for that server's Redis index rebuild. Expired listings are
// deliberately excluded: they are invisible on the browse board and would only churn the
// index's lazy expiry.
func LoadListedAuctions(serverId cms.FServerId) ([]*genv.FAuctionProduct, error) {
	const query = `
	SELECT ` + gAuctionColumns + ` FROM auctions
	WHERE server_id = ? AND expiration_dt >= NOW()
	`

	var out []*genv.FAuctionProduct

	rows, err := gDbe.Query(query, serverId)
	if err != nil {
		if errors.Is(err, sql.ErrNoRows) {
			return out, nil
		}
		return nil, err
	}
	defer rows.Close()

	for rows.Next() {
		p, err := scanAuction(rows)
		if err != nil {
			return nil, err
		}
		out = append(out, p)
	}
	return out, rows.Err()
}

// SaveAuctionRegister atomically applies a register: the escrow deduct + listing fee
// (itemDiff → vaults(7)/items(8)) FIRST, then the new active-listing row (20). No
// trackDiff — escrowing OUT of the itemstore is not a GetItem acquisition.
func SaveAuctionRegister(userId cms.FUserId, itemDiff *genv.FItemDiff, p *genv.FAuctionProduct) error {
	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	saveInventoryBatch(userId, itemDiff, batch)
	appendAuctionInsert(batch, p)

	return batch.End()
}

// SaveAuctionBuy atomically applies a purchase for the BUYER: the Gold deduct (vaults 7)
// → the product-delivery mail INSERT (mails 9 — item delivery is mail-borne; acquisition
// semantics run at mail receive, so no items/main_quests writes here) → the conditional
// DELETE of the active row (20) — THE double-buy guard: row existence is the "still
// listed" proof, the loser matches 0 rows and rolls back (mail included) — → the archive
// INSERT (21), which only the winner reaches. p must already carry State=Sold,
// BuyerUserId and TransactionTime. mail is nil-safe (guard-only tests).
func SaveAuctionBuy(userId cms.FUserId, itemDiff *genv.FItemDiff, mail *genv.FMail,
	p *genv.FAuctionProduct) error {
	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	saveInventoryBatch(userId, itemDiff, batch)
	if mail != nil {
		saveMailBatch(userId, mail, batch)
	}

	// bidder_user_id = 0: respect the reserved purchase-claim lock (genv.FAuctionProduct
	// .BidderUserId) — nothing sets it today, but a future multi-transaction flow must be
	// able to claim a listing and know today's buys cannot slip past the claim.
	batch.ModifySingle(
		`DELETE FROM auctions WHERE id = ? AND bidder_user_id = 0`,
		p.Id,
	)
	appendAuctionSaleInsert(batch, p)

	return batch.End()
}

// SaveAuctionCancel atomically applies a cancel for the SELLER: the escrow-return mail
// INSERT (mails 9 — the item goes back via mail, never directly into the itemstore) →
// the conditional DELETE of the active row (mine only, unclaimed only) as the final
// guard — a listing that got bought in the race is already gone from auctions (it moved
// to the archive), so the loser matches 0 rows and the mail rolls back. A cancel leaves
// NO archive trace (reference-faithful).
func SaveAuctionCancel(userId cms.FUserId, mail *genv.FMail, id cms.FAuctionProductId) error {
	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	if mail != nil {
		saveMailBatch(userId, mail, batch)
	}

	// bidder_user_id = 0: a bidder-claimed listing (future multi-tx flow) is mid-purchase —
	// the seller must not be able to pull the escrow out from under the claim.
	batch.ModifySingle(
		`DELETE FROM auctions WHERE id = ? AND seller_user_id = ? AND bidder_user_id = 0`,
		id, userId,
	)

	return batch.End()
}

// SaveAuctionReceiveProceeds atomically applies a proceeds collection for the SELLER:
// the Gold credit (vaults) → main_quests accumulation → one conditional SOLD→DONE UPDATE
// per archived sale as the final guards (a double-collect matches 0 rows and rolls back
// the whole credit). Touches auction_sales(21) only — the active table is not involved.
func SaveAuctionReceiveProceeds(userId cms.FUserId, itemDiff *genv.FItemDiff,
	trackDiff *genv.FTrackDiff, ids []cms.FAuctionProductId) error {
	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	saveInventoryBatch(userId, itemDiff, batch)
	saveTrackDiffBatch(userId, trackDiff, batch)

	curTime := timeop.UnixSecNow()
	for _, id := range ids {
		batch.ModifySingle(
			`UPDATE auction_sales SET state = ?, updated_dt = ?
			 WHERE id = ? AND seller_user_id = ? AND state = ?`,
			cms.AuctionStateDone, curTime, id, userId, cms.AuctionStateSold,
		)
	}

	return batch.End()
}

// SaveAuctionReregister atomically applies a reregister: the listing fee (vaults) FIRST,
// then the conditional price/times refresh on the active row (mine only, unclaimed only)
// as the final guard. p carries the NEW price/CreateTime/ExpirationTime.
func SaveAuctionReregister(userId cms.FUserId, itemDiff *genv.FItemDiff, p *genv.FAuctionProduct) error {
	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	saveInventoryBatch(userId, itemDiff, batch)

	// bidder_user_id = 0: same claim-lock respect as cancel (see SaveAuctionCancel).
	batch.ModifySingle(
		`UPDATE auctions SET price = ?, create_dt = ?, expiration_dt = ?, updated_dt = ?
		 WHERE id = ? AND seller_user_id = ? AND bidder_user_id = 0`,
		p.Price, p.CreateTime, p.ExpirationTime, timeop.UnixSecNow(),
		p.Id, userId,
	)

	return batch.End()
}

// appendAuctionInsert adds the new ACTIVE-listing INSERT to an existing batch.
func appendAuctionInsert(batch dbe.IBatch, p *genv.FAuctionProduct) {
	builder := dbe.NewInsUpdBuilder("auctions", []string{
		"id", "server_id", "seller_user_id", "seller_name", "bidder_user_id", "product_category",
		"product_no", "price", "count", "extra", "create_dt", "expiration_dt", "updated_dt",
	})

	builder.AddValues(
		p.Id, p.ServerId, p.SellerUserId, p.SellerName, p.BidderUserId, p.ProductCategory,
		p.ProductNo, p.Price, p.Count, nullableExtra(p.Extra), p.CreateTime, p.ExpirationTime,
		timeop.UnixSecNow(),
	)
	builder.AddUpdate("updated_dt = VALUES(updated_dt)")

	query, vals := builder.Build()
	batch.ModifyN(builder.RowCount(), query, vals...)
}

// appendAuctionSaleInsert adds the ARCHIVE INSERT of a just-sold listing to an existing
// batch (runs after the active-row DELETE — only the guard winner reaches it).
func appendAuctionSaleInsert(batch dbe.IBatch, p *genv.FAuctionProduct) {
	builder := dbe.NewInsUpdBuilder("auction_sales", []string{
		"id", "server_id", "seller_user_id", "buyer_user_id", "state", "product_category",
		"product_no", "price", "count", "extra", "create_dt", "expiration_dt",
		"transaction_dt", "updated_dt",
	})

	builder.AddValues(
		p.Id, p.ServerId, p.SellerUserId, p.BuyerUserId, p.State, p.ProductCategory,
		p.ProductNo, p.Price, p.Count, nullableExtra(p.Extra), p.CreateTime, p.ExpirationTime,
		p.TransactionTime, timeop.UnixSecNow(),
	)
	builder.AddUpdate("updated_dt = VALUES(updated_dt)")

	query, vals := builder.Build()
	batch.ModifyN(builder.RowCount(), query, vals...)
}

// nullableExtra maps an empty extra to DB NULL.
func nullableExtra(extra string) any {
	if extra == "" {
		return nil
	}
	return extra
}

// scanAuction scans one gAuctionColumns row (active table). Row existence == listed, so
// State/Buyer/Transaction are fixed to their listed-state values.
func scanAuction(scanner interface{ Scan(dest ...any) error }) (*genv.FAuctionProduct, error) {
	p := &genv.FAuctionProduct{}
	var extra sql.NullString

	if err := scanner.Scan(
		&p.Id, &p.ServerId, &p.SellerUserId, &p.SellerName, &p.BidderUserId, &p.ProductCategory,
		&p.ProductNo, &p.Price, &p.Count, &extra, &p.CreateTime, &p.ExpirationTime,
	); err != nil {
		return nil, err
	}

	if extra.Valid {
		p.Extra = extra.String
	}
	p.State = cms.AuctionStateListed
	return p, nil
}

// scanAuctionSale scans one gAuctionSaleColumns row (archive table).
func scanAuctionSale(scanner interface{ Scan(dest ...any) error }) (*genv.FAuctionProduct, error) {
	p := &genv.FAuctionProduct{}
	var extra sql.NullString

	if err := scanner.Scan(
		&p.Id, &p.ServerId, &p.SellerUserId, &p.BuyerUserId, &p.State, &p.ProductCategory,
		&p.ProductNo, &p.Price, &p.Count, &extra, &p.CreateTime, &p.ExpirationTime,
		&p.TransactionTime,
	); err != nil {
		return nil, err
	}

	if extra.Valid {
		p.Extra = extra.String
	}
	return p, nil
}
