package track

import (
	"github.com/gin-gonic/gin"
)

func Route(secure *gin.RouterGroup) {
	secure.POST("/track/status", handleStatus)
	secure.POST("/track/mainquest/accept", handleMainQuestAccept)
	secure.POST("/track/mainquest/reward", handleMainQuestReward)
	// FS1: 미복원 japchae 엔드포인트 미구현
}
