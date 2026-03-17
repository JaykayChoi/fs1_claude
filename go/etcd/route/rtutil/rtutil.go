package rtutil

import (
	"fs1/proto/co"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

func JsonSerr(c *gin.Context, code serr.ECodeType) {
	err := serr.Get(code)
	sendSerr(c, err)
}

func JsonSerrWithError(c *gin.Context, code serr.ECodeType, cause error) {
	err := serr.New(code, cause)
	sendSerr(c, err)
}

func sendSerr(c *gin.Context, err *serr.FError) {
	out := &co.FError{}
	err.ToProto(&out.Info)
	c.Error(err)
	c.JSON(http.StatusBadRequest, out)
}
