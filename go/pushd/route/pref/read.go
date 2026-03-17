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

func handleRead(c *gin.Context) {
	packet := &c2pf.FRead{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := hub.Default(c)

	var preference string
	var epoch int64
	var err error

	if s.Store != nil && len(s.Store.Preference) > 0 {
		preference = s.Store.Preference
		epoch = s.Store.LastModifiedInSec
	} else {
		preference, epoch, err = getPreference(s.UserId())
		if err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeNoAvailablePreference, err)
			return
		}
		if s.Store != nil {
			s.Store.Preference = preference
			s.Store.LastModifiedInSec = epoch
		}
	}

	out := &pf2c.FRead{
		Preference:        preference,
		LastModifiedInSec: epoch,
	}

	c.JSON(http.StatusOK, out)
}

// Retrieves preferences for the given user ID.
// It decides whether to get preferences from S3 or local storage based on configuration.
func getPreference(userId cms.FUserId) (string, int64, error) {
	if gconf.PrefS3Config.Enabled {
		return getPreferenceFromS3(userId)
	}
	return getPreferenceFromLocalStorage(userId)
}

// Retrieves preferences from S3 for the given user ID.
// It returns the content of the preference as a string or an error if something goes wrong.
func getPreferenceFromS3(userId cms.FUserId) (string, int64, error) {
	if gS3ClientEx == nil {
		return "", 0, fmt.Errorf("no available s3 client.")
	}

	key := gS3ClientEx.GenObjectKey(userId.String(), gPreferenceFile)
	bytes, epoch, err := gS3ClientEx.DownloadJSON(key)
	if err != nil {
		return "", 0, err
	}

	return string(bytes), epoch, nil
}

// Retrieves preferences from a file based on the user ID.
// It returns the file content as a string, the file's last modification epoch time, or an error if something goes wrong.
// If the file does not exist, it returns an empty string, zero epoch time, and nil error.
func getPreferenceFromLocalStorage(userId cms.FUserId) (string, int64, error) {
	filePath, err := genObjectFileKey(userId, gPreferenceFile)
	if err != nil {
		return "", 0, err
	}

	// Read the file content
	content, err := os.ReadFile(filePath)
	if err != nil {
		if os.IsNotExist(err) {
			return "", 0, nil
		}
		return "", 0, err
	}

	// Get the file stats to retrieve the modification time
	fileInfo, err := os.Stat(filePath)
	if err != nil {
		return "", 0, err
	}

	// Get the last modification time and convert it to epoch time
	modTime := fileInfo.ModTime()
	epochTime := modTime.Unix()

	return string(content), epochTime, nil
}
