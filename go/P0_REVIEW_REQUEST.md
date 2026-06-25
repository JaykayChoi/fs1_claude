# Go Server P0 Hotfix Batch — External Review Request

This document asks an external reviewer to judge a batch of "P0" hotfixes applied to the
`go/` backend (lobbyd, pushd, gatewayd, and shared `common/` libraries). Each fix originated
from an internal review pass. For every item below, the reviewer is asked **two questions**:

1. **Was the original review finding correct?** (Was the reported problem a real problem?)
2. **Is the applied fix correct?** (Does the change properly resolve it, with no regression?)

Each item gives the file, the situation/context, the original code, the review finding, and
the applied fix as concrete before/after snippets.

> Scope note: two items from the original P0 list are intentionally excluded here because
> they were not "fix" changes — guest login was deleted entirely (handler + wdb + proto), and
> one DSN-handling item was skipped by request. Everything else is below.

Build status: `go build ./...` passes. New unit tests added for `serr`, `cms/csvdec`,
`common/random`, `common/cache` all pass. DB/Redis-dependent behaviors (mail, track, cheat,
auth) were verified by reading only; their tests need a live MySQL+Redis harness and are noted
where relevant.

---

## T-02 — gatewayd platform nil-deref + NA reject

**Files:** `go/gatewayd/selector/selector.go` (`IsUpdateNeededVersion`),
`go/gatewayd/route/endpoint/status.go` (`handleStatus`)

**Situation:** `/endpoint/status` is the public, unauthenticated client bootstrap endpoint.
The client sends a `Platform` string. The selector keeps a `Redirect` map that is populated
only for platforms `NA+1 .. Max` (i.e. iOS/AOS/etc.), never for `NA` itself.

**Original code:**
```go
redirect, ok := gEndPointSelector.Redirect[platform]
if ok {
    forceUpdate = version.LessThan(redirect.ReqVersion)
}
needUpdate = version.LessThan(redirect.RecVersion) // <-- reads redirect even when !ok
```
For `Platform:"NA"` (or any unmapped platform), `ok` is false and `redirect` is `nil`, so
`redirect.RecVersion` is a nil-pointer dereference → handler panic (HTTP 500) on a public
endpoint.

**Review finding:** Any input with an unmapped/`NA` platform panics the public status handler.

**Fix applied:**
```go
// selector.go — both reads guarded by ok
redirect, ok := gEndPointSelector.Redirect[platform]
if ok {
    forceUpdate = version.LessThan(redirect.ReqVersion)
    needUpdate = version.LessThan(redirect.RecVersion)
}
```
```go
// status.go — reject NA explicitly with a 4xx instead of letting it flow through
if platform == cms.ClientPlatformNA {
    rtutil.JsonSerr(c, serr.CodeInvalidParam)
    return
}
```

**Q1 — finding correct?** **Q2 — fix correct?** (Note: `IsUpdateNeededVersion` still
dereferences `gEndPointSelector` itself — if the selector was never initialized that is a
separate nil risk, considered out of scope here. Is that acceptable?)

---

## T-03 — witem OptUnique wrong type check

**File:** `go/lobbyd/world/witem/item.go` (`OptUniqueItemToDiff`)

**Situation:** When building an item diff, `OptUniqueItemToDiff` dedups multiple option-mutation
actions targeting the same unique item. It scans existing actions, and for a matching one it
asserts the action to `*genv.FItemActionOptUnique`.

**Original code:**
```go
if action.Type() != genv.ItemActionTypeLvUnique {   // <-- wrong action type
    continue
}
ia := action.(*genv.FItemActionOptUnique)           // asserts Opt, but gate checked Lv
```
The guard checks for `LvUnique` but the body asserts `OptUnique`. Consequences: (a) when a
`LvUnique` action precedes an `OptUnique` action for the same item No, the code passes the
`LvUnique` gate and then type-asserts it to `*FItemActionOptUnique` → panic; (b) the intended
Opt-then-Opt dedup never fires because real `OptUnique` actions are skipped by the `Lv` gate.

**Review finding:** Wrong action-type constant in the dedup gate → panic on Lv-before-Opt, and
dedup never triggers for Opt.

**Fix applied:**
```go
if action.Type() != genv.ItemActionTypeOptUnique {
    continue
}
ia := action.(*genv.FItemActionOptUnique)
```

**Q1 — finding correct?** **Q2 — fix correct?** (No DB-free unit test was added — this lives in
the item-diff subsystem exercised by the in-process harness that needs MySQL.)

---

## T-04 — witem discarded `AddUniqueToSlice` return value

**File:** `go/lobbyd/world/witem/item.go` (`prepareItemActionIncSingle`)

