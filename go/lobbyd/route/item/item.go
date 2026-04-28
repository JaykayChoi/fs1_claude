package item

import (
	"github.com/gin-gonic/gin"
)

func Route(secure *gin.RouterGroup) {
	secure.POST("/item/status", handleStatus)
}
