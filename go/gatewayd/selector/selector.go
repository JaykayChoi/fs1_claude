package selector

import (
	"encoding/json"
	"errors"
	"fmt"
	"fs1/cms"
	"fs1/common/zapper"
	"fs1/gatewayd/gconf"
	"fs1/gatewayd/s3con"
	"fs1/proto/co"
	"os"
	"sync"
)

// 리다이렉션 정보
type FRedirect struct {
	ReviewVersion FAppVersion
	ReqVersion    FAppVersion
	RecVersion    FAppVersion
}
type FEndpointSelector struct {
	Redirect map[cms.EClientPlatform]*FRedirect
}

var (
	gEndPointSelector *FEndpointSelector
	mu                sync.RWMutex

	gErrNoSuitableVersion     = errors.New("no suitable version found")
	gErrEmptyPatchUrl         = errors.New("no patch url")
	gErrEmptyReviewUrl        = errors.New("no review url")
	gErrEmptyLiveUrl          = errors.New("no live url")
	gErrEmptyChatUrl          = errors.New("no chat url")
	gErrEmptyPreferenceUrl    = errors.New("no preference url")
	gErrNoiOSRedirectInfo     = errors.New("no iOS redirect info")
	gErrNoAndroidRedirectInfo = errors.New("no Android redirect info")
	gErrEmptyDefaultLiveUrl   = errors.New("no default live url. i.e., no available live url.")
)

func RefreshVersion() (*co.FVersionInfo, error) {
	if gconf.VersionCtrl.UseS3 {
		if err := downloadVersionFile(); err != nil {
			return nil, err
		}
	}

	versionInfo, err := loadVersionFile()
	if err != nil {
		return nil, err
	}

	endPointSelector, err := newEndpointSelector(versionInfo)
	if err != nil {
		return nil, err
	}

	mu.Lock()
	defer mu.Unlock()

	gEndPointSelector = endPointSelector

	return versionInfo, err
}

// 패치가능여부, 패치강제여부 반환
func IsUpdateNeededVersion(platform cms.EClientPlatform, version FAppVersion) (bool, bool) {
	mu.RLock()
	defer mu.RUnlock()

	needUpdate := false
	forceUpdate := false

	// The Redirect map is only populated for NA+1..Max (see newEndpointSelector),
	// so an unmapped platform (e.g. NA) yields a nil redirect. Both reads MUST be
	// guarded by ok — dereferencing redirect.RecVersion outside the guard panics.
	redirect, ok := gEndPointSelector.Redirect[platform]
	if ok {
		forceUpdate = version.LessThan(redirect.ReqVersion)
		needUpdate = version.LessThan(redirect.RecVersion)
	}

	return needUpdate, forceUpdate
}

func GetRedirectionType(platform cms.EClientPlatform, version FAppVersion) gconf.RedirectionUrlType {
	mu.RLock()
	defer mu.RUnlock()

	redirect, ok := gEndPointSelector.Redirect[platform]
	if ok && version.IsMatchingVersion(redirect.ReviewVersion) {
		return gconf.Review
	}
	return gconf.Live
}

func downloadVersionFile() error {
	s3Client := s3con.GetS3Connection()
	if s3Client == nil {
		return fmt.Errorf("s3 client is null.")
	}

	data, _, err := s3Client.DownloadJSON(gconf.S3Config.VObjectKey)
	if err != nil {
		return fmt.Errorf("s3 download failed: %v", err)
	}

	if len(data) == 0 {
		return fmt.Errorf("empty version file")
	}

	localPath := gconf.VersionCtrl.LocalFilePath

	// 0644 (owner read/write, group/other read)
	return os.WriteFile(localPath, data, 0644)
}

func loadVersionFile() (*co.FVersionInfo, error) {
	localPath := gconf.VersionCtrl.LocalFilePath

	// 1. 로컬 파일에서 데이터를 읽어옵니다.
	data, err := os.ReadFile(localPath)
	if err != nil {
		return nil, fmt.Errorf("failed to read version file at %s: %w", localPath, err)
	}

	if len(data) == 0 {
		return nil, fmt.Errorf("empty version file content")
	}

	var versionInfo co.FVersionInfo

	// 2. JSON 언마샬링을 수행합니다.
	if err = json.Unmarshal(data, &versionInfo); err != nil {
		return nil, fmt.Errorf("json unmarshall failed: %w", err)
	}

	// 3. 성공 시 파싱된 구조체와 nil 에러를 반환합니다.
	return &versionInfo, nil
}

func newEndpointSelector(versionInfo *co.FVersionInfo) (*FEndpointSelector, error) {
	ret := &FEndpointSelector{
		Redirect: make(map[cms.EClientPlatform]*FRedirect),
	}

	versionConfig := make(map[cms.EClientPlatform]*co.FVersionRedirection)
	for i := cms.ClientPlatformNA + 1; i < cms.ClientPlatformMax; i++ {
		// step 1. version json obj -> version config
		//
		switch i {
		case cms.ClientPlatformIOS:
			versionConfig[i] = &co.FVersionRedirection{
				Review:      versionInfo.Ios.Review,
				Required:    versionInfo.Ios.Required,
				Recommended: versionInfo.Ios.Recommended,
			}
		case cms.ClientPlatformAOS:
			versionConfig[i] = &co.FVersionRedirection{
				Review:      versionInfo.Aos.Review,
				Required:    versionInfo.Aos.Required,
				Recommended: versionInfo.Aos.Recommended,
			}
		default:
			versionConfig[i] = &co.FVersionRedirection{
				Review:      versionInfo.Etc.Review,
				Required:    versionInfo.Etc.Required,
				Recommended: versionInfo.Etc.Recommended,
			}
		}

		// step 2. version config -> redirection
		//
		elem := versionConfig[i]
		redirect := &FRedirect{}

		// review version이 있을 경우
		reviewVersion, err := DecodeAppVersion(elem.Review)
		if err == nil {
			redirect.ReviewVersion = reviewVersion
		} else {
			// A malformed Review string leaves ReviewVersion at the zero value
			// (0.0.0), which IsMatchingVersion would treat as "review build" for a
			// 0.0.0 client. Surface it instead of silently zeroing.
			zapper.Warn("Malformed review version — defaulting to 0.0.0",
				"Platform", i, "Review", elem.Review, "Error", err)
		}
		// required version은 항상 있어야 함
		requiredVersion, err := DecodeAppVersion(elem.Required)
		if err != nil {
			return nil, err
		}
		redirect.ReqVersion = requiredVersion
		// recommended version은 항상 있어야 함
		recommendedVersion, err := DecodeAppVersion(elem.Recommended)
		if err != nil {
			return nil, err
		}
		redirect.RecVersion = recommendedVersion
		ret.Redirect[cms.EClientPlatform(i)] = redirect
	}

	return ret, nil
}