**Situation:** When a unique item is granted with no option object (`Opt == nil`), it is
invalid and its No should be recorded in `diff.BadUniqueItems` so validation rejects the grant.
`container.AddUniqueToSlice` appends to a slice and **returns** the (possibly reallocated)
slice.

**Original code:**
```go
if isUnique && src.Opt == nil {
    container.AddUniqueToSlice(diff.BadUniqueItems, src.Row.No) // return value discarded
    return fItemActionInc{nil, false}
}
```
Because the return value is dropped, `diff.BadUniqueItems` is unchanged whenever the append
reallocates (or starts from nil). The malformed unique grant then silently passes validation
while the action itself is dropped — an invisible partial reward.

**Review finding:** Discarded append return → the bad-unique No is never recorded → malformed
unique grant silently "succeeds" with the item missing.

**Fix applied:**
```go
diff.BadUniqueItems = container.AddUniqueToSlice(diff.BadUniqueItems, src.Row.No)
return fItemActionInc{nil, false}
```

**Q1 — finding correct?** **Q2 — fix correct?**

---

## T-05 — cheat/setBoolVar missing dev gate

**File:** `go/lobbyd/route/cheat/var.go` (`handleSetBoolVar`)

**Situation:** Every sibling cheat handler calls `validateCheatInProgress(c)` first, which
rejects non-dev accounts (`CodeCheatForbidden`). `handleSetBoolVar` flips **process-global**
flags (`BypassConsumeCash`, `BypassConsumeAd`, …) that affect all players on the node.

**Original code:** `handleSetBoolVar` had no dev gate — it bound the packet and immediately
switched on `packet.Var` to set the global flag.

**Review finding:** On a cheat-enabled build, a non-dev session could toggle process-global
cheat flags because this one handler skipped the dev check.

**Fix applied:**
```go
func handleSetBoolVar(c *gin.Context) {
    if validateCheatInProgress(c) == nil {
        return
    }
    packet := &c2l.FCheatSetBoolVar{}
    ...
```

**Q1 — finding correct?** **Q2 — fix correct?** (`validateCheatInProgress` also requires a fully
loaded Store via `ValidateStoreComplete`. For a global-flag toggle that store requirement is
arguably stronger than necessary, but it matches every sibling handler. Acceptable?)

---

## T-06 — websvc shutdown nil-deref

**File:** `go/common/websvc/svc.go` (`shutdown`)

**Situation:** `RunUntilSignal` shuts down a slice of services in a loop. A service whose
`goRun` never ran has a nil `srv` and nil `listener`.

**Original code:**
```go
func (this *FWebSvc) shutdown(ctx context.Context) {
    if this.srv == nil {
        zapper.Warn("Bad shutdown request", "Name", this.Name)
    }                          // <-- no return; falls through
    this.listener.shutdown()   // <-- nil listener panic
    if err := this.srv.Shutdown(ctx); err != nil { ... } // nil srv panic
}
```

**Review finding:** A never-started service panics the multi-service shutdown loop (nil
`listener`/`srv`).

**Fix applied:**
```go
if this.srv == nil {
    zapper.Warn("Bad shutdown request", "Name", this.Name)
    return
}
if this.listener != nil {
    this.listener.shutdown()
}
if err := this.srv.Shutdown(ctx); err != nil { ... }
```

**Q1 — finding correct?** **Q2 — fix correct?**

---

## T-07 — csvdec uint empty-cell panic

**File:** `go/cms/csvdec/decode.go` (`decodeUintN`)

**Situation:** CMS CSV decoding maps empty cells to a zero value per field kind, via reflection.

**Original code:**
```go
func decodeUintN(bits int) fDecodeFunc {
    return func(s string, v reflect.Value) error {
        if len(s) > 0 {
            ...
            v.SetUint(n)
        } else {
            v.SetInt(0)   // <-- SetInt on a Uint reflect.Value panics
        }
        return nil
    }
}
```
`reflect.Value.SetInt` panics when the value's kind is unsigned. So any blank cell in a `uintN`
column panics `cms.Init()` at boot.

**Review finding:** Empty uint cell → `SetInt(0)` on a Uint value → panic in `cms.Init()`.

**Fix applied:** `v.SetInt(0)` → `v.SetUint(0)`.

**Tests added** (`cms/csvdec/decode_test.go`, package previously had zero tests): empty cell →
uint8/16/32/64 zero; empty → int zero; "255"→uint8 ok; "256"→uint8 overflow error (no
truncation); "-1"→uint error; empty → float/bool defaults; empty `[]uint16`; non-numeric →
error. All pass.

**Q1 — finding correct?** **Q2 — fix correct?**

---

## T-08 — pushd text filter dead bounds check

**File:** `go/pushd/hub/text_filter.go` (`GetForbiddenWords`)

