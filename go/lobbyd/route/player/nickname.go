package player

/*
import (
	"errors"
	"fs1/cms"
	"fs1/common/dbe"
	"fs1/common/zapper"
	"fs1/lobbyd/gconf"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/social/lookup"
	"fs1/lobbyd/social/ranking"
	"fs1/lobbyd/subsys/notifier"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world"
	"fs1/lobbyd/world/witem"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

func handleRegisterNickname(c *gin.Context) {
	packet := &c2l.FRegisterNickname{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}
	// check validation of nickname using regular expression
	nickname := packet.Nickname
	if !world.IsValidName(nickname) {
		rtutil.JsonSerr(c, serr.CodeInvalidNickname)
		return
	}

	if gconf.IsPushdEnabled {
		err := notifier.CheckForbiddenName(nickname)
		if errors.Is(err, notifier.GErrForbiddenName) {
			rtutil.JsonSerr(c, serr.CodeNicknameForbidden)
			return
		}
	}

	s := session.Default(c)

	if len(s.Store().UserProfile.Name) != 0 {
		rtutil.JsonSerr(c, serr.CodeAlreadyHaveNickname)
		return
	}

	chatProfileImageNo := cms.DefaultChatProfileImageRow.No

	err := wdb.RegisterNickname(s.UserId(), nickname, chatProfileImageNo)
	if err != nil {
		if dbe.IsUniqueViolationMySQL(err) {
			rtutil.JsonSerrWithError(c, serr.CodeDuplicateNickname, err)
		} else {
			rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		}
		return
	}

	s.Store().UserProfile.Name = nickname
	s.Store().UserProfile.NameChangeCount = 1

	out := &l2c.FRegisterNickname{
		Nickname:            nickname,
		NicknameChangeCount: int32(s.Store().UserProfile.NameChangeCount),
		ChatProfileImageNo:  chatProfileImageNo,
	}

	c.JSON(http.StatusOK, out)
}

func handleChangeNickname(c *gin.Context) {
	packet := &c2l.FChangeNickname{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}
	// check validation of nickname using regular expression
	nickname := packet.Nickname
	if !world.IsValidName(nickname) {
		rtutil.JsonSerr(c, serr.CodeInvalidNickname)
		return
	}

	if gconf.IsPushdEnabled {
		err := notifier.CheckForbiddenName(nickname)
		if errors.Is(err, notifier.GErrForbiddenName) {
			rtutil.JsonSerr(c, serr.CodeNicknameForbidden)
			return
		}
	}

	s := session.Default(c)

	if s.Store().UserProfile.Name == packet.Nickname {
		rtutil.JsonSerr(c, serr.CodeAlreadyHaveNickname)
		return
	}

	changeCount := s.Store().UserProfile.NameChangeCount + 1

	var itemDiff *genv.FItemDiff

	// not free from 2
	if changeCount > 1 {
		costRow := cms.NicknameChangeMaterialRow
		itemDiff = world.NewConsumedItemDiff(c, s, costRow.ItemNo, int(costRow.ItemAmount))
		if itemDiff == nil {
			return
		}
	} else {
		itemDiff = genv.NewItemDiff() // empty diff
	}

	err := wdb.ChangeNickname(s.UserId(), nickname, changeCount, itemDiff)
	if err != nil {
		if dbe.IsUniqueViolationMySQL(err) {
			rtutil.JsonSerrWithError(c, serr.CodeDuplicateNickname, err)
		} else {
			rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		}
		return
	}

	witem.ApplyToInventory(s, itemDiff)

	s.Store().UserProfile.Name = nickname
	s.Store().UserProfile.NameChangeCount = changeCount

	propagateNicknameChange(s)

	out := &l2c.FChangeNickname{
		Nickname:            nickname,
		NicknameChangeCount: int32(changeCount),
		ItemDiff:            witem.ItemDiffToProtoItems(s, itemDiff),
	}

	c.JSON(http.StatusOK, out)
}

func propagateNicknameChange(s *session.FSession) {
	notifier.ChangeProfile(s.UserId(), s.Nickname(), s.ChatProfileImageNo(), s.NumId())

	myHero := s.Store().Hero
	if !myHero.IsRegisteredRanking() {
		return
	}

	nickname := s.Store().UserProfile.Name
	if err := lookup.SaveNickname(s.UserId(), nickname); err != nil {
		zapper.Warn("Failed to save nickname to redis", "UserId", s.NumUserId(), "Error", err)
	}

	if !s.Store().Hero.IsRegisteredArena() {
		return
	}

	ranking.UpdateArenaUserNickname(s)
}
*/
