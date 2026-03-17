package rtutil

import (
	"fs1/common/zapper"
	"sync"

	"github.com/gin-gonic/gin"
)

const ctxLogKey = "log"
const initialLogCapacity = 16

// FApiLog는 []zapper.Field의 포인터 타입
type FApiLog struct {
	fields []zapper.Field
}

var gFieldPool = sync.Pool{
	New: func() interface{} {
		return &FApiLog{
			fields: make([]zapper.Field, 0, initialLogCapacity),
		}
	},
}

// used by logger
func StartApiLog(c *gin.Context) *FApiLog {
	apiLog := gFieldPool.Get().(*FApiLog)
	apiLog.fields = apiLog.fields[:0] // reset slice but keep capacity

	c.Set(ctxLogKey, apiLog)

	return apiLog
}

// used by logger
func EndApiLog(apiLog *FApiLog) {
	gFieldPool.Put(apiLog)
}

// used by API
func GetApiLog(c *gin.Context) *FApiLog {
	return c.MustGet(ctxLogKey).(*FApiLog)
}

// used by API
func Log(c *gin.Context, fields ...zapper.Field) {
	if c == nil {
		return
	}
	apiLog := GetApiLog(c)
	apiLog.Log(fields...)
}

// used by API
func (this *FApiLog) Log(fields ...zapper.Field) {
	this.fields = append(this.fields, fields...)
}

// used by logger
func (this *FApiLog) Fields() []zapper.Field {
	return this.fields
}
