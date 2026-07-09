# LocalBackend ↔ go server — catalog of files with no counterpart

The **asymmetry catalog** between the go server (`go/lobbyd/`) and the localbackend
(`FS1/Assets/Scripts/Backend/Local/`). It collects the two kinds of mismatch in the SERVER-PARITY
(change-both-sides) relationship: (1) things that **exist on only one side**, with no counterpart
file/class on the other (§1, §2) — with no twin, they cannot carry an inline `// SERVER-PARITY:`
anchor; (2) things that exist on both sides but are **implemented differently** — deliberate
divergences (storage, clock, etc.). A file that has a twin on both sides and is **mirrored
identically** does NOT belong here — those are managed by the inline anchor in each file's header.

**Do NOT record here.** Mirrored features/mechanics, or a feature's full description/behavior, do
not belong here (the code comment is the source of truth). Do not copy a whole feature across —
record only the **difference (divergence / absence)**. Before adding, ask: *is this a point where
go and localbackend diverge?* If not, this is not the file.

> Update this catalog whenever a domain/file is added or a counterpart relationship changes.

---

## 1. localbackend-only (no go twin)

Files with no go counterpart, arising from the localbackend's structure ("encrypted single-player
SQLite + client-driven sweep").

| localbackend file | Role | Why absent in go |
|---|---|---|
| `LocalBackend.cs` | SQLCipher/SQLite encrypted connection, 3-lane open (physical integrity → migration → schema check), active-save context, rolling `.bak` | go accesses MySQL via `wdb/*` + `mig`. Server infra with no single counterpart file |
| `SaveKeyDerivation.cs` | PBKDF2 key derivation (SteamID + app salt) | the server needs no client-side key derivation for DB access |
| `Migrations/` | the numbered `ISaveMigration` chain + runner + infra — see `Backend/Local/Migrations/` | **conceptually the same** as go `mig` (sql-migrate) but a different mechanism/language/execution point (runtime, forward-only, on the player's machine). A conceptual counterpart, not a file twin |
| `LocalReject.cs` | localbackend error-handle bridge: Close/Login → Toast clamp + `NetworkEventBus` publish | online, `NetworkClientBase.HandleError` handles it. The localbackend never takes that path, so it needs a separate bridge |
| `LocalStoreCompletion.cs` | login status-sweep completion latch (for the prologue gate) | the **localbackend aggregate mirror** of go `rtutil.ValidateStoreComplete` / `store.IsComplete`. go's is a genv `FStore.IsComplete` bool field, so it has no standalone file |
| `LocalAssignmentRebuilder.cs` | rebuilds the facility/ship derived views in memory from crew assignment (`assigned_id`) | go **distributes** this across `wfacility.DeriveAssignedCrew` / `wfleet.DeriveShipRosters`. Not a single twin |
| `LocalPostLoginGameStateLoader.cs` / `ILocalStatusLoader.cs` | status-loader orchestrator + per-domain loader port | go drives the sweep by having **the client call the status APIs serially**. There is no server-side orchestrator |
| `*BackendResolverForDev.cs` | `BuildMode`-based Remote/Local runtime-branch resolver | dev/localbackend build only. The server has nothing to branch on |
| `CrewRowMapper.cs` / `FacilityRowMapper.cs` / `FleetRowMapper.cs` / `MailRowMapper.cs` | sqlite-net POCO row ↔ `Secure*` model mappers | go builds mapping into its `wdb` scans, so it has no separate mapper file |

Partial counterpart (note): `LocalSaveBackend.cs` / `LocalSaveDatabase.cs` (save-slot CRUD +
New-Game seed composite tx) **partially** correspond to go `route/auth/defaults.go` (giveDefaults) +
account/user creation — not a full absence, so they are managed by an inline anchor (noting the
partial mapping), not this table.

---

## 2. go-only (no localbackend twin)

Server / multiplayer / external-integration only, so intentionally not implemented in the
localbackend (Steam single-player). Most align with the excluded-feature policy in
`STEAM_BUILD_MODE.md`.

| go area | Role | Why absent in localbackend |
|---|---|---|
| `gatewayd/` (whole service) | endpoint discovery | Steam excluded feature (no server) |
| `pushd/` (whole service) | chat/push delivery | Steam excluded feature |
| `realmd/` | realm maintenance daemon (eviction / cleanup) | server ops infra |
| `lobbyd/session/*` (`kick_subscriber` etc.) | session management, duplicate-login kick | the localbackend has no server session (`NetworkSession.IsValid=false`) |
| `lobbyd/social/*` (friend/server/ranking) | friends / ranking / server age | single-player, no social |
| `lobbyd/subsys/*` (notifier/selfjwt/apple/google/admob/onestore/galaxystore) | external auth / notification / payment integrations | the localbackend has no external integration |
| chat / `route/user/registerChat` | chat | Steam excluded feature |
| `route/auth/*` server auth (device/account/session issuance) | account login | the localbackend synthesizes locally in `LocalAuthBackend` (partial counterpart, managed by an inline anchor; only the server-only auth part is absent) |
| `cheat/setBoolVar` | transient genv dev flag | no persistent localbackend analog |
| `genv` session infra (part) | session cache / node routing | for server multi-session management |

---

## Distinction from intentional divergence (implemented differently)

This catalog holds only **things with no counterpart at all**. Things that DO have a counterpart on
both sides but were **implemented differently** by user decision (e.g. sailing pathfinding reuses
the client `OceanPathfinder` in the localbackend, trade economy uses the `ILocalBackendTradeEconomy`
placeholder, nickname duplicate / forbidden-word checks dropped, mail expiry wall-clock,
`OwnedAmount` row summation, **trade 시세 storage (below)**, etc.) are marked at each code site with
a `// SERVER-PARITY (INTENTIONAL DIVERGENCE): <reason>` inline comment — not recorded here. (But a
structurally large divergence gets a one-line record below so it is not forgotten.)

### cheat/pendingMail — intentional divergence

The go server's `cheat/pendingMail` (`handlePendingMail`) enqueues into the server mail delivery
queue (`mailPendingPops`); the localbackend has no pending pipeline, so
`LocalCheatBackend.CheatPendingMailAsync` **materializes a real mail row directly** (the same insert
path as `cheat/mail`) and republishes MailStatus. Both sides exist — only the delivery/storage shape
diverges. Marked `// SERVER-PARITY (INTENTIONAL DIVERGENCE)` at `LocalCheatBackend.cs`.

### Auction (거래소) — intentional divergences

The auction domain is mirrored (route/world twins with anchors), with the deliberate
divergences below, each marked `// SERVER-PARITY (INTENTIONAL DIVERGENCE)` at its code site.
NOTE the 시세(sale-price) buckets are NOT a divergence: storage is PARITY via the localbackend
`redis(key,value)` table (same `auction:salePrices:*` key strings + `{count,sum,min,max}` JSON
fields as the go Redis hashes, written in the buy tx); the only auction-시세 note is SEMANTIC —
the localbackend allows self-buy (first bullet), so its 시세 includes the player's own sales,
inherent to single-player. Access is direct redis-table SQL with no `Secure*` model / loader
(display-only stats — rationale in the LocalAuctionWorld 시세 section header).

- **Self-purchase is ALLOWED on the localbackend** (the go server rejects
  `CodeAuctionCannotBuyOwn`): single-player means every listing is the save user's own —
  blocking self-purchase would make buy/receiveProceeds untestable. Site:
  `LocalAuctionBackend.cs` header + `BuyAsync`.
- **Browse query storage**: the go server browses via the Redis ZSET index
  (`wauction/index.go`, `auction:*` keys, 5s rebuild throttle); the localbackend has no Redis —
  the query runs directly on the SQLite `auctions` table with ORDER BY
  (`LocalAuctionDatabase.QueryActiveAsync`). Only the ordering + activation/expiry semantics are
  mirrored, not the storage. `index.go` has no localbackend twin file.
- **Buy is board-gated on the localbackend**: the go buy reads the row boardlessly from MySQL;
  the localbackend validates against the loaded Secure* board model (StatusAsync first), because
  the in-memory model is the Layer-3 authority. Site: `LocalAuctionBackend.cs` header.
- **Unique-attachment lv/opt at mail receive** (deferred gap, unreachable while the listable
  gate is goods-only): the go server's `wmail.ResolveAttachment` reconstructs unique instances
  from attachment lv/opt; the localbackend mail receive folds attachments into an amount
  dictionary that cannot carry lv/opt. Recorded in `DEVELOPMENT_BACKLOG.md` (Auction follow-ups);
  marker on `AttachmentJson` in `MailRowMapper.cs`.

### Trade 시세 (price) + tax storage — intentional divergence

The trade 시세 (market price %) and the per-port 총독 trade tax (천분율 / permille) have **different
storage structures per runtime** (an approved divergence — the only domain where go and localbackend
do NOT mirror the storage path):

- **go** = **persistent Redis** (AOF/RDB). lobbyd **reads it directly per request** — Redis is
  server-side and untouchable by the client, so it is the authority as-is (no in-memory model). 시세
  = hash `tradePricePercents:{serverId}:{portNo}` field=goodsNo; tax = hash
  `tradeTaxPermille:{serverId}` field=portNo.
- **localbackend** = the runtime authority is an **in-memory `Secure*` model**:
  `LocalTradePricePercentModel` (per-(port, goods) percent) + `LocalTradeTaxModel` (per-port tax
  permille). Persistence is a SQLite **`redis(key, value)` table** (value=JSON, 1:1 with the go Redis
  key strings, but collapsing each go hash's FIELDs into one JSON VALUE row) — **loaded into the
  models at game-load, write-through on every change, never reloaded mid-session.**
- Why: the localbackend is client-side single-player, so 시세 / tax (= buy/sell prices) need an
  in-memory `Secure*` authority for hacking defense; go is server-authoritative, so a per-request
  Redis read is already safe. The *values* never match across runtimes anyway (independent worlds;
  single-player has no 총독, so tax is effectively always 0) → only the *logic* (price formula +
  seam) is mirrored, not the storage.
- Marked `// SERVER-PARITY (INTENTIONAL DIVERGENCE)` at each code site + recorded in
  `STEAM_BUILD_MODE.md`. Price/tax formulas: header comment on `genv.TradeStore` /
  `LocalBackendTradeEconomy`.
- 시세 mean-reversion ADVANCEMENT (same `TradePricePercentMeanReversion` formula, different clock):
  the go server advances 시세 from a realmd cron every 10 minutes; the localbackend has no cron, so
  `LocalTradePricePercentCatchup` advances it by wall-clock catch-up at login + lazily before each
  trade call (the go `realmd` cron handler + the `LocalTradePricePercentCatchup` /
  `LocalTradePricePercentCatchupLoader` have no file twin on the other side). The shared
  mean-reversion formula (`FS1.Backend.TradePricePercentMeanReversion` ↔
  `realmd/schedule/price_percent_mean_reversion.go`) is mirrored; only the SHAPE is parity-tested.
