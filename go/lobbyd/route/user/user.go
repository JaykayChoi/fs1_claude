package user

import "github.com/gin-gonic/gin"

func Route(secure *gin.RouterGroup) {
	secure.POST("/user/registerNickname", handleRegisterNickname)
	// FS1: 나머지 플레이어 라우트는 의존 모듈 미구현으로 주석 유지
	/*
		secure.POST("/user/registerChat", handleRegisterChat)
		secure.POST("/user/changeProfile", handleChangeProfile)
		secure.POST("/user/changeNickname", handleChangeNickname)
		secure.POST("/user/getServersForComeback", handleGetServersForComeback)
		secure.POST("/user/confirmServerForComeback", handleConfirmServerForComeback)
	*/
}