**Original code:**
```go
if slot < 0 && slot >= len(forbiddenWords[filterType][matchType]) {
    return ""
}
return forbiddenWords[filterType][matchType][slot]
```
The `&&` can never be true (a number cannot be both `< 0` and `>= len`), so the guard never
fires and an out-of-range `slot` indexes the slice → panic.

**Review finding:** `&&` should be `||`; the bounds check is dead and an out-of-range slot
panics.

**Fix applied:** `if slot < 0 || slot >= len(...) { return "" }`.

**Q1 — finding correct?** **Q2 — fix correct?**

---

## T-09 — OAuth verifier returns identity on failure + unchecked `kid`

**Files:** `go/common/oauth_jc/apple/verifier.go`, `go/common/oauth_jc/google/verifier.go`

**Situation:** `VerifyAppleToken` / `VerifyGoogleToken` parse and verify a signed JWT and return
an `*oauth.FOauthId` identity. The signing key is selected inside the JWT keyfunc using the
`kid` header.

**Original code (Apple):**
```go
idToken, err := jwt.ParseWithClaims(token, &IDTokenClaims{}, func(t *jwt.Token) (interface{}, error) {
    kid := t.Header["kid"].(string) // panics if kid missing / not a string
    ...
})

oauthId := &oauth.FOauthId{                              // built even when err != nil
    Id:    idToken.Claims.(*IDTokenClaims).Subject,
    ...
}
return oauthId, err                                     // returns (identity, err) on failure
```
On a forged/expired token, `err` is non-nil but a populated `oauthId` is still returned. Any
caller that checks `oauthId != nil` (instead of `err`) authenticates the attacker. Also, a
missing/non-string `kid` panics the keyfunc. Google had the same `kid` issue (it already
returned `nil` on `err`, but built the identity via repeated unchecked assertions).

**Review finding:** (a) Identity returned alongside a verification error → auth bypass for
callers that check the identity rather than the error; (b) unchecked `kid` type assertion →
panic on a malformed header.

**Fix applied (Apple; Google analogous):**
```go
kid, ok := t.Header["kid"].(string)
if !ok {
    return nil, errors.New("missing or non-string kid header")
}
...
// after ParseWithClaims:
if err != nil {
    return nil, err
}
if idToken == nil || !idToken.Valid {
    return nil, errors.New("apple token invalid")
}
claims, ok := idToken.Claims.(*IDTokenClaims)
if !ok {
    return nil, errors.New("invalid claims type")
}
oauthId := &oauth.FOauthId{ Id: claims.Subject, ... }
return oauthId, nil
```

**Q1 — finding correct?** **Q2 — fix correct?** (Full audience/issuer/alg-pinning hardening is a
separate, larger task and was intentionally NOT done here; this item only removes the
return-identity-on-failure foot-gun and the `kid` panic. Is that scoping acceptable?)

---

## T-10 — App Store `ParseSignedTransactions` swallows errors

**File:** `go/common/iap/appstore/store.go` (`ParseSignedTransactions`)

**Original code:**
```go
result := make([]*JWSTransaction, 0)
for _, v := range transactions {
    trans, err := c.parseSignedTransaction(v)
    if err == nil && trans != nil {
        result = append(result, trans)   // silently drop failures
    }
}
return result, nil                       // always nil error
```
A signature/format verification failure is silently dropped. Callers that index `result[0]`
panic on an all-bad batch, and a verification failure is masked as "transaction absent" on a
money path.

**Review finding:** Verification failures on a payment path are silently swallowed.

**Fix applied:**
```go
trans, err := c.parseSignedTransaction(v)
if err != nil {
    return nil, fmt.Errorf("appstore: transaction verify failed: %w", err)
}
if trans == nil {
    return nil, fmt.Errorf("appstore: transaction verify returned nil transaction")
}
result = append(result, trans)
```

**Q1 — finding correct?** **Q2 — fix correct?** (Fail-fast on the first bad item vs.
collect-all-errors — is fail-fast the right policy here?)

---

## T-11 — Remove the catch-all `CodeGeneral` error

**Files:** `go/codegen/protopro/desc/error.yml` (codegen source), regenerated
`go/serr/error_gen.go` + `FS1/Assets/Scripts/Network/Error_gen.cs`, `go/serr/serr.go`, and ~55
call sites across lobbyd/pushd handlers.

**Situation:** `serr.Get(code)` resolves a numeric error code to an `FError` with an HTTP
"handle" (None/Toast/Close/Login). `CodeGeneral` mapped to `HandleClose` (HTTP 400, close the
connection). Two problems: (a) `Get` used `CodeGeneral` as the fallback for any out-of-range
code, **rewriting** the code to 1 and closing the connection; (b) ~55 handler sites used
`serr.CodeGeneral` as a generic "something failed" code — mostly wrapping internal DB errors —
so a transient DB blip closed the player's connection (force logout).

