package pref

import (
	"fmt"
	"fs1/cms"
	"fs1/lobbyd/route/rtutil"
	"fs1/proto/c2pf"
	"fs1/proto/pf2c"
	"fs1/pushd/gconf"
	"fs1/pushd/hub"
	"fs1/serr"
	"net/http"
	"os"
	"path/filepath"

	"github.com/gin-gonic/gin"
)

func handleWrite(c *gin.Context) {
	packet := &c2pf.FWrite{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := hub.Default(c)

	preference := packet.Preference
	preferenceLen := len(preference)
	if preferenceLen == 0 || preferenceLen > int(cms.PlayerPreferenceMaxLen) {
		err := fmt.Errorf("preference string length is out of bound.")
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	epoch, err := putPreference(s.UserId(), preference)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodePreferenceUploadFailed, err)
		return
	}

	if s.Store != nil {
		s.Store.Preference = preference
		s.Store.LastModifiedInSec = epoch
	}

	out := &pf2c.FWrite{
		LastModifiedInSec: epoch,
	}
	c.JSON(http.StatusOK, out)
}

// Saves the preferences for the given user ID.
// It decides whether to save to S3 or local storage based on configuration.
func putPreference(userId cms.FUserId, preference string) (int64, error) {
	if gconf.PrefS3Config.Enabled {
		return putPreferenceToS3(userId, preference)
	}
	return putPreferenceToLocalStorage(userId, preference)
}

// putPreferenceToS3 uploads the preferences to S3 for the given user ID.
// It returns an error if something goes wrong.
func putPreferenceToS3(userId cms.FUserId, preference string) (int64, error) {
	if gS3ClientEx == nil {
		return 0, fmt.Errorf("no available s3 client.")
	}

	key := gS3ClientEx.GenObjectKey(userId.String(), gPreferenceFile)
	return gS3ClientEx.UploadJSON(key, []byte(preference))
}

// Writes preferences to a file for a given user ID.
// It returns an error if something goes wrong.
func putPreferenceToLocalStorage(userId cms.FUserId, preferences string) (int64, error) {
	filePath, err := genObjectFileKey(userId, gPreferenceFile)
	if err != nil {
		return 0, err
	}

	/* Create the necessary directories
	0: 특수 권한 (SUID, SGID, Sticky bit)을 설정하지 않음을 나타냅니다.
	7: 소유자(Owner)에게 읽기(4), 쓰기(2), 실행(1) 권한을 모두 부여합니다.
	5: 그룹(Group)에게 읽기(4)와 실행(1) 권한을 부여합니다.
	5: 기타 사용자(Other)에게 읽기(4)와 실행(1) 권한을 부여합니다.
	*/
	dir := filepath.Dir(filePath)
	err = os.MkdirAll(dir, 0755) // Use 0755 or another mode depending on your needs
	if err != nil {
		return 0, err
	}

	/*
		Write preferences to the file
		0: 특수 권한 (SUID, SGID, Sticky bit)이 설정되지 않음을 나타냅니다.
		6: 소유자(Owner)에게 읽기(4)와 쓰기(2) 권한을 부여합니다.
		4: 그룹(Group)에게 읽기(4) 권한만을 부여합니다.
		4: 기타 사용자(Other)에게 읽기(4) 권한만을 부여합니다.
	*/
	err = os.WriteFile(filePath, []byte(preferences), 0644)
	if err != nil {
		return 0, err
	}

	// Retrieve file information
	fileInfo, err := os.Stat(filePath)
	if err != nil {
		return 0, fmt.Errorf("failed to get file info: %w", err)
	}

	// Get the last modification time and convert it to epoch time
	modTime := fileInfo.ModTime()
	epochTime := modTime.Unix()

	return epochTime, nil
}
