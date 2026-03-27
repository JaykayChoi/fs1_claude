package whunt

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"database/sql"
	"errors"
	"fs1/cms"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/wdb"
)

// *FHunt: hunt 레코드가 정상이면 값 반환, 정상이 아니면 nil 반환
// error: DB에 레코드가 없을 경우는 nil이고 나머지 DB 작업 실패는 error
func GetHunt(userId cms.FUserId) (*genv.FHunt, error) {
	hunt, err := wdb.GetHunt(userId)
	if err == nil {
		return hunt, nil
	}

	if !errors.Is(err, sql.ErrNoRows) {
		return nil, err
	}

	return nil, nil
}

// 정상 로직일 경우는 생성된 hunt 레코드는 사냥이 종료되더라도 삭제하면 안된다.
func FinishHunt(userId cms.FUserId, myHunt *genv.FHunt, huntState cms.EHuntState) {
	if myHunt.HuntState == huntState {
		return
	}
	myHunt.HuntState = huntState
	myHunt.RemainTimeInSec = 0
	wdb.FinishHunts(userId, myHunt.HuntState)
}

// cheat용으로만 사용한다.
func ClearHunt(userId cms.FUserId) {
	wdb.DeleteHunts(userId)
}
*/