**Original code:**
```go
// serr.go
func Get(code ECodeType) *FError {
    if int(code) >= len(gErrorList) {
        zapper.Warn("Invalid error code", "Code", code)
        return gErrorList[1]   // CodeGeneral -> HandleClose, code rewritten to 1
    }
    return gErrorList[code]
}
```
```go
// typical handler site (x55)
rtutil.JsonSerrWithError(c, serr.CodeGeneral, err) // err is usually an internal/DB failure
```

**Review finding (and the requested change):** Remove `CodeGeneral` entirely; return
situation-appropriate errors instead; the unknown-code fallback must not close the connection
or masquerade as another code.

**Fix applied:**
1. Replaced `general` with a **reserved tombstone** entry (`deprecated_general`) at the same
   slot in `error.yml`, and appended a new `server_error` code with `handle: toast`
   (non-closing). This keeps the usable catch-all gone (`serr.Get` never returns the tombstone)
   while **preserving every existing error-code number** — `panic`=2, `invalid_param`=3, … are
   unchanged; only `server_error`=37 is new. Re-ran codegen for both `go/serr/error_gen.go` and
   the Unity client `Error_gen.cs`; the client regen is **non-breaking** (no renumber), so no
   lockstep deploy window. (An earlier iteration removed the slot and renumbered the enum; that
   was reverted in favor of this tombstone after review feedback flagged the deploy risk.)
2. Rewrote `serr.Get` for unknown codes to preserve the original numeric code and use a
   non-closing toast handle:
   ```go
   if int(code) >= len(gErrorList) {
       zapper.Warn("Invalid error code", "Code", code)
       return &FError{ code: code, handle: HandleToast, rawErr: fmt.Errorf("unknown error code %d", code) }
   }
   ```
3. Added an `init()` drift assertion: `int(CodeMax) == len(gErrorList) == len(gStrsCode)` or
   panic at boot.
4. Replaced all ~55 `serr.CodeGeneral` call sites. The overwhelming majority wrap internal/DB
   failures and were mapped to the new **`serr.CodeServerError`** (toast, non-closing). One
   non-internal site was given a more specific code: `dev.go`'s "DevLogin is not allowed"
   (a GM-only policy rejection) now returns `serr.CodePrelaunchGmAccess`.

**Tests added** (`serr/serr_test.go`): unknown code preserves its value and is not close-class;
`CodeServerError` is toast/not-close; table-consistency invariant. All pass.

**Q1 — finding correct?** **Q2 — fix correct?** Specific sub-questions for the reviewer:
- Is collapsing ~54 of the 55 internal-failure sites onto a single new `CodeServerError`
  acceptable, or should specific sites get more granular business codes (e.g. some `item`/
  `facility` failures that are really validation, not server errors)?
- Is `handle: toast` (non-closing, HTTP 499) the right handle for an unexpected internal error,
  given a dedicated 500/server-error HTTP handle (which would require client work) was
  intentionally out of scope for this batch?
- (Resolved per review feedback: the enum value is now kept as a reserved tombstone, so no
  renumber / no lockstep deploy is required.)

---

## T-12 — cache manager: stale-timer eviction, timer leaks, zero-cap panic

**File:** `go/common/cache/cache.go`

**Situation:** `FManager` is an LRU-ish store cache (used for the lobbyd player-state store and
the pushd user store). Each entry has a `time.AfterFunc` expiry timer. `GetStore` checks an
entry out (deletes it, stops its timer); `PutStore` re-inserts.

**Original code:**
```go
expireTimer := time.AfterFunc(this.cacheTimeout, func() {
    if entry := this.expireByTimer(key); entry != nil {  // captures KEY only
        ...
    }
})
...
func (this *FManager[K, V]) expireByTimer(key K) *FCacheEntry[V] {
    if entry, ok := this.entries.Get(key); ok {
        this.entries.Delete(key)   // deletes whatever is at key now
        return entry
    }
    return nil
}
```
Problems: (a) the timer captures only the **key**; if a key is checked out and re-put, the
original timer (if it had already fired and was racing `Stop()`) deletes the **fresh** entry;
(b) capacity-eviction and overwrite paths did not `Stop()` the removed entry's timer (leak +
a live timer that later runs against a gone key); (c) `NewManager` with `cacheMaxEntries <= 0`
panics on first `PutStore` (`Len() >= 0` true on empty map → `Front()` nil).

**Review finding:** Stale timer can evict a re-put fresh entry; timers leak on evict/overwrite;
zero capacity panics on first put.

