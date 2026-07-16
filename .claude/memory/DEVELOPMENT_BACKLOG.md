# Development Backlog

Feature-level work queue. Each entry points to its detailed plan/spec and lists the prerequisites
that must be done before implementation can start. Entries are removed from this queue once their implementation is complete.


---

## Friend system (친구 시스템) — remaining: client UI + online-help push consumption

The Friend backend is in place (go server + client backend ports + localbackend + `FriendStore` +
dev-only bot scaffold). Bind the UI to the existing `IFriendBackend` / `IFriendStore` (ports-always —
never `ILobbyClient`; the build mode already picks Remote vs Local). What remains:

### A. Client MVVM UI
- **Friend list / recommend / search / requests** — list showing online + last-login presence; add /
  accept / decline / delete / block (each re-reads via `list` / `presence`).
- **Profile edit popup** — owned-crew icon picker (`CmsCrewRow.Sprite` → `ItemIconService`) + intro field.
- **Visit** — read-only homestead render reusing the Homestead render path; entered from the friend
  list; it is the container the Help + Guestbook panels render inside.
- **Help UX** — inside visit: tap a producing facility → Help; surface the give caps (≤3/friend/day,
  ≤30/day total) + the receive-accept threshold (reject when remaining boost > 8h).
- **Guestbook panel** — write / delete (owner deletes any, author deletes own) + a new-entry badge
  (fetched on UI open, not pushed).
- **HUD entry point** — a friend button; requests + guestbook are fetched on open.
In dev/editor localbackend builds the bot scaffold populates all of the above (release stays empty).

### B. Online help push — client consumption
The go server already sends `friend_helped` (game-event `co.FFriendHelpedMsg{FacilityId, ExpireUnixSec}`;
pushd is Steam-excluded, no localbackend twin) to a live owner. Add the client handler that, on
`friend_helped`, updates the owner's `FacilityStore` boost + accelerated production ETA live. Offline
owners already pick the boost up at the next `facility/status`, so ONLY the live-online-owner path is
missing. Needs a running pushd + integration harness to exercise the two-online-client walkthrough.

### Deferred (later phase — not this remaining work)
Hearts sink / friendship shop (earn-only now); intimacy gameplay perks (display-only now).

---

## Auction follow-ups (backend + HUD UI complete on both authorities; maintenance remains)

The auction (fixed-price player marketplace, 거래소) backend is implemented on the go server
(`go/lobbyd/route/auction/` + `world/wauction/`) AND the localbackend
(`FS1/Assets/Scripts/Backend/Local/LocalAuctionBackend.cs` quad), and the 거래소 HUD UI
(`AuctionHudView` focused overlay — plan `.omc/plans/auction-hud-ui.md`) consumes the port
with server-filtered name search (`product_nos`), infinite scroll, 시세 (querySalePrices), and
the seller-name denormalization. Remaining work:

1. **CMS const migration (user batch-add)** — two TEMPORARY code consts must move to the CMS
   Const table when the user next batch-edits `Const.xlsx`:
   `AuctionSalePricesChartMaxDisplayDays = 28` (시세 window days — design-tunable; code sites:
   `wauction/auction.go` + `LocalAuctionWorld.cs`, both marked TEMPORARY). Optionally also
   `QueryProductNosMax = 256` (protocol bound — fine to keep as code; invariant-tested ≥ the
   listable CMS row count by `TestAuctionQueryProductNosMaxInvariant`).
2. **Deferred UI scope** — 선박/아이템 category tabs (goods-only today) and a 등록순/가격순
   sort toggle (the server's `sortPolicy` recent|price_low|price_high is fully implemented and
   tested; the UI fixes recent per the approved design).
