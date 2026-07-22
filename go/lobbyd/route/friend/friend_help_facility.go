package friend

import (
	"fs1/cms"
	"fs1/common/timeop"
	"fs1/common/zapper"
	"fs1/lobbyd/gconf"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/subsys/notifier"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world/witem"
	"fs1/lobbyd/world/wtrack"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"
	"time"

	"github.com/gin-gonic/gin"
)

// handleHelpFacility serves friend/helpFacility: the caller (self) helps a FRIEND's producing
// facility. One help GRANTS self a heart (ItemNoHeart × FriendHelpHeartPerHelp) with its GetItem
// quest progress, bumps 1:1 intimacy on BOTH edges by FriendIntimacyPerHelp, and upserts a
// wall-clock boost WINDOW on the friend's facility (the settlement seams read that window to run
// the facility's cycles at the reduced rate). The heart + counters land on the HELPER; the boost
// lands on the OWNER (the friend).
//
// Validation order (each a SPECIFIC toast reason code — never CodeInvalidState for a routine
// reject; an unexpected DB error → CodeUnavailable):
//  1. FriendUserId == self                                   → CodeFriendSelf
//  2. not friends                                            → CodeFriendNotFound
//  3. blocked in either direction                            → CodeFriendBlocked
//  4. friend's facility missing / not producing              → CodeFriendHelpNotProducing
//     (must exist, be Placed, have a recipe (production_no != 0), AND a crew assigned)
//  5. giving cap: per-friend cnt >= FriendHelpGivePerFriendDaily
//     OR self give_total >= FriendHelpGiveTotalDaily          → CodeFriendHelpGiveLimit
//  6. receiving cap: friend receive_total >= FriendHelpReceiveTotalDaily → CodeFriendHelpReceiveLimit
//  7. accept threshold: existing boost remaining > (Max−Unit=28800) → CodeFriendHelpBoostFull
//
// Caps are re-checked by plain reset-aware reads BEFORE the tx (no SELECT … FOR UPDATE — FS1's
// batch model forbids it; the accepted mild count-race, GO_RULE.md). The single-tx write
// (wdb.SaveFriendHelp) then commits everything in strictly ascending lock order.
//
// pushd (online-only, best-effort, AFTER commit): notify the friend so a live owner's client
// updates its facility ETA. A push failure is logged, never returned — pushd is Steam-excluded
// (no localbackend twin).
//
// Localbackend parity: the friend domain is covered by the EXISTING route/friend/friend.go ↔
// LocalFriendBackend.cs file-pair anchor (no new one-sided anchor added here). The settle-seam
// boost this handler writes is read under the EXISTING facility parity anchor, and the pushd notify
// is online-only (localbackend-excluded — no twin).
func handleHelpFacility(c *gin.Context) {
	packet := &c2l.FFriendHelpFacility{}
	if !bindFriend(c, packet) {
		return
	}

	s := session.Default(c)
	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return
	}

	self := s.UserId()
	friendUserId := packet.FriendUserId
	facilityId := packet.FacilityId
	serverId := s.ServerId()

	// 1. cannot help yourself.
	if friendUserId == self {
		rtutil.JsonSerr(c, serr.CodeFriendSelf)
		return
	}

	// 2. must be a confirmed friend (one direction suffices — the edges are written together).
	if ok, err := wdb.AreFriends(self, friendUserId); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeUnavailable, err)
		return
	} else if !ok {
		rtutil.JsonSerr(c, serr.CodeFriendNotFound)
		return
	}

	// 3. blocked in either direction hides the pair both ways.
	if blocked, err := wdb.IsBlockedEitherDir(self, friendUserId); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeUnavailable, err)
		return
	} else if blocked {
		rtutil.JsonSerr(c, serr.CodeFriendBlocked)
		return
	}

	// 4. the friend's facility must exist, be placed, have a recipe, AND be crewed (actually
	// producing — a facility worth boosting). LoadFacility reads the OWNER's persisted facilities;
	// the crew presence is a separate side check (LoadFacility does not derive assigned_crew_no).
	facilities, err := wdb.LoadFacility(friendUserId)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeUnavailable, err)
		return
	}
	f, ok := facilities.MapByFacilityId[facilityId]
	if !ok || f.State != cms.FacilityStatePlaced || f.ProductionNo == 0 {
		rtutil.JsonSerr(c, serr.CodeFriendHelpNotProducing)
		return
	}
	if crewed, err := wdb.IsFacilityCrewAssigned(friendUserId, facilityId); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeUnavailable, err)
		return
	} else if !crewed {
		rtutil.JsonSerr(c, serr.CodeFriendHelpNotProducing)
		return
	}

	// now: the same instant the settle seams use (whole-second Unix). All caps + boost window math
	// key on it.
	now := timeop.UnixSecNow()
	boundary := currentDailyResetBoundary(now)

	// 5. giving caps (reset-aware): per-friend cnt AND self's total.
	giveCnt, giveCntReset, err := wdb.LoadFriendGiveDaily(self, friendUserId)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeUnavailable, err)
		return
	}
	selfGiveTotal, _, selfDailyReset, err := wdb.LoadFriendDaily(self)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeUnavailable, err)
		return
	}
	if effectiveDailyCount(giveCnt, giveCntReset, boundary) >= cms.FriendHelpGivePerFriendDaily ||
		effectiveDailyCount(selfGiveTotal, selfDailyReset, boundary) >= cms.FriendHelpGiveTotalDaily {
		rtutil.JsonSerr(c, serr.CodeFriendHelpGiveLimit)
		return
	}

	// 6. receiving cap on the friend (reset-aware).
	_, friendReceiveTotal, friendDailyReset, err := wdb.LoadFriendDaily(friendUserId)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeUnavailable, err)
		return
	}
	if effectiveDailyCount(friendReceiveTotal, friendDailyReset, boundary) >= cms.FriendHelpReceiveTotalDaily {
		rtutil.JsonSerr(c, serr.CodeFriendHelpReceiveLimit)
		return
	}

	// 7. accept threshold: reject when the facility's remaining boost is already near the cap. The
	// threshold is derived (FriendHelpBuffMaxSec − FriendHelpBuffUnitSec = 28800), no constant.
	boost, err := wdb.LoadFacilityHelpBoost(friendUserId, facilityId)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeUnavailable, err)
		return
	}
	remaining := int64(0)
	if boost.ExpireTime.After(now) {
		remaining = boost.ExpireTime.Unix() - now.Unix()
	}
	acceptThreshold := int64(cms.FriendHelpBuffMaxSec - cms.FriendHelpBuffUnitSec)
	if remaining > acceptThreshold {
		rtutil.JsonSerr(c, serr.CodeFriendHelpBoostFull)
		return
	}

	// The new window is computed ATOMICALLY in SQL from the live row inside SaveFriendHelp (so two
	// concurrent helps can't lost-update it). computeHelpBoostWindow here yields only the BEST-EFFORT
	// newExpire for the response + pushd (advisory display value; the client re-reads the authoritative
	// window from facility/status). Under a concurrent-help race the true committed window may extend
	// further than this — the status overlay reconciles it.
	_, newExpire := computeHelpBoostWindow(boost.BoostStartTime, boost.ExpireTime, now)

	// Build the heart grant + its GetItem accumulation (the acquisition point — GO_RULE.md §GetItem).
	heartRow, ok := cms.Item[cms.ItemNoHeart]
	if !ok || heartRow == nil {
		// The heart item must be defined in CMS — a missing row is genuinely broken server state.
		rtutil.JsonSerr(c, serr.CodeUnavailable)
		return
	}
	heartAmount := int(cms.FriendHelpHeartPerHelp)
	itemDiff := genv.NewItemDiff()
	witem.IncItemGroupToDiff(s, &genv.FItem{Row: heartRow, Amount: heartAmount}, itemDiff)
	// Storage gate parity: the heart is money-type so it can never be storage-rejected, but still
	// validate the diff (never discard the return) — the STANDING RULE covers every grant site.
	if serrErr := witem.ValidateOptionalDiff(c, s, itemDiff); serrErr != nil {
		rtutil.JsonSerrFull(c, serrErr)
		return
	}
	trackDiff := genv.NewTrackDiff()
	wtrack.AccumulateToDiff(s, cms.TrackingTypeGetItem, heartAmount, int(cms.ItemNoHeart), 0, trackDiff)

	// Part D (users.level shadow): heart is not Exp so the delta is nil, but detect BEFORE
	// ApplyToInventory and thread nil-safe for parity with the standard grant flow.
	var userLevel *int32
	if lv, changed := witem.UserLevelDeltaFromDiff(s.Store().Inven, itemDiff); changed {
		userLevel = &lv
	}

	if err := wdb.SaveFriendHelp(self, friendUserId, serverId, facilityId,
		itemDiff, trackDiff, userLevel, cms.FriendIntimacyPerHelp, boundary, now,
		cms.FriendHelpBuffUnitSec, cms.FriendHelpBuffMaxSec); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeUnavailable, err)
		return
	}

	// Memory mirror (GO_RULE.md §API Coding Flow step 5): apply the heart grant + track progress to
	// the helper's in-memory stores only after the tx commits.
	witem.ApplyToInventory(s, itemDiff)
	wtrack.ApplyTrackDiff(s, trackDiff)

	// Friend summary now reflects intimacy+1 (LoadUserSummary reads the just-committed edge).
	friendSummary, _, err := wdb.LoadUserSummary(self, friendUserId, serverId)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeUnavailable, err)
		return
	}

	out := &l2c.FFriendHelpFacility{
		ItemDiff:               witem.ItemDiffToProtoItems(s, itemDiff),
		Friend:                 friendSummary,
		HelpBoostExpireUnixSec: cms.FI64Id(newExpire.Unix()),
	}
	// 변경분이 있을 때만 동봉 — 없으면 비워 두어 클라가 스킵한다.
	if trackDiff.HasChange() {
		out.TrackDiff = genv.ToProtoTrackDiff(trackDiff)
	}
	c.JSON(http.StatusOK, out)

	// pushd (online-only, best-effort, AFTER the response): let a live owner's client refresh the
	// helped facility's ETA. A send error is logged, never returned (pushd is Steam-excluded).
	if err := notifier.SendFriendHelpedNotification(friendUserId, facilityId, newExpire.Unix()); err != nil {
		zapper.Warn("friend_helpFacility: SendFriendHelpedNotification failed",
			"FriendUserId", int(friendUserId), "FacilityId", int64(facilityId), "Error", err)
	}
}