**Fix applied:**
- Capture the specific `*FCacheEntry` pointer; `expireByTimer(key, expected)` deletes only when
  the stored entry **is** that pointer.
- `Stop()` the old timer on overwrite-in-`PutStore` and on capacity-evict.
- `NewManager` fails fast (`zapper.Fatal`) when `cacheEnabled && cacheMaxEntries <= 0`.

```go
entry := &FCacheEntry[V]{ store: store }
entry.expireTimer = time.AfterFunc(this.cacheTimeout, func() {
    if this.expireByTimer(key, entry) { ... }
})
...
func (this *FManager[K, V]) expireByTimer(key K, expected *FCacheEntry[V]) bool {
    if e, ok := this.entries.Get(key); ok && e == expected {
        this.entries.Delete(key)
        return true
    }
    return false
}
```

**Tests added** (`common/cache/cache_test.go`, white-box, deterministic): stale-pointer timer
does not evict fresh entry; checkout+re-put survives the old timer firing; capacity-evict stops
the evicted timer; overwrite stops the old timer. All pass.

**Q1 — finding correct?** **Q2 — fix correct?** (The zero-cap guard fires only when
`cacheEnabled` is true, since a disabled cache never reaches the panic path — is gating the
fatal on `cacheEnabled` acceptable, or should construction reject `<= 0` unconditionally?)

---

## T-13 — mail receiveAll non-deterministic batch selection

**File:** `go/lobbyd/route/mail/mail_receive_all.go`

**Situation:** `handleReceiveAll` collects eligible mails from `mailbox.Mails` (a **map**) and
caps the batch to `cms.MailboxSize`. Map iteration order in Go is randomized.

**Original code:**
```go
for _, mail := range mailbox.Mails { ... eligible = append(eligible, ...) }
if len(eligible) > int(cms.MailboxSize) {
    eligible = eligible[:cms.MailboxSize]   // truncates an unordered slice
}
```
Which 50 mails get processed differs run-to-run for identical mailbox state.

**Review finding:** Non-deterministic truncation over map-iteration order; the processed subset
is unpredictable.

**Fix applied:** sort `eligible` by mail id ascending before truncating.
```go
slices.SortFunc(eligible, func(a, b eligibleMail) int {
    return cmp.Compare(uint64(a.mail.Id), uint64(b.mail.Id))
})
if len(eligible) > int(cms.MailboxSize) { eligible = eligible[:cms.MailboxSize] }
```

**Q1 — finding correct?** **Q2 — fix correct?** (Sort key = mail id.)

> Author note (re: a reviewer suggestion to sort by `created_dt`): mail IDs are **sqflake**
> values (`wmail.GenId()` → 41-bit-ms-timestamp prefix), i.e. monotonic with creation time, so
> lowest-id-first is already effectively oldest-first. Mail id is also unique, non-null, and
> collision-free, whereas `created_dt` is second-granularity and can tie. Kept mail id as the
> stable key for those reasons; the two orderings are equivalent in intent.

---

## T-14 — wtrack empty `MainQuestArr` boot guard

**File:** `go/lobbyd/world/wtrack/track.go` (`Init`)

**Situation:** Several main-quest request paths dereference `cms.MainQuestArr[0]`. If the
`main_quest` CMS sheet is empty/filtered, every user request 500s at runtime. `cms.Init` runs
before `wtrack.Init` in `lobbyd.go`.

**Original code:** `Init` did `buildPlayTrackKeys()` with no validation of `MainQuestArr`.

**Review finding:** An empty `main_quest` sheet should fail loudly at boot rather than 500 every
user at request time.

**Fix applied:**
```go
func Init() {
    if len(cms.MainQuestArr) == 0 {
        zapper.Fatal("main_quest sheet is empty — at least one main quest is required")
    }
    buildPlayTrackKeys()
    ...
}
```

**Q1 — finding correct?** **Q2 — fix correct?** (Fail-fast at boot vs. tolerating an empty sheet
and guarding each `[0]` access — which is preferable for this project?)

---

## T-15 — time-contract unchecked type assertions

**File:** `go/lobbyd/world/witem/unique.go` (`findTimeContractNextStartUnixSec`,
`hasEffectiveTimeContract`)

**Situation:** Time-contract unique items store their option object as `any` (`OptObj`). These
two functions assert it to `*co.FUniqueItemOptTc` with no comma-ok. `HasContract` already has a
defensive `default` branch for ItemType drift.

**Original code:**
```go
for _, item := range ug.Items {
    tc := item.OptObj.(*co.FUniqueItemOptTc)   // panics on a mismatched OptObj
    candiUnixSec = num.Max(int64(tc.EndUnixSec), candiUnixSec)
}
```
If CMS data drift puts a non-time-contract opt object under a contract ItemType, the assertion
panics the request.

