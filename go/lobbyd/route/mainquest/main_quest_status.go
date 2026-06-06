package mainquest

import (
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/world/wmainquest"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

// handleStatus is a READ endpoint: lazy-load FMainQuest -> cache in store -> respond.
//
// If the user has no DB row (brand-new account), genv.NewMainQuest() is returned
// (No=1, Count=0, Rewarded=false) without writing anything to DB.
// The row is created on the first write (progress or reward).
func handleStatus(c *gin.Context) {
	s := session.Default(c)

	mq, err := wmainquest.EnsureMainQuest(s)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	c.JSON(http.StatusOK, &l2c.FMainQuestStatus{
		MainQuestNo: int32(mq.MainQuestNo),
		Count:       mq.Count,
		Rewarded:    mq.Rewarded,
	})
}
