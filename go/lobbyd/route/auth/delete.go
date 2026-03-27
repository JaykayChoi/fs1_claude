package auth

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

func handleDeleteAccount(c *gin.Context) {
	s := session.Default(c)

	packet := &c2l.FDeleteAccount{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	// account 삭제시 디비 작업 수행. 추가할 디비 작업이 있으면 DeleteAccount에 넣는다.
	if err := wdb.DeleteAccount(s.AccountId()); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidState, err)
		return
	}

	out := &l2c.FDeleteAccount{}
	c.JSON(http.StatusOK, out)

	// 삭제되는 계정은 재사용 가능성이 없으므로 pool에 넣지 않음
	s.Store().SetShouldNotCache(true)
	// 서버상에서 로그아웃 시킴
	s.LockedLogout(session.LogoutReasonDelete)
}
*/
