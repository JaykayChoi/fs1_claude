package rtutil

import (
	"errors"
	"fs1/lobbyd/genv"
	"fs1/proto/co"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
	"github.com/vmihailenco/msgpack/v5"
)

var GErrNoInven = errors.New("no inventory")
var GErrNoUser = errors.New("no user")
var GErrNoMate = errors.New("no mate")
var GErrNoJob = errors.New("no job")
var GErrNoJobAwak = errors.New("no job awakening")
var GErrNoHunt = errors.New("no hunt")
var GErrNoSummon = errors.New("no summon")
var GErrNoMailbox = errors.New("no mailbox")
var GErrNoShop = errors.New("no shop")
var GErrNoDg = errors.New("no dungeon")
var GErrNoCheckIn = errors.New("no check-in")
var GErrNoTrack = errors.New("no track")
var GErrNoAdv = errors.New("no adventure")

var GErrInvalidCpContent = errors.New("invalid combat preset content")
var GErrOutOfBoundsPreset = errors.New("out of bounds preset")
var GErrNonZeroLvItem = errors.New("item of non-zero level")
var GErrZeroLvItem = errors.New("item of zero level")
var GErrMaxLvItem = errors.New("item of max level")
var GErrNoRewardItem = errors.New("no reward item")
var GErrInvalidAntPackNo = errors.New("Invalid ant no")
var GErrInvalidEvtTemplPackNo = errors.New("Invalid event template pack no")
var GErrInvalidDgEvtCatNo = errors.New("Invalid dg event category no")
var GErrInvalidDgMainCatNo = errors.New("Invalid dg main category no")
var GErrNoTicket = errors.New("no ticket")
var GErrNotMaseki = errors.New("not maseki")
var GErrInvalidItemType = errors.New("invalid item type")

var gErrIncompleteStore = errors.New("incomplete store")

// RevalidateStoreComplete is called by the LAST status endpoint (track/status) once
// every domain store has been loaded by its own status call. It verifies that all
// required stores are populated and, if so, latches IsComplete = true. After this, every
// mutation API can trust the store is fully loaded (ValidateStoreComplete) instead of
// lazily force-loading a domain mid-request (the old derived-assignment force-load path).
//
// Load order is load-bearing: the client sends status serially as
//
//	item → crew → facility → fleet → mail → track
//
// crew/status MUST come BEFORE facility + fleet because each of those derives its own
// view (facility AssignedCrewNo / ship rosters) from the ALREADY-LOADED crew store via
// wfacility.DeriveAssignedCrew / wfleet.DeriveShipRosters. track/status is LAST and
// calls this; if any earlier status was skipped/out-of-order the store is incomplete and
// this latches nothing (mutation APIs keep rejecting until a correct status sweep runs).
func RevalidateStoreComplete(c *gin.Context, store *genv.FStore) bool {
	if store.IsComplete {
		return true
	}

	// Every store a mutation API may read must be present (mirrors the FStore
	// "should not be nil after all status requests" fields).
	if store.User == nil || store.Inven == nil || store.Facility == nil ||
		store.Fleet == nil || store.Crew == nil || store.Mailbox == nil || store.Track == nil {
		JsonSerrWithError(c, serr.CodeInvalidState, gErrIncompleteStore)
		return false
	}

	store.IsComplete = true
	return true
}

// ValidateStoreComplete gates every mutation API: the store must already be fully loaded
// (IsComplete latched by the track/status RevalidateStoreComplete). A request arriving
// before the client finished its login status sweep is rejected — the handler must not
// read a half-loaded store (e.g. a nil Crew, or a Facility whose derived assigned_crew_no
// was never filled).
func ValidateStoreComplete(c *gin.Context, store *genv.FStore) bool {
	if store.IsComplete {
		return true
	}

	JsonSerrWithError(c, serr.CodeInvalidState, gErrIncompleteStore)
	return false
}

func JsonSerr(c *gin.Context, code serr.ECodeType) {
	err := serr.Get(code)
	JsonSerrFull(c, err)
}

func JsonSerrWithError(c *gin.Context, code serr.ECodeType, cause error) {
	err := serr.New(code, cause)
	JsonSerrFull(c, err)
}

func JsonSerrOpt(c *gin.Context, code serr.ECodeType, cause error) {
	if cause == nil {
		JsonSerr(c, code)
	} else {
		JsonSerrWithError(c, code, cause)
	}
}

func Msgpack(c *gin.Context, code int, obj any) {
	c.Status(http.StatusOK)
	c.Header("Content-Type", "application/msgpack; charset=utf-8")
	msgpack.NewEncoder(c.Writer).Encode(obj)
}

func JsonSerrFull(c *gin.Context, err *serr.FError) {
	out := &co.FError{}
	err.ToProto(&out.Info)
	c.Error(err)
	c.JSON(err.HttpCode(), out)
}
