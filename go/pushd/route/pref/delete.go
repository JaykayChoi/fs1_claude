package pref

import (
	"fmt"
	"fs1/cms"
	"fs1/proto/c2pf"
	"fs1/proto/pf2c"
	"fs1/pushd/gconf"
	"fs1/pushd/hub"
	"fs1/pushd/route/rtutil"
	"fs1/serr"
	"net/http"
	"os"

	"github.com/gin-gonic/gin"
)

func handleDelete(c *gin.Context) {
	packet := &c2pf.FDelete{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := hub.Default(c)

	if err := deletePreference(s.UserId()); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeNoAvailablePreference, err)
		return
	}

	if s.Store != nil {
		s.Store.Preference = ""
		s.Store.LastModifiedInSec = 0
	}

	out := &pf2c.FDelete{}

	c.JSON(http.StatusOK, out)
}

// Deletes the preference for the given account ID.
// It decides whether to delete from S3 or local storage based on configuration.
func deletePreference(userId cms.FUserId) error {
	if gconf.PrefS3Config.Enabled {
		return deletePreferenceFromS3(userId)
	}
	return deletePreferenceFromLocalStorage(userId)
}

// Deletes the preference from S3 for the given account ID.
// It returns an error if something goes wrong.
func deletePreferenceFromS3(userId cms.FUserId) error {
	if gS3ClientEx == nil {
		return fmt.Errorf("no available s3 client.")
	}

	key := gS3ClientEx.GenObjectKey(userId.String(), gPreferenceFile)
	return gS3ClientEx.DeleteObject(key)
}

// Deletes a file if it exists based on the account ID.
// It returns an error if something goes wrong.
func deletePreferenceFromLocalStorage(userId cms.FUserId) error {
	filePath, err := genObjectFileKey(userId, gPreferenceFile)
	if err != nil {
		return err
	}
	if _, err := os.Stat(filePath); os.IsNotExist(err) {
		return nil
	}
	return os.Remove(filePath)
}
