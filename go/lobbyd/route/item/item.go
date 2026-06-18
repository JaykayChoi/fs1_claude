package item

import (
	"github.com/gin-gonic/gin"
)

func Route(secure *gin.RouterGroup) {
	secure.POST("/item/status", handleStatus)
	secure.POST("/item/loadCargo", handleLoadCargo)
	secure.POST("/item/unloadCargo", handleUnloadCargo)
	secure.POST("/item/unloadAllCargo", handleUnloadAllCargo)
}
