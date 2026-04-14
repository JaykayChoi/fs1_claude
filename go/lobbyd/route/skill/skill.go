package skill

/*
import (
	"database/sql"
	"errors"
	"fmt"
	"fs1/cms"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world/wunlock"
	"fs1/serr"

	"github.com/gin-gonic/gin"
)

func Route(secure *gin.RouterGroup) {
	secure.POST("/skill/enchant", handleEnchantSkill)
	secure.POST("/skill/enchantMaxLv", handleEnchantMaxLvSkill)
	secure.POST("/skill/rewards", handleSkillRewards)
	secure.POST("/skill/setPreset", handleSetPreset)
	secure.POST("/skill/setPresetName", handleSetPresetName)
	secure.POST("/skill/unsetPresetName", handleUnsetPresetName)
}

func GetOrCreateSkillPresets(userId cms.FUserId) (*genv.FSkillPresets, error) {
	skills, err := wdb.GetSkills(userId)
	if err == nil {
		return skills, nil
	}

	if !errors.Is(err, sql.ErrNoRows) {
		return nil, err
	}

	// Skills 테이블은 레코드의 수가 가변이므로 빈 DB 테이블을 미리 만들지 않고 값을 저장할 때 upsert로 생성 또는 갱신한다.

	mySkillPresets := genv.NewSkillPresets()
	return mySkillPresets, nil
}

func validateSkillPresetInProgress(c *gin.Context) *session.FSession {
	s := session.Default(c)

	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return nil
	}

	mySkillPresets := s.Store().User.SkillPresets
	if mySkillPresets == nil {
		rtutil.JsonSerr(c, serr.CodeInvalidState)
		return nil
	}

	if !wunlock.IsSkillUnlocked(s.Store()) {
		rtutil.JsonSerr(c, serr.CodeUnlockFirst)
		return nil
	}

	return s
}

func isValidSkillItem(myInven *genv.FInven, id cms.FItemId) (*genv.FStackItem, *cms.FSkillItemRow, error) {
	item := myInven.MapByItemId[id]
	if item == nil {
		return nil, nil, fmt.Errorf("no item found in inventory with id: %d", id)
	}
	stackItem := item.ToStackItem()
	if stackItem == nil {
		return nil, nil, fmt.Errorf("non-stackable item with id: %d", id)
	}
	skillItemRow := stackItem.GetRow().SkillItemNoRow
	if skillItemRow == nil {
		return nil, nil, fmt.Errorf("no skill item with id: %d", id)
	}

	return stackItem, skillItemRow, nil
}
*/