// effectiveDailyCount applies the daily-reset boundary to a stored counter: a counter whose row was
// last stamped BEFORE the current boundary has lapsed and reads as 0 (a fresh day); otherwise the
// stored value stands. A zero stored time (no row) also reads as 0 (Before any real boundary).
func effectiveDailyCount(cnt int32, resetTime, boundary time.Time) int32 {
	if resetTime.Before(boundary) {
		return 0
	}
	return cnt
}

// currentDailyResetBoundary returns the most recent daily-reset instant at or before `now`, derived
// from the global reset_cycle_hour (the same source track/status uses for its DailyResetTimer). If
// now is before today's reset hour, the current boundary is yesterday's; otherwise it is today's.
func currentDailyResetBoundary(now time.Time) time.Time {
	today := timeop.TimeAtHour(now, gconf.ResetCycleHour)
	if now.Before(today) {
		return today.Add(-24 * time.Hour)
	}
	return today
}

// computeHelpBoostWindow computes the facility's new boost window [boostStart, newExpire) for one
// help applied at `now`, given the facility's previous window [prevStart, prevExpire):
//
//   - ACTIVE boost (prevExpire > now): a top-up. boostStart stays the streak's ORIGINAL start
//     (prevStart, unchanged) and newExpire = min(now+FriendHelpBuffMaxSec, prevExpire+FriendHelpBuffUnitSec)
//     — each help adds one Unit of runtime but the whole streak is capped at Max ahead of now.
//   - no row / expired (prevExpire <= now): a fresh streak. boostStart = now and
//     newExpire = now + FriendHelpBuffUnitSec (== min(now+Max, now+Unit) since Unit <= Max).
//
// The start bound is what keeps a help from retroactively boosting cycles that ran before it.
func computeHelpBoostWindow(prevStart, prevExpire, now time.Time) (boostStart, newExpire time.Time) {
	unit := time.Duration(cms.FriendHelpBuffUnitSec) * time.Second
	maxCap := now.Add(time.Duration(cms.FriendHelpBuffMaxSec) * time.Second)
	if prevExpire.After(now) {
		boostStart = prevStart
		newExpire = prevExpire.Add(unit)
		if newExpire.After(maxCap) {
			newExpire = maxCap
		}
		return boostStart, newExpire
	}
	return now, now.Add(unit)
}
