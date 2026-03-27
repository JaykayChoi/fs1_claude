package gm

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"fs1/common/zapper"
	"fs1/lobbyd/gconf"
	"net"
	"net/http"
	"time"

	"github.com/gin-gonic/gin"
	"golang.org/x/sync/errgroup"
)

var (
	gServer  *http.Server
	gGroup   errgroup.Group
	gChReady chan struct{}
)

func Start() {
	gChReady = make(chan struct{}, 1)

	gServer = &http.Server{
		Addr:         gconf.GmServiceConfig.BindAddr,
		Handler:      gmHandler(),
		ReadTimeout:  time.Duration(gconf.GmServiceConfig.ReadTimeout) * time.Second,
		WriteTimeout: time.Duration(gconf.GmServiceConfig.WriteTimeout) * time.Second,
	}

	gGroup.Go(func() error {
		listener, err := net.Listen("tcp", gServer.Addr)
		if err != nil {
			zapper.Fatal("Cannot listen",
				"Service", gconf.GmSvcName, "Address", gServer.Addr, "Error", err)
		}

		zapper.Info("Ready", "Service", gconf.GmSvcName, "Address", gServer.Addr)

		gChReady <- struct{}{}

		// 실제로 요청을 처리하는 서버 실행
		err = gServer.Serve(listener)
		if err != nil {
			zapper.Error("Stopped", "Service", gconf.GmSvcName, "Error", err)
		}

		return err
	})

	<-gChReady
}

func gmHandler() http.Handler {
	gin.SetMode(gin.ReleaseMode)
	e := gin.New()
	e.Use(gin.Recovery())

	e.POST("/blockExceptGm/get", handleGetBlockExceptGm)
	e.POST("/blockExceptGm/clear", handleClearBlockExceptGm)
	e.POST("/account/kickout", handleKickoutAccount)
	e.POST("/user/punishRanking", handlePunishRanking)
	e.POST("/notification/systemGmMsg", handleSystemGmMsg)

	return e
}
*/
