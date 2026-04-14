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
var GErrResetCounterMismatch = errors.New("reset counter mismatch")
var GErrInvalidAntPackNo = errors.New("Invalid ant no")
var GErrInvalidEvtTemplPackNo = errors.New("Invalid event template pack no")
var GErrInvalidDgEvtCatNo = errors.New("Invalid dg event category no")
var GErrInvalidDgMainCatNo = errors.New("Invalid dg main category no")
var GErrNoTicket = errors.New("no ticket")
var GErrNotMaseki = errors.New("not maseki")
var GErrInvalidItemType = errors.New("invalid item type")

var gErrIncompleteStore = errors.New("incomplete store")

func RevalidateStoreComplete(c *gin.Context, store *genv.FStore) bool {
	if store.IsComplete {
		return true
	}

	// FS1: FStore 필드 축소로 Hero만 체크. 나머지 게임 시스템은 CMS 타입 생성 후 복원 예정.
	/*
		if store.Inven == nil {
			JsonSerrWithError(c, serr.CodeInvalidState, GErrNoInven)
			return false
		}
	*/
	if store.User == nil {
		JsonSerrWithError(c, serr.CodeInvalidState, GErrNoUser)
		return false
	}
	/*
		if store.MateReg == nil {
			JsonSerrWithError(c, serr.CodeInvalidState, GErrNoMate)
			return false
		}
		if store.Job == nil {
			JsonSerrWithError(c, serr.CodeInvalidState, GErrNoJob)
			return false
		}
		if store.JobAwak == nil {
			JsonSerrWithError(c, serr.CodeInvalidState, GErrNoJobAwak)
			return false
		}
		if store.Summon == nil {
			JsonSerrWithError(c, serr.CodeInvalidState, GErrNoSummon)
			return false
		}
		if store.Mailbox == nil {
			JsonSerrWithError(c, serr.CodeInvalidState, GErrNoMailbox)
			return false
		}
		if store.Dungeon == nil {
			JsonSerrWithError(c, serr.CodeInvalidState, GErrNoDg)
			return false
		}
		if store.Shop == nil {
			JsonSerrWithError(c, serr.CodeInvalidState, GErrNoShop)
			return false
		}
		if store.CheckIn == nil {
			JsonSerrWithError(c, serr.CodeInvalidState, GErrNoCheckIn)
			return false
		}
		if store.Track == nil {
			JsonSerrWithError(c, serr.CodeInvalidState, GErrNoTrack)
			return false
		}
		if store.Adv == nil {
			JsonSerrWithError(c, serr.CodeInvalidState, GErrNoAdv)
			return false
		}
	*/

	store.IsComplete = true
	return true
}

func ValidateStoreComplete(c *gin.Context, store *genv.FStore) bool {
	// TODO: 로그인 흐름 정리한 후에 return true 제거해야 됨
	return true

	// if store.IsComplete {
	// 	return true
	// }

	// JsonSerrWithError(c, serr.CodeInvalidState, gErrIncompleteStore)
	// return false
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
