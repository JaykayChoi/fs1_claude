package pref

import (
	"errors"
	"fmt"
	"fs1/cms"
	aws_s3 "fs1/common/aws/s3"
	"fs1/pushd/gconf"
	"fs1/pushd/hub"
	"net/http"
	"path/filepath"
	"time"

	"github.com/gin-gonic/gin"
)

var (
	gS3ClientEx      *aws_s3.FS3ClientEx
	gErrUnauthorized = errors.New("unauthorized")
	gPreferenceFile  = "preference.json"
	gStartTime       time.Time
)

func RoutePref(engine *gin.Engine) {
	gStartTime = time.Now()

	engine.GET("/health", handleHealth)

	// chat service
	prefGroup := engine.Group("/preference", AuthRequired)
	{
		prefGroup.POST("/read", handleRead)
		prefGroup.POST("/write", handleWrite)
		prefGroup.POST("/delete", handleDelete)
	}

	if gconf.PrefS3Config.Enabled {
		gS3ClientEx = aws_s3.CreateS3Client(gconf.PrefS3Config.Profile, gconf.PrefS3Config.BucketName)
	}
}

func handleHealth(c *gin.Context) {
	c.JSON(http.StatusOK, gin.H{
		"UpTime":             fmt.Sprintf("%v", time.Since(gStartTime)),
		"ConcurrentUsers":    hub.UserCnt(),
		"ConcurrentChannels": hub.ChannelCnt(),
		"Service Name":       "Preference",
	})
}

func AuthRequired(c *gin.Context) {
	session := hub.Default(c)

	if session == nil {
		c.Error(fmt.Errorf("invalid session"))
		c.AbortWithStatus(http.StatusUnauthorized)
		return
	}

	c.Next()
}

func genObjectFileKey(userId cms.FUserId, file string) (string, error) {
	cwd, err := filepath.Abs(".")
	if err != nil {
		return "", err
	}

	filePath := filepath.Join(cwd, gconf.PrefS3Config.LocalStorage, gconf.PrefS3Config.BucketName, userId.String(), file)
	return filePath, nil
}
