package mainquest

import "github.com/gin-gonic/gin"

// Route registers the mainquest API endpoints on the secure group.
//
// /mainquest/status — READ: lazy-load quest state, return current progress.
// /mainquest/reward — WRITE: claim reward for the current completed quest.
//
// The track subsystem (route/track) remains commented out; this package is a
// standalone vertical slice covering only the main_quests table.
func Route(secure *gin.RouterGroup) {
	secure.POST("/mainquest/status", handleStatus)
	secure.POST("/mainquest/reward", handleReward)
}
