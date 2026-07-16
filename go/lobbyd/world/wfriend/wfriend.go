// Package wfriend implements the Friend domain's runtime helpers that are pure logic over the
// friend graph's non-parity id minting. Right now that is only globally-unique guestbook entry-id
// generation (sqflake) — the `guestbooks` PK is GLOBAL (unique across every server_id and every
// lobbyd node), exactly like `guilds`/`auctions`. All friend/guestbook state-mutating DB work lives
// in wdb/friend.go; this package holds no state beyond the id generator.
//
// NOTE: GenGuestbookId is NOT parity-mirrored — id generation is runtime-specific (server sqflake
// vs localbackend per-save MAX+1 mint), exactly like wguild.GenId / wauction.GenId. There is no
// LocalFriendWorld twin for this, so this package intentionally carries no SERVER-PARITY anchor
// (the LocalFriendBackend ↔ route/friend file-pair already covers the domain).
package wfriend

import (
	"fs1/cms"
	"fs1/common/sqflake"
	"fs1/lobbyd/gconf"
)

// gGuestbookIdGen mints globally-unique guestbook entry ids. The `guestbooks` table is GLOBAL
// (PK = entry_id, unique across every server_id and every lobbyd node), so ids must be unique
// across all users and nodes — sqflake with the node id provides that, mirroring wguild.GenId.
var gGuestbookIdGen *sqflake.FGen

// Init sets up the sqflake id generator for guestbook entry ids. Must be called from world.Init
// after gconf.SqflakeNodeId is populated. Mirrors wguild.Init.
func Init() {
	gGuestbookIdGen = sqflake.NewGen(gconf.SqflakeNodeId)
}

// GenGuestbookId produces a new globally-unique guestbook entry id.
//
// WHY PRE-TX: the write handler mints the id by calling GenGuestbookId() BEFORE opening the write
// transaction, then INSERTs the row with it. The `guestbooks` tx touches only that single table
// (rank 29), so there is no multi-table lock-order concern here — the pre-tx mint just keeps the
// id independent of any AUTO_INCREMENT sequencing, and a minted-but-unused id from a rolled-back
// tx is harmless (gaps are fine, exactly like auction/guild ids). Mirrors wguild.GenId.
func GenGuestbookId() cms.FGuestbookId {
	return cms.FGuestbookId(gGuestbookIdGen.Next())
}
