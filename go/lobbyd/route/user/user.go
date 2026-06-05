package user

import "github.com/gin-gonic/gin"

func Route(secure *gin.RouterGroup) {
	secure.POST("/user/registerNickname", handleRegisterNickname)
	// 클라 로그인 직후 pushd 세션 등록 (gconf.IsPushdEnabled=true일 때만 실제 RPC). 핸들러는 register_chat.go.
	secure.POST("/user/registerChat", handleRegisterChat)
	// 프롤로그 컷신 시청 완료 (멱등). 핸들러는 prologue.go.
	secure.POST("/user/prologueCompleted", handlePrologueCompleted)
	// FS1: 나머지 플레이어 라우트는 의존 모듈 미구현으로 주석 유지
	/*
		secure.POST("/user/changeProfile", handleChangeProfile)
		secure.POST("/user/changeNickname", handleChangeNickname)
		secure.POST("/user/getServersForComeback", handleGetServersForComeback)
		secure.POST("/user/confirmServerForComeback", handleConfirmServerForComeback)
	*/
}
