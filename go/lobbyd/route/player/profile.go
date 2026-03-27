package player

/*
import (
	"fs1/cms"
	"fs1/common/zapper"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/social/lookup"
	"fs1/lobbyd/social/ranking"
	"fs1/lobbyd/subsys/notifier"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world/witem"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

func handleChangeProfile(c *gin.Context) {
	packet := &c2l.FChangeProfile{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := session.Default(c)
	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return
	}
	myInven := s.Store().Inven

	chatProfileImageNo := packet.ChatProfileImageNo
	row, ok := cms.ChatProfileImage[chatProfileImageNo]
	if !ok {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}

	// 비용 처리 가능 여부
	_, err := witem.CheckCost(myInven, row.ItemNo, 1)
	if err != nil {
		rtutil.JsonSerr(c, serr.CodeInsufficientItem)
		return
	}

	if err := lookup.SaveChatProfileImageNo(s.UserId(), chatProfileImageNo); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	if err := wdb.ChangeChatProfileImage(s.UserId(), chatProfileImageNo); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	s.Store().UserProfile.ChatProfileImageRow = row

	ranking.UpdateArenaUserChatProfile(s)

	notifier.ChangeProfile(s.UserId(), s.Nickname(), s.ChatProfileImageNo(), s.NumId())

	out := &l2c.FChangeProfile{
		ChatProfileImageNo: chatProfileImageNo,
	}

	rtutil.Log(c, zapper.Int("ChatProfileImageNo", int(chatProfileImageNo)))

	c.JSON(http.StatusOK, out)
}
*/
