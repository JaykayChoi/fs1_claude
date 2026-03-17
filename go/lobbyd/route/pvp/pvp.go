package pvp

import (
	pvp_arena "fs1/lobbyd/route/pvp/arena"

	"github.com/gin-gonic/gin"
)

func Route(secure *gin.RouterGroup) {
	pvp_arena.Route(secure)
}