**Review finding:** Unchecked type assertions on CMS-derived data → panic on ItemType drift.

**Fix applied (both functions):**
```go
tc, ok := item.OptObj.(*co.FUniqueItemOptTc)
if !ok {
    warnInvalidUniqueItem("Non time-contract opt in time-contract group", ug.Row)
    continue
}
```

**Q1 — finding correct?** **Q2 — fix correct?** (Skip-and-warn mirrors `HasContract`'s existing
defensive pattern — appropriate?)

---

## T-16 — utility panic guards (weighted roll / circular buffer / xlsx)

**Files:** `go/common/random/random.go` (`indexWithTotalWith`),
`go/common/container/circular_buffer.go` (`NewCircularBuffer`),
`go/common/xlsx/xlsx.go` (`GetSheetCSV`)

**Original code (weighted roll):**
```go
func indexWithTotalWith(gen iGen, totalWeight int, weights []int32) int {
    randomWeight := gen.Intn(totalWeight)  // gen.Intn(0) panics
    ...
    panic("impossible")
}
```
A malformed gacha CMS table (empty weights or all-zero total) makes `gen.Intn(0)` panic on a
live roll path.

**Original code (others):** `NewCircularBuffer(size)` with `size <= 0` → division by zero on
`% this.size` (or `make` panic); `GetSheetCSV` did `rows[0]`/`rows[1:]` with no empty-sheet
guard.

**Review finding:** Bad CMS data / misconfiguration causes panics on these utility paths;
degrade to an error/sentinel instead.

**Fix applied:**
```go
// random
if totalWeight <= 0 || len(weights) == 0 {
    return -1
}
// circular buffer
if size <= 0 {
    panic("container.NewCircularBuffer: size must be > 0") // fail-fast at construction
}
// xlsx
if len(rows) == 0 {
    return FCSV{}, fmt.Errorf("sheet %q has no rows", sheetName)
}
```

**Tests added** (`common/random/random_test.go`): `IndexWithTotal(0,..)`, all-zero weights, and
nil weights all return `-1`. Pass.

**Q1 — finding correct?** **Q2 — fix correct?** Sub-questions:
- The weighted roll now returns `-1`; callers index a slice with the result. Returning `-1`
  removes the panic *inside* `random`, but a caller doing `weights[idx]` would still panic on
  `-1`. Should callers be audited/guarded too, or is `-1` the agreed contract for "no
  selectable entry"?
- For `NewCircularBuffer`, a fail-fast **panic** at construction (vs. returning an error) — is
  that the right call for a constructor misuse?

> Author note (re: a reviewer request to audit weighted-roll callers): `FGen.Index` /
> `Index10K` / `Index10M` / `IndexWithTotal` currently have **zero production callers** — the
> gacha/roll subsystem is not yet ported (same status as the IAP code). So the `-1` sentinel
> introduces no new panic anywhere today; the caller audit is real but belongs in the PR that
> restores the roll subsystem, not as a blocker on this batch.

---

## T-18 — IAP purchase-token leak in logs

**File:** `go/common/iap/galaxystore/store.go` (`SendConsumptionInfo`)

**Original code:**
```go
var reqRaw bytes.Buffer
_ = req.Write(&reqRaw)
zapper.Debug("Received consumption body for galaxy store", "req", reqRaw.String(), "res", string(byteData))
```
`req.Write` serializes the **entire** HTTP request including `Authorization: Bearer <token>`
and the purchase token in the URL — written to logs.

**Review finding:** Logs leak the auth header and purchase token.

**Fix applied (revised after review):** the consume endpoint embeds `{purchaseToken}` as a path
segment, so logging the *resolved* `endpoint` would still leak the token. The log now uses the
host + the **un-substituted** path template only:
```go
zapper.Debug("Galaxy store consumption response",
    "Method", req.Method, "Host", req.URL.Host, "Path", PathConsumePurchase,
    "Status", resp.StatusCode)
```
Audited onestore + appstore for the same `req.Write(...).String()` pattern — none found.

**Q1 — finding correct?** **Q2 — fix correct?** (The purchase token is now treated as a secret
on par with the bearer token — neither the header nor the resolved URL is logged.)

---

## T-19 — galaxy/onestore accept error responses as valid purchases

**Files:** `go/common/iap/galaxystore/store.go`, `go/common/iap/onestore/store.go`
(`GetTransactionInfo`)

**Situation:** These verify a purchase by calling the store's receipt API and unmarshalling the
response into a struct, then callers treat the result as a valid purchase.

