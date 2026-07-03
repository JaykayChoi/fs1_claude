# Development Backlog

Feature-level work queue. Each entry points to its detailed plan/spec and lists the prerequisites
that must be done before implementation can start. Entries are removed from this queue once their implementation is complete.


---

## Auction (player-to-player marketplace)

Fixed-price player marketplace. "Auction" is the symbolic name only — there is no bidding. Ported
from the UWO reference ("CashMarket") and adapted to lobbyd conventions.

- **Status:** design complete, ready for implementation.
- **Plan & spec:** `.omc/plans/auction-server-impl.md` — data model, value flow, Redis index,
  proto/codegen, Go package layout, CMS schema & data spec, and implementation phases.
- **Reference source:** `reference/old_uwo/server` (lobbyd `auction.ts` / packet handlers / txn / SP
  / redis scripts).
- **Scope (v1):** register / query / buy / cancel / receiveProceeds / reregister; stackable +
  unique items; single in-game currency (Gold); Redis ZSET browse index; explicit-collect
  settlement; online only (excluded from the Steam localbackend build).

### Prerequisites before implementation

**User — CMS data only, entered in Excel under `fs1_design_docs/excel/`:**

1. **`AuctionItem.xlsx`** (new sheet) — one row per item that may be listed on the marketplace. A
   row present = that item is auctionable.

   | Column | Meaning |
   |---|---|
   | No | row id |
   | ItemNo | cms item no |
   | PriceMin | min listing price (`0` = no lower bound) |
   | PriceMax | max listing price (`0` = no upper bound) |

   Include the stackable items and the unique items chosen to be tradeable (e.g. maseki).

2. **`Const.xlsx`** (add rows) — economy constants (recommended values; final values are the
   designer's call):

   | Name | Value | Meaning |
   |---|---|---|
   | AuctionListingFeePermil | 50 | listing fee = `price × permil / 1000` (5%); **set 0 → no listing fee** |
   | AuctionSaleCommissionPermil | 150 | sale commission deducted from seller proceeds (15%) |
   | AuctionListingDurationSec | 172800 | listing lifetime (48h) |
   | AuctionActivationCooltimeSecMin | 300 | min activation delay before buyable/visible (5m) |
   | AuctionActivationCooltimeSecMax | 1200 | max activation delay (20m) |
   | AuctionMaxListingsPerUser | 10 | max concurrent active listings per user |
   | AuctionHistoryLimitDay | 28 | sold/done history retention window |
   | AuctionProductsPerPage | 50 | query page size |

**Claude — no user action (done during implementation):**

- **DB schema** — migration creating the `auctions` table (global shared, world DB). No user work
  needed; included here for reference:

  ```
  auctions (
    id PK (sqflake), seller_user_id, buyer_user_id, state,
    product_category, product_no, price, count, extra JSON,
    create_time_unix_sec, expiration_time_unix_sec, transaction_time_unix_sec
  )
  ```

- **CMS schema** — add the `auction_item` table and the `auction_category` / `auction_sort_policy`
  enums to the codegen descriptors, then run codegen (the user only fills the Excel data above).
- **Proto / error / id** — `co` / `c2l` / `l2c` message pairs, auction error codes, and the
  `auction_product` id, via descriptors + codegen.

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
