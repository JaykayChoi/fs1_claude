package track

import (
	"github.com/gin-gonic/gin"
)

// FS1: 미복원 japchae 핸들러의 에러 변수 — 복원 시 주석 해제
// var gErrInvalidFestivalSchedule = errors.New("invalid festival schedule")
// var gErrInvalidFestivalStep = errors.New("invalid festival step")
// var gErrNotEnoughScore = errors.New("not enough score")

func Route(secure *gin.RouterGroup) {
	secure.POST("/track/status", handleStatus)
	secure.POST("/track/mainquest/accept", handleMainQuestAccept)
	secure.POST("/track/mainquest/reward", handleMainQuestReward)

	// FS1: 미복원 japchae 엔드포인트 — 서브시스템 복원 시 주석 해제
	// secure.POST("/track/event/gazua", handleEventGazua)
	// secure.POST("/track/event/selectSummonItem", handleEventSelectSummonItem)
	// secure.POST("/track/event/getSummonAccReward", handleEventGetSummonAccReward)
	// secure.POST("/track/festival/reward", handleFestivalReward)
	// secure.POST("/track/event/passDeposit", handleEventPassDeposit)
	// secure.POST("/track/pass/getReward", handlePassGetReward)
	// secure.POST("/track/pass/getAccReward", handlePassGetAccReward)
	// secure.POST("/track/pass/rewardQuest", handlePassRewardQuest)
	// secure.POST("/track/quest/reward", handleQuestReward)
	// secure.POST("/track/quest/getAccReward", handleQuestGetAccReward)
	// secure.POST("/track/day/getClearReward", handleDayMissionGetClearReward)
	// secure.POST("/track/achievement/reward", handleAchievementReward)
	// secure.POST("/track/coupon/redeem", handleCouponRedeem)
	// secure.POST("/track/wanted/reward", handleHuntWantedQuestReward)
}