**Original code (galaxy):**
```go
byteData, _ := io.ReadAll(resp.Body)
var rsp FTransactionInfo
if err := json.Unmarshal(byteData, &rsp); err != nil { return nil, err }
return &rsp, nil   // no status check, no state check, productId param ignored
```
A non-200/error/empty body unmarshals into a zero-value struct that reads as "valid, not
cancelled". OneStore had an error-shape check but no HTTP-status check and no `purchaseState`
validation.

**Review finding:** A transient upstream error or mismatched product can read as a successful
purchase.

**Fix applied (galaxy):** require HTTP 200; reject non-zero `errorCode`; require
`status == "CHARGED"`; reject non-empty `cancelDate`; require `ItemId == productId`.
**(onestore):** require HTTP 200 (after the existing error-shape check); require
`purchaseState == 0` (PURCHASED).

```go
// galaxy
if resp.StatusCode != http.StatusOK { return nil, fmt.Errorf("galaxystore http status %d: %s", ...) }
if rsp.ErrorCode != 0 { return nil, ... }
if !strings.EqualFold(rsp.Status, "CHARGED") { return nil, ... }
if rsp.CancelDate != "" { return nil, ... }
if rsp.ItemId != productId { return nil, ... }
```

**Q1 — finding correct?** **Q2 — fix correct?** Sub-questions:
- The Samsung "valid" state is assumed to be the literal `"CHARGED"`. Is that the correct/
  complete success state for the v6 receipt API? Are there other valid states (e.g. partial
  refund) to enumerate?
- OneStore `FTransactionInfo` has no product-id field (productId is bound into the request URL),
  so no response-side product match is done — acceptable?

---

## T-20 — S3 presign lifetime clamp + SES address validation

**Files:** `go/common/aws/s3/presigner.go`, `go/common/aws/ses/sesclient_ex.go`

**Situation (S3):** `GetObject`/`PutObject`/`DeleteObject` presign with
`opts.Expires = time.Duration(lifetimeSecs * int64(time.Second))` and `context.TODO()`. A
non-positive or huge `lifetimeSecs` is unbounded, and `lifetimeSecs * int64(time.Second)` can
overflow int64.

**Fix applied (S3):** clamp to `(0, 900]` seconds (error otherwise), use
`time.Duration(lifetimeSecs) * time.Second` (no overflow), and a 10s timeout context instead of
`context.TODO()`, in all three methods.

**Situation (SES):** `SendEmail`/`SendTemplatedEmail` used `context.TODO()` and never validated
addresses, despite an existing-but-unused `IsValidEmailAddress`.

**Fix applied (SES):** validate sender + recipient via `IsValidEmailAddress` (rejects malformed
addresses / header-injection newlines), use a 10s timeout context.

**Deliberate deviation flagged for review:** the original finding also asked to **HTML-escape
user-derived body/subject**. This was **intentionally NOT applied**, because blanket
`html.EscapeString` on the HTML body would break legitimate HTML emails, and escaping a
plain-text `Subject` Content would visibly corrupt it (`&` → `&amp;`). The position taken is
that escaping of user-derived fragments belongs at the **caller** that composes the HTML, not in
this generic mailer.

**Q1 — finding correct?** **Q2 — fix correct?** Specifically: is dropping the
"HTML-escape body/subject" part the right call, or should the mailer escape (and how, given the
body is intentional HTML)?

---

## T-21 — random: unseedable globals + unlocked state mutators

**File:** `go/common/random/random.go`

**Situation:** Package-level funcs (`random.Intn`, `random.Range`, …) are meant to participate
in the seed/snapshot machinery. `FGen`'s draw methods lock `this.locker`.

**Original code:**
```go
type fGlobalGen struct{}
func (this *fGlobalGen) Intn(n int) int { return rand2.IntN(n) } // math/rand/v2 GLOBAL, unseedable
var gGen *fGlobalGen
func init() { gGen = &fGlobalGen{} }

func (this *FGen) SetSeed(s1, s2 uint64) { this.seed1, this.seed2 = s1, s2; this.pcg.Seed(s1, s2) } // no lock
func (this *FGen) State() []byte { ... }  // no lock, races draws
```
Bare-func rolls bypassed the seedable generator (used the process-global `math/rand/v2`), so
`SetSeed`/snapshot had no effect on them. Separately, `SetSeed`/`SetState`/`ResetSeed`/
`RestoreSeed`/`Seed`/`State` mutated/read PCG state without the lock that draws hold → data race.

**Review finding:** Package funcs are unseedable; state mutators/readers are unlocked and race
concurrent draws.

**Fix applied:**
- `gGen` is now a `*FGen` initialized via `NewLocked()`; removed the `fGlobalGen` shim. Bare
  funcs now route through the seedable, locked singleton.