3. **Expired-listing sweep (server maintenance job)** — an expired LISTED row stays in `auctions`
   (still occupying a seller slot) until the seller manually cancels/reregisters. A realmd
   scheduled job should (a) return long-expired escrows to sellers via `mail_pendings` and DELETE
   the rows, and (b) trim `auction_sales` DONE rows older than AuctionHistoryLimitDay. The
   two-table hot/cold split already bounds `auctions` (buy MOVES the row), so this is hygiene,
   not a growth fix. NOTE: 시세 reads the Redis `auction:salePrices:*` buckets, NOT the archive,
   so the trim cannot corrupt 시세 (the plan's ADR records this dependency).
4. **Unique-attachment gaps to close BEFORE adding a unique itemtype to the listable gate**
   (`ListableItemTypes`, both runtimes) — all unreachable behind the goods-only gate today:
   - localbackend mail RECEIVE folds attachments into a per-item_no amount dictionary, which
     cannot carry lv/opt — a unique auction delivery would grant with default opt. Marker:
     `AttachmentJson` in `FS1/Assets/Scripts/Backend/Local/MailRowMapper.cs`.
   - go `wmail.ResolveAttachment` (unique branch): an empty-opt unique attachment whose
     `TryNewSimpleUniqueItemOpt` returns nil is SILENTLY SKIPPED — for a paid auction delivery
     that is item loss. Must become a hard reject (fail the receive) instead of a drop before
     any non-simple unique type is listable. (A real listing always serializes opt via
     `wauction.MarshalExtra`, which is why this cannot fire today.)

---

## Go refactoring (server review remediation)

Backend-wide remediation of a full Go server review — architecture review + per-server code
review + adversarial re-verification of every Critical/High finding against the source.
Scope: gatewayd / lobbyd / realmd / pushd / common / cms / serr / mig / integration.
183 raw findings were triaged into ~60 implementable tasks; several initially-Critical
claims were refuted or downgraded on re-verification, so **trust the plan file, not memory
of the review**.

- **Status:** the P0 hotfix batch (T-01..T-23) is applied and externally reviewed
  (packet: `reference/P0_REVIEW_REQUEST.md`); **P1/P2/P3 remain**. Every remaining task is
  specced (files, exact change, named tests, acceptance criteria) and ready for any session.
- **Plan & spec:** `.claude/memory/GO_REFACTORING.md` — fully self-contained: as-built
  architecture context, the re-verification triage table, and all tasks. Finding IDs
  (ARCH-x/GW-x/RM-x/PD-x/LC-x/LR-x/LD-x/CM-x) are internal labels defined in that file;
  no other document exists or is needed.
- **Remaining task structure:** P1 security (T-30 secrets→env+rotation, T-31 internal-RPC
  shared-secret middleware, T-32 OAuth aud/issuer/alg, T-33 appsealing input safety, T-34 mig
  destructive guards, T-35 selfjwt); P2 concurrency/availability (T-40..T-43 pushd races,
  T-44 logout unification, T-45 login/logout atomicity, T-46 body limits, T-47 server-error
  5xx monitoring class, T-48..T-50 wredis/sqflake, T-51 realmd eviction job + honest tests,
  T-52..T-56); P3 feature-gated workstreams (T-60 IAP pipeline, T-61 facility placement
  validation, T-62 PII erasure, T-63 metrics, T-64 rate limiting, T-65..T-68); P4
  deferred/dropped table with reasons.

### When to implement (sequencing)

Current stance: **not scheduled as a batch — feature development takes priority.** The online
go server (lobbyd) service is not near launch, so the P1/P2 server-infra tasks are off the
critical path, and P0 already removed the immediate crash/security risk — there is no forcing
function to remediate now. Pull each remaining task in **just-in-time by its trigger** rather
than up front:

- **T-32 / T-35** — when social / email login is wired (the verifiers have zero callers until then).
- **T-60** — when monetization / the purchase pipeline ships.
- **T-61 phase 2** — when the homestead expansion→grid CMS data exists (do not invent it).
- **The rest of P1/P2** — as a pre-launch hardening pass once the online go server approaches
  launch, in the plan's suggested order (T-30/T-56 → T-31/T-34/T-40/T-45 → remainder).

Exception — **T-30 secrets** is independent of launch timing: the committed DB/AES/API keys are
already exposed in git, so the operator rotation + history scrub and the code-side move to env +
boot assertion may proceed whenever, ahead of the rest.

### How to execute (essentials for a fresh session)

- Read `GO_REFACTORING.md` top-to-bottom first. The triage table at the top records where
  the re-verification REVERSED the initial review — e.g. go-redis v9.6.1 already enforces
  3s socket timeouts (no "infinite Redis hang"); dead registry nodes already vanish in ≤30s
  via the heartbeat-freshness cutoff (eviction job = hygiene, not correctness); the lobbyd
  self-SIGINT on Redis loss must be KEPT (degrade-in-place would allow dual-node writes) and
  only needs jitter; `users.last_lobbyd_id` is read only by the self-healing login CAS.
- Suggested order: T-30 (operator rotation has lead time) + T-56 (named-env config loader —
  unblocks every `IsProduction()`-keyed guard) → T-31 / T-34 / T-40 / T-41 / T-44 →
  remaining P2 → P3 as each feature approaches.
- Generated files (`serr/error_gen.go`, `cms/*_gen.go`, `proto/*_gen.go`) are changed via
  the codegen descriptors + re-running codegen, never edited directly — T-47 (new
  `HandleServerError` handle) and T-46 (new `CodeRequestTooLarge`) both go through codegen.
- Build `go build ./...`; tests `go test ./...` (wdb/session tests need the local dev
  MySQL+Redis); the integration suite runs serially against local MySQL+Redis. The
  integration harness injects per-instance `LD_SQFLAKE_NODEID` — T-50's uniqueness guard
  must not break it (spec accounts for this).
- Hard gates baked into the plan: T-47 ships only together with the Unity client change
  (client must treat HTTP 500/`HandleServerError` as retryable, not quit); T-32/T-35 must
  land before apple/google/email login routes are registered; T-60 (purchases table with
  UNIQUE(store, transaction_id) + idempotent credit) before monetization; T-61 phase 2
  needs user-authored CMS data (expansion→grid size, facility footprints) — request, do not
  invent; T-30 rotation + git-history scrub is an operator action.

### Top items (severity-ordered shortlist)

- **Security:** real DB/AES/API secrets committed to git + passwordless Redis everywhere
  (T-30); unauthenticated GM / realmd-admin / pushd-noti control planes (T-31); OAuth
  verifiers check no audience (T-32); `mig reset` =
  unguarded DROP DATABASE wired into the build pipeline (T-34).
- **Crash/correctness:** pushd `FStore.Channels` unguarded map — one Noti+Chat collision
  kills the whole process, unrecoverable (T-40); static sqflake nodeId → duplicate PKs the
  moment two instances run from the same config (T-50); login/new-user creation is
  non-atomic — bricked accounts + permanent population drift on mid-failure (T-45).
- **Incident amplification:** server-side internal failures surface as HTTP 499 toast
  (non-closing, so they no longer evict sessions) but are invisible to 5xx monitoring
  (T-47); no request body limits in any daemon — unauthenticated multi-GB POST buffered up
  to 3× (T-46); fleet-wide simultaneous self-shutdown on Redis loss needs per-node jitter
  (T-52).
- **Honest-test debt:** the realmd eviction integration test (H1) asserts an eviction loop
  that does not run (its env var maps to a config key nobody reads) and passes vacuously;
  the Redis-outage F-tests are skipped on a premise the shipped client version disproves —
  both get rewritten in T-48/T-51.

---

## Editor Play-Mode-exit Addressables teardown fix (prologue NRE + uncleaned HUD)

On Editor **Stop** (exit Play Mode), runs where the **prologue cutscene actually plays** throw a
`NullReferenceException` (`ResourceManager.TransformInternalId` via the editor-only
`AssetDatabaseProvider` deferred `LoadImmediate` from `DelayedActionManager.LateUpdate`), log
`Some objects were not cleaned up when closing the scene` listing the DontDestroyOnLoad HUD
prefab clones, and leave the HUD painted on the Game view. Fixing the editor symptoms also closes a
latent **build** Addressables handle leak.

- **Status:** consensus-refined plan complete (Planner → Architect → Critic); **zero changes
  applied**. Ready for any session.
- **Plan & spec:** [`.omc/plans/editor-playmode-exit-addressables-teardown.md`](../../.omc/plans/editor-playmode-exit-addressables-teardown.md)
  — full ordered steps, exact file:symbols, risks R1–R5, acceptance AC1–AC8, ADR. Trust the plan,
  not this summary.
- **Scope:** editor-only NRE has no build impact; the missing `OnDestroy` release IS a build leak.
  Fix is client-only (`FS1/`), no server/CMS work.

### Root cause (two layers)

- **Unity-internal, editor-only:** under the "Use Asset Database (fastest)" Play Mode Script,
  `AssetDatabaseProvider.LoadImmediate` is deferred via `DelayedActionManager` and can run after
  `ResourceManager` teardown begins → NRE. Absent in a built player.
- **Our trigger:** `PrologueOverlay` (DontDestroyOnLoad, loads textures via
  `IAssetLoader.LoadCachedAsync`) has **no `OnDestroy`**, so its release runs only on the normal hide
  paths; on Play-Mode exit it dies without releasing → handle leak + teardown-time texture access
  races the provider shutdown → the NRE aborts that teardown frame → HUD left painted. Dormant on
  saves where `is_prologue_seen=true`; only fires when the prologue replays on a **fresh save**.

### Chosen approach (A′ — mirror the existing precedent, do NOT build a new subsystem)

The codebase already solves this in a sibling: `DialogueOverlayView.OnDestroy → ReleaseCached`
(`FS1/Assets/Scripts/Views/Dialogue/DialogueOverlayView.cs:178-185`). Mirror it. Do **not** add an
`Application.exitCancellationToken` / owned-CTS subsystem to the loader (0 codebase precedent,
shared-singleton blast radius — explicitly rejected in the plan).

1. **`PrologueOverlay`** (`FS1/Assets/Scripts/Views/Prologue/PrologueOverlay.cs`): add
   `OnDestroy() => Teardown()`. `Teardown()` **already exists** (`:405-427`, already releases) — only
   add an idempotency guard (`tornDown`) + `skipCts?.Cancel()` to it; do not create a second one.
   Close the in-flight-preload gap by registering each address in `loadedAddresses` **before** the
   await at `:231-233` (the loader inserts the handle into `cachedHandles` synchronously before its
   own await, so an in-flight handle is then releasable).
2. **`AddressablesAssetLoader`** (`FS1/Assets/Scripts/Core/Assets/AddressablesAssetLoader.cs`):
   replace the immediate `Addressables.Release(handle)` in the four `OperationCanceledException`
   catch blocks (`:34, :63, :94, :118`) with a `ReleaseWhenSafe` helper (release now if
   `IsValid && IsDone`, else `handle.Completed += release`). Reason: cancelling a UniTask await does
   **not** cancel the underlying Addressables load — it still completes and increments the refcount,
   so releasing an in-flight handle is unsafe. `Dispose()=>ReleaseAll()` stays as-is.
3. **Conditional editor hook (only if needed):** Step 0 below decides. If `OnDestroy` already fires
   before the provider teardown, skip it. If not, add an `#if UNITY_EDITOR`
   `EditorApplication.playModeStateChanged == ExitingPlayMode` early shutdown routed through the
   existing `PersistentHudCoordinator` — not a new `PersistentUiRoot`/`RuntimeShutdownRegistry`.

### How to execute (essentials for a fresh session)

- **Step 0 first — verify teardown ordering.** Temp-`Debug.Log` in the new `PrologueOverlay.OnDestroy`
  and in `AddressablesAssetLoader.Dispose()` (`:179`); repro and check whether they run **before** the
  NRE → decides whether the Step 3 editor hook is needed at all. Remove temp logs after.
- **Reproduction requires a fresh save** (the prologue only plays when `is_prologue_seen=false`).
  Negative control: an existing save (prologue seen) → Stop → must be clean (AC4).
- **Second latent leak — `LoadingOverlay`** (`FS1/Assets/Scripts/Core/UI/LoadingOverlay.cs:74`,
  `LoadCachedAsync("loading-compass")`, DontDestroyOnLoad, no `OnDestroy`). **Do not blindly copy the
  prologue fix:** `loading-compass` is also loaded by `LoginView` through the loader's single-entry
  `cachedHandles` cache (no per-consumer refcount), so a per-overlay `ReleaseCached` would
  use-after-release the handle LoginView still holds. Decision in the plan: leave shared addresses to
  the loader's container-teardown `ReleaseAll`; scope the `OnDestroy`-release pattern to **single-owner**
  addresses (prologue textures) only. Track LoadingOverlay as a deliberate item.
- `DialogueOverlayView` already releases correctly (`:178-185`, intentionally holds textures until
  `OnDestroy`, `:81-82`) — no change. Audit the other DontDestroyOnLoad overlays
  (`CinematicSkipOverlayView`, `TutorialGuideOverlayView`, `ToastMsg`, `ConsoleCommand`) for the same
  missing-release gap and any `OnDestroy`/`OnDisable` that **spawns** GameObjects (the literal
  warning hint).
- Validate: repro matrix (fresh + existing save), `unity-cli editor refresh --compile` +
  `console --type error,warning`, EditMode boot DI smoke green (DI_GUIDE Rule 5), optionally one run
  on the "Use Existing Build" Play Mode Script (validation only — not the fix).

---

## 투자 정산 (Invest settlement — GoverInvest axis A + guild share axis B)

Port of the UWO "GoverInvest" **axis A** (per-user weekly investment score) into FS1: investing at a
port (`No≥2`) raises a per-user, per-port **weekly occupancy score**; a weekly realmd settlement
elects the port's **mayor (총독)** = top scorer, decays scores by weekly carryover, and pays the
mayor + top-N investors by mail; the mayor sets a single per-port trade tax (already read by
buy/sell); and every invest **broadcasts the full port ranking live** to users who opened the 공관 UI.
Axis C (industry/armory development) is OUT. **Axis B (per-port occupancy) is now ALSO planned — as
GUILD share points (nation→guild + a native NPC owner)** — see the "Axis B" subsection below.

- **Status:** consensus-refined plan complete (Planner → Architect → Critic **twice**: the core, then a
  delta-scoped re-consensus on the live-broadcast + notification additions); **zero code changes
  applied**. Ready for any session. Naming is user-decided; mail CMS rows are already in `Mail.csv`.
- **Plan & spec (trust the plan, not this summary):**
  - Plan: [`.omc/plans/goverinvest-axisA.md`](../../.omc/plans/goverinvest-axisA.md) — authoritative;
    RALPLAN-DR + ADR + steps S1–S10 (go) / L1–L8 (localbackend) with exact file:symbols, the pinned
    reward formulas, acceptance criteria, risks, and the full changelog of every MUST-FIX applied.
  - Spec: [`.omc/specs/deep-interview-goverinvest.md`](../../.omc/specs/deep-interview-goverinvest.md).
  - **UWO reference map** (all axes A/B/C + tax + rewards + code pointers + real CMS values, for the
    later nation work too): [`uwo_invest.md`](uwo_invest.md).
  - Axis-A deep detail: [`.omc/state/deep-interview-goverinvest-A-axis.md`](../../.omc/state/deep-interview-goverinvest-A-axis.md);
    mail/notify + CMS-pipeline investigation: [`.omc/state/deep-interview-invest-notify-cms.md`](../../.omc/state/deep-interview-invest-notify-cms.md).
  - Consensus review trail (why the design is what it is): `.omc/drafts/goverinvest-architect-review*.md`,
    `.omc/drafts/goverinvest-critic-review*.md` (the `*-v22` pair covers the broadcast/notification delta).
- **Scope split:** go server AND localbackend (Steam) — **parity mandatory**. The live broadcast +
  reward pushd notification are go-only (pushd excluded from localbackend; single-player = no other
  viewers). **Client UI is OUT this pass** (server + localbackend logic only) — so the feature has no
  player entry point until a follow-up UI task.

### Prerequisites before implementation
1. **CMS Const rows (user batch-add to `Const.xlsx`)** — snake_case, listed in the plan's CMS table:
   `invest_score_point_per`, `invest_score_multiplier`, `max_invest_score` (**int64**),
   `invest_score_carryover_permille_1..6`, `invest_settlement_cleaning_sec`, `trade_tax_min_permille`,
   `trade_tax_max_permille`, `trade_tax_change_cooldown_sec`, `mayor_tax_cut_permille`,
   `mayor_personal_reward_permille`, `mayor_personal_reward_max_permille`, `mayor_min_salary`,
   `invest_dividend_ranking_limit`, `invest_dividend_tax_permille`, `invest_dividend_min_salary`,
   `invest_dividend_max_conversion_permille`. **Hard invariant (validate fail-fast at CMS load):**
   `max_invest_score × invest_score_multiplier + 604800 ≤ 2^53` (keep `max_invest_score ≤ 2e9`).
2. **Mail CMS — already present** in `go/cms/data/Mail.csv` + `FS1/Assets/Editor/CmsRawData/Mail.csv`
   as **No 4 (총독 급여)** and **No 5 (투자 배당)** (runtime-loaded, no codegen; gold rides as the
   per-payout attachment). Mirror the same rows into `Const.xlsx`'s Mail sheet on the next batch edit;
   optionally add `mail_no_invest_mayor_salary=4` / `mail_no_invest_dividend=5` Const rows for named
   references (else code uses `cms.Mail[4]/[5]`).
3. **Naming (decided — do not re-coin):** feature = `invest`; read route `investStatus`; broadcast
   presence APIs `enterGover`/`leaveGover`; role term `mayor` (총독); C# model `LocalInvestScoreModel`
   (distinct from the existing `LocalTownInvestAccumModel` = invest **accum**). Frozen Redis key stems:
   `investScore` / `investWeekly` / `investMayor` / `investTaxCollected` / `investTaxChangeStamp` /
   `investSettleLastSession` / `investSettleDone`; broadcast channel `invest:{serverId}:{portNo}`.

### Non-obvious correctness points a fresh session MUST NOT get wrong (all in the plan; here so they aren't missed)
- **Score packing rides IEEE-754 doubles (2^53), NOT int64.** The packed score is a Redis ZSET score
  and computed in Lua — both doubles. Enforce the load-time 2^53 invariant above; "int64 in Go" is not
  enough.
- **Weekly carryover MUST be an atomic read-modify-ADD**, never an absolute ZADD. An off-boundary
  catch-up settlement writes into the live current-week key while per-request invests are landing there;
  an absolute set would silently drop a paid invest. Compose additively (preserve the existing entry's
  timeScore, else 0); the mayor's `+1` is added to the final packed value post-cap.
- **Settlement payout MUST be dedup-idempotent** (`investSettleDone` set per
  `(server,week,port,userId,mailType)`, checked at enqueue). Mail is MySQL, the settle stamp is Redis —
  no shared tx — so a crash-then-refire would otherwise **double-pay** (a replicated gold faucet).
- **Settlement is week-session-anchored, NOT `catchupCycles`.** Settle every session in
  `(investSettleLastSession, InvestWeekSession(now))` strictly `< current`; cold-start initializes the
  stamp to `currentSession-1` and settles nothing. `EPOCH_KST` is a shared constant (go == localbackend).
- **`LocalTradeTaxModel` already has a working setter + clamped writer** (`LocalTradeTaxModel.cs`,
  `LocalTradeTaxWriter.cs`). "tax always 0" is a DATA fact, not a code gap → **wire** the localbackend
  `setTax` path, do NOT rewrite the model; and revise `STEAM_BUILD_MODE.md` +
  [`LOCALBACKEND_NO_COUNTERPART.md`](LOCALBACKEND_NO_COUNTERPART.md) (mayor/self-tax now exist there).
- **Settlement notification uses the existing mail path** — realmd CANNOT push directly (no notifier
  client). `InsertPending` → next `/mail/status` → `ResolvePendingMails` → `NotifyNewMail` → owning-pushd
  `/gameEvent`. The reward mail IS the notification (next-sync). Batch the pending inserts (a catch-up is
  weeks × ports × ranking_limit rows).
- **S10 live broadcast wiring is NOT a literal "mirror chat:guild":** route the subscribe RPC to the
  caller's **OWNING pushd** (via `last_pushd_id` → `resolvePushdAddrByNodeId`), NOT the dormant/
  multi-pushd-broken `pickFirstLivePushd`/`JoinGuildChannel`. All local bookkeeping lives in the pushd
  `SubscribeInvest` handler under ONE `added` guard: a dedicated `investAudience[{server}:{port}]→set`
  map + a per-session subscribed-`invest:`-channel set (new on `FPushSession`) + the dispatcher
  ref-count; `unregisterUser` drains the per-session set on disconnect (so a client crash leaks neither
  audience nor ref-count). Fan-out is a **dedicated game-event writer** (not `BroadcastChatMsg`). **NO
  development-level broadcast** (user directive). localbackend = no-op.
- **Single-player degeneracy (accepted for this pass):** in localbackend the sole player always wins →
  always mayor → weekly salary is an unconditional gold faucet; dividends never pay; self-tax is a
  wash. Mirror the logic, annotate the degenerate spots; a balance pass is a follow-up.

### How to execute (essentials for a fresh session)
- Read the plan top-to-bottom, then `uwo_invest.md`, before touching code.
- Reuse the realmd cron template `go/realmd/schedule/port_level_exp_decay_job.go` (+ `_cycle.go`,
  `scheduler.go` — `RegisterPerServer`, per-fire Redis lease) for the weekly settlement job; reuse
  `buildSortedNonSettlementPorts` (`No≥2`) for port scope.
- Generated files change via codegen descriptors, never directly: append the 4+ serr codes to
  `error.yml` (positional, never reorder); add the c2l/l2c packets (invest response fields, `setTax`,
  `investStatus`, `enterGover`/`leaveGover`, `FTownInvestUpdate`) and the internal l2p/p2l
  `FSubscribeInvest`/`FUnsubscribeInvest`; re-run codegen.
- Test-harness additions the plan calls out: `kaiju.ReqMailStatus()` into `kaiju.go:ReqStatus()`; a
  kaiju `enterGover`/`leaveGover` + `TownInvestUpdate`-receive helper; add `mail_pendings`, the new
  `investScore*` Redis families, and `invest:*` channels to `integration/harness/cleanup.go`.
- Build `go build ./...`; `go test ./...` (wdb/session/integration need local MySQL+Redis); Unity via
  `unity-cli` for the localbackend twin + parity suites. Mail rows are already loadable (`cms.Mail[4]/[5]`);
  Const rows are the only blocking prerequisite (user batch-add).
- **Parity check:** every `go/` town handler change is mirrored in
  `FS1/Assets/Scripts/Backend/Local/Local*Backend.cs` in the same task; `go run ./cmd/serverparity` must
  stay green for new `// SERVER-PARITY:` anchors.

### Axis B — guild per-port share points (nation → guild + native NPC) — CONSENSUS PLAN COMPLETE
Adds UWO axis B (port occupancy 점유율) as **per-port, per-GUILD share points** competing with a **native
NPC owner**. An invest also raises the investor's guild's share; a **daily realmd job** runs the UWO
decay + NPC auto-rise **exactly** (nation→guild, native→NPC sentinel); rank-1 member **owns** the port.
Owning-guild benefit = **trade-tax exemption + ally-port trade-quantity bonus** for its members; the mayor
(axis A) sets ONE per-port tax that everyone EXCEPT owning-guild + mayor-guild members pays. FS1 has a full
guild system already (`guilds`/`guild_members`/`users.guild_id`, `route/guild/*`, `LocalGuildBackend`).

- **Status:** consensus-refined plan complete (Planner → Architect SOUND-WITH-CHANGES → 7 defects D1–D7
  applied → Critic APPROVE, 0 MUST-FIX + 2 minors folded); **zero code applied**.
- **Plan & spec:** [`.omc/plans/guildshare-axisB.md`](../../.omc/plans/guildshare-axisB.md) (authoritative —
  steps S1–S7 + localbackend, RALPLAN-DR/ADR, the axis-A integration, risks, acceptance);
  [`.omc/specs/deep-interview-guildshare.md`](../../.omc/specs/deep-interview-guildshare.md); UWO axis-B
  map in [`uwo_invest.md`](uwo_invest.md) §5,§7,§10; review trail `.omc/drafts/guildshare-*-review.md`.
- **⚠ This MODIFIES the axis-A tax handling (land together):** mayor tax API stays single-rate, but buy/sell
  gains a guild-exemption check, tax-collect counts only non-exempt payers, and a daily NPC-reclaim tax
  reset is added (on top of axis-A's weekly reset).

**CMS to add (user batch-add):**
- New `cms.Port` column **`native_share_point`** (per-port NPC base share, like UWO `Town.sharePoint`).
- Consts: `invest_guild_share_point_per`, `invest_share_decay_base_permille`, `invest_share_decay_per`,
  `invest_share_decay_per_limit_permille`, `invest_share_guild_decay_max_permille`,
  `invest_share_npc_rise_max_permille`, `trade_ally_port_quantity_weight_permille`. Tax min/max reuse axis A.
  Share-job cron `town.investShare.cron`=`0 0,8,16 * * *` is a **cvar**, not CMS.

**Non-obvious correctness points a fresh session MUST NOT get wrong (all in the plan):**
- **NPC sentinel = a uint64 `FGuildId` ≥ 2^63** (proposed `1<<63`) — NOT `0` (=no-guild), NOT `-1`
  (`FGuildId` is uint64); sqflake mints only `< 2^63`, so ≥2^63 is provably non-colliding. No-guild
  investors credit NO guild share.
- **Tax exemption guard:** `exempt = buyerGuild != 0 && (buyerGuild==ownerGuild || buyerGuild==mayorGuild)`.
  The `!= 0` guard is REQUIRED — without it a no-guild buyer (`0`) matches a no-guild mayor (`0`) → wrongly
  exempt (breaks T-b). NPC-owned (T-a) still taxes non-mayor-guild buyers.
- **Effective tax must be THREADED** through `BuyTotalWithPercent`/`SellTotalWithPercent` (they read
  `GetTaxPermille` internally today — add an `effectiveTaxPermille` param, like `percent`); `sell.go:134`
  switch `GetSellTotal`→`*WithPercent`. tax-collect records the PAID amount (0 for exempt).
- **Owner is denormalized, not read live:** `ApplyCycle` writes `investPortOwner:{serverId}` field=portNo
  atomically; buy/sell HGETs it (a miss before the first job → treat as NPC-owned). Do NOT ZREVRANGE per trade.
- **Mayor-guild is NOT a weekly cache** — it changes mid-week (join/leave/kick); use a short-TTL (seconds)
  cache or denormalize-with-refresh.
- **Cycle id = ONE shared helper** (`floor((now−EPOCH_KST)/8h)`) used by BOTH the invest post-commit and the
  daily job (a one-tick drift strands invests). `decreaseRatio` uses the **PRE-decay** rank-1 share; the
  NPC-reclaim tax clear happens **BEFORE** the reflect — mirror `applyTownInvestToNationSharePoint.lua`
  exactly; comment + test.
- **Ally-bonus** folds into `computeBuyableStock`/`BuyableCountAt` as a STOCK overlay (like
  `applyEventBuyableMod`), not the per-user bought tally.

**How to execute:** reuse the `port_level_exp_decay_job` realmd template for the daily share job; the atomic
`ApplyCycle` Lua mirrors `applyTownInvestToNationSharePoint.lua`; land the axis-A tax changes in the SAME
task; mirror all into the localbackend guild twin (degenerate single-player — annotate). Get the
`GuildIdNpcOwner` value + the frozen Redis key stems (`investGuildShare` / `investGuildInvest` /
`investPortOwner` / `investShareLastAdvanced`) user-approved before any data is written.

### Follow-ups (deferred, not this pass — applies to axis A + B)
Industry/armory development, shipyard tax, remote invest, region / rank-tier rewards, **client UI** (both
axis A + B), **guild-specific ownership effects** (guild income/exp, emblem/territory on the port), an
*immediate* settlement-result push to already-online users (realmd→Redis→lobbyd→pushd bridge), and a
balance pass on the single-player faucet. (Axis B is no longer deferred — it is planned here as the guild
version; a literal nation-based occupancy is N/A since FS1 has no nations.)

---

## Related deferred / open items (not features — pointers)

- **Distributed-session architecture review** — kick / pushd per-user / ownership design is
  implemented and integration-tested; open design questions (sweep removal, accountId-keying,
  ack-on-no-session, two ownership records) are written up for external review in
  `reference/dist_session_review.md` (§7). Pending external answers.
- **changeServer cross-server kick** — dormant. When server-switch is enabled, FS1's
  per-(account,server)-row ownership will not kick the account's session on a different server; an
  explicit account-level prior-session kick must be added. Tripwire documented at
  `go/lobbyd/session/kick_subscriber.go` (`pendingKicks`). Cross-cutting — also belongs in `TODO.md`.
- **realmd schedule framework** — realmd runs two registered per-server cron jobs over its
  server-list provider: the trade 시세 mean-reversion recompute
  (`schedule.RegisterTradePricePercentJob`, 10-min cadence, with the 교역 이벤트 pass riding
  each fire) and the PortLevel commerce-exp decay (`RegisterPortLevelExpDecayJob`, ~8h).
  Every fire is guarded by a per-fire Redis lease (one instance runs, losers skip — see
  `schedule/job.go`), and downtime catch-up runs off per-server last-advanced stamps.
