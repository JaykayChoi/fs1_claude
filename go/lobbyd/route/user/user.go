package user

import "github.com/gin-gonic/gin"

func Route(secure *gin.RouterGroup) {
	secure.POST("/user/registerNickname", handleRegisterNickname)
	// 클라 로그인 직후 pushd 세션 등록 (gconf.IsPushdEnabled=true일 때만 실제 RPC). 핸들러는 register_chat.go.
	secure.POST("/user/registerChat", handleRegisterChat)
	// 프롤로그 컷신 시청 완료 (멱등). 핸들러는 prologue.go.
	secure.POST("/user/prologueCompleted", handlePrologueCompleted)
	// 공관 영토 확장 (본문 없음; 서버가 저장된 count로 다음 TileExpansion 행 검증). 핸들러는 expand_tile.go.
	secure.POST("/user/expandTile", handleExpandTile)
	// 프로필 편집 (자기 데이터 = nicknames 행). setImage 는 보유 크루 아이콘(crew_no), setIntro 는
	// 한 줄 자기소개. 로그인 이후라 store 완성 상태 → ValidateStoreComplete 게이트. 핸들러는
	// profile_set_image.go / profile_set_intro.go.
	secure.POST("/profile/setImage", handleProfileSetImage)
	secure.POST("/profile/setIntro", handleProfileSetIntro)
	// FS1: changeProfile/changeNickname 미구현
}