- All of `Seed`/`SetSeed`/`State`/`SetState`/`ResetSeed`/`RestoreSeed` take `this.locker`.
- Added a doc comment that PCG is not crypto-grade (tokens/nonces must use `crypto/rand`).

**Tests added** (`common/random/random_test.go`): `TestGlobalFuncsAreSeedable` (reseeding the
singleton reproduces the bare-func sequence — fails against the old shim). Pass.

**Q1 — finding correct?** **Q2 — fix correct?**

---

## T-22 — webreq hardening

**File:** `go/common/webreq/req.go`

**Situation:** `Req` builds an HTTP request with a zero-value `http.Client{}` (no timeout),
`io.ReadAll`s the whole response, and only accepts exactly 200. (It currently has no callers —
this makes the utility safe-by-default.)

**Original code:**
```go
cli := &http.Client{}
resp, err := cli.Do(req)
...
body, err = io.ReadAll(resp.Body)
...
if resp.StatusCode != http.StatusOK { return nil, errors.New("http status code is not 200") }
```

**Fix applied:**
```go
var gReqClient = &http.Client{Timeout: 30 * time.Second}
const reqMaxBodyBytes = 10 << 20
...
resp, err := gReqClient.Do(req)
...
body, err = io.ReadAll(io.LimitReader(resp.Body, reqMaxBodyBytes))
...
if resp.StatusCode < 200 || resp.StatusCode >= 300 { return nil, errors.New("http status code is not 2xx") }
```

**Q1 — finding correct?** **Q2 — fix correct?** (30s timeout, 10 MiB body cap, accept-any-2xx —
reasonable defaults for a shared utility?)

---

## T-23 — gatewayd cleanups (Review-version warn + dead vars)

**Files:** `go/gatewayd/selector/selector.go`, `go/gatewayd/route/endpoint/endpoint.go`,
`go/gatewayd/route/gm/gm.go`

**Situation:** In `newEndpointSelector`, a malformed `Review` version string was silently
zeroed, leaving `ReviewVersion` at `0.0.0` — which `IsMatchingVersion` would treat as
"review build" for a `0.0.0` client. Two `gErrUnversioned` error vars were unused.

**Original code:**
```go
reviewVersion, err := DecodeAppVersion(elem.Review)
if err == nil {
    redirect.ReviewVersion = reviewVersion
}   // else: silently left at zero value
```

**Fix applied:**
```go
if err == nil {
    redirect.ReviewVersion = reviewVersion
} else {
    zapper.Warn("Malformed review version — defaulting to 0.0.0",
        "Platform", i, "Review", elem.Review, "Error", err)
}
```
Deleted the unused `gErrUnversioned` vars (and the now-unused `errors` import) from `endpoint.go`
and `gm.go`.

**Q1 — finding correct?** **Q2 — fix correct?** (Should a malformed Review version be a hard
error at config load rather than a warning + 0.0.0 default?)

> Author note (re: a reviewer preference for a hard config-load error): `Required` and
> `Recommended` versions already hard-fail (`newEndpointSelector` returns the error). Only
> `Review` uses the soft `if err == nil` pattern — it is **optional by design**. Failing
> gatewayd's boot on a malformed *optional, cosmetic* review-routing string trades a minor
> routing issue for a hard availability outage, so the warning was kept (consistent with the
> existing "Review is optional" intent). A louder Error-level config-load log is a reasonable
> middle ground if stricter visibility is wanted, but not boot-fatal.

---

## Summary of deliberate deviations / open scoping questions

These are the points where the implementation diverged from a literal reading of a finding, or
where a scoping decision was made — each is the most useful thing for the reviewer to confirm:

- **T-11:** all internal-failure sites were collapsed onto one new `CodeServerError` (toast,
  non-closing) rather than hand-picking a distinct business code per site; a dedicated HTTP-500
  server-error handle was left out of scope (would require client changes). `general` is kept as
  a reserved tombstone so existing error-code numbers are unchanged (no wire renumber, no
  lockstep deploy).
- **T-18:** revised after review — the consume URL embeds the purchase token as a path segment,
  so the log now emits host + path template only, never the resolved URL.
- **T-20 (SES):** the "HTML-escape body/subject" half of the finding was intentionally dropped
  (would break HTML email / corrupt plain-text subjects); only address validation + timeout
  contexts were applied.
- **T-09:** only the return-identity-on-failure foot-gun and `kid` panic were fixed; full
  audience/issuer/alg-pinning hardening was left to a separate task.
- **T-16:** the weighted-roll guard returns `-1`; downstream callers that index with the result
  were not audited in this batch.
- **T-12:** the zero-capacity fatal is gated on `cacheEnabled`.
- **T-19:** Samsung "valid" state assumed to be literal `"CHARGED"`.
