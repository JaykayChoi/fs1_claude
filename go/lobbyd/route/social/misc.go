package social

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"fs1/cms"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/social/friend"
	"fs1/lobbyd/subsys/gemini"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world/witem"
	"fs1/serr"
	"net/http"

	"fs1/proto/c2l"
	"fs1/proto/l2c"

	"github.com/gin-gonic/gin"
)

func handleFriendAccept(c *gin.Context) {
	packet := &c2l.FSocialFriendAccept{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := session.Default(c)
	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return
	}

	invitorAccountId := wdb.GetAccountIdByUserId(packet.InvitorUserId)
	if invitorAccountId.IsInvalid() {
		rtutil.JsonSerr(c, serr.CodePlayerNotFound)
		return
	}

	itemDiff := genv.NewItemDiff()
	witem.IncItemGroupToDiff(s, &genv.FItem{
		Row:    cms.FriendRow.AcceptItemNoRow,
		Amount: int(cms.FriendRow.AcceptItemAmount),
	}, itemDiff)
	if cms.FriendRow.AcceptItem2NoRow != nil {
		witem.IncItemGroupToDiff(s, &genv.FItem{
			Row:    cms.FriendRow.AcceptItem2NoRow,
			Amount: int(cms.FriendRow.AcceptItem2Amount),
		}, itemDiff)
	}
	if cms.FriendRow.AcceptItem3NoRow != nil {
		witem.IncItemGroupToDiff(s, &genv.FItem{
			Row:    cms.FriendRow.AcceptItem3NoRow,
			Amount: int(cms.FriendRow.AcceptItem3Amount),
		}, itemDiff)
	}

	if srr := witem.ValidateDiff(c, s, itemDiff); srr != nil {
		rtutil.JsonSerrFull(c, srr)
		return
	}

	srr := friend.Accept(s, packet.InvitorUserId, invitorAccountId)
	if srr != nil {
		rtutil.JsonSerrFull(c, srr)
		return
	}

	if err := wdb.SaveInventory(s.UserId(), itemDiff); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	witem.ApplyToInventory(s, itemDiff)

	out := &l2c.FSocialFriendAccept{
		InvitorUserId: packet.InvitorUserId,
		ItemStatus:    witem.DiffToProtoStatus(s, itemDiff, s.Store().Inven),
	}

	c.JSON(http.StatusOK, out)
}

func handleTranslateChat(c *gin.Context) {
	s := session.Default(c)
	if !s.IsAuthorized() {
		c.AbortWithStatus(http.StatusUnauthorized)
		return
	}

	packet := &c2l.FSocialTranslateChat{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	if len(packet.Message) == 0 {
		rtutil.JsonSerr(c, serr.CodeInvalidParamIgnored)
		return
	}

	if len(packet.Message) > cms.MaxChatTextLimit {
		rtutil.JsonSerr(c, serr.CodeChatMsgMaxLength)
		return
	}

	targetMessage, err := gemini.TranslateChat(packet.Message, packet.TargetLang)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeUnavailable, err)
		return
	}

	// resp
	out := &l2c.FSocialTranslateChat{
		ClientKey:     packet.ClientKey,
		TargetMessage: targetMessage,
		TargetLang:    packet.TargetLang,
	}

	c.JSON(http.StatusOK, out)
}
*/
