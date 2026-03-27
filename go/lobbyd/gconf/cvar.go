package gconf

import (
	"fmt"
	"fs1/cms"
	"fs1/codegen/schema/util"
	"fs1/common/config"
	"fs1/common/zapper"
	"fs1/proto/co"
	"os"
	"path/filepath"
	"sync/atomic"
	"time"

	"github.com/fsnotify/fsnotify"
	"github.com/iancoleman/strcase"
)

// config variables to change at runtime
type FConfigVar struct {
	AllocServersPerCluster          int             `yaml:"allocServersPerCluster"`
	AllocPlayersPerServer           int             `yaml:"allocPlayersPerServer"`
	AllocServerCcuMinParam          int             `yaml:"allocServerCcuMinParam"`
	AllocServerCcuMultParam         int             `yaml:"allocServerCcuMultParam"`
	MaxDgTrainingCostItemsPerMob    int             `yaml:"maxDgTrainingCostItemsPerMob"`
	ArenaTimeoutMultParam           float64         `yaml:"arenaTimeoutMultParam"`
	ArenaCandidatePoolSizeMultParam float64         `yaml:"arenaCandidatePoolSizeMultParam"`
	ArenaCandidatePoolExpireSec     int             `yaml:"arenaCandidatePoolExpireSec"`
	ArenaOppEarnedScoreRate         float64         `yaml:"arenaOppEarnedScoreRate"`
	PvpGirlAttackMult               []float64       `yaml:"pvpGirlAttackMult"`
	PvpLordAttackMult               []float64       `yaml:"pvpLordAttackMult"`
	PvpMateAttackMult               []float64       `yaml:"pvpMateAttackMult"`
	MateAdvAttackMult               []float64       `yaml:"mateAdvAttackMult"`
	RequestBodyThresholdToLog       int             `yaml:"requestBodyThresholdToLog"`
	ForbiddenShopNos                []int           `yaml:"forbiddenShopNos"`
	RankingRaidTimeoutSec           int             `yaml:"rankingRaidTimeoutSec"`
	ToggleContents                  map[string]bool `yaml:"toggleContents"`
	ClientCacheJsons                map[string]bool `yaml:"clientCacheJsons"`

	// converted fields
	// ForbiddenShopNoArr    []cms.FShopNo         `yaml:"-"`  // FS1: Shop CMS 미구현
	ToggleContentArr      []bool                `yaml:"-"`
	ProtoToggleContents   []co.FToggleContent   `yaml:"-"`
	ProtoClientCacheJsons []co.FClientCacheJson `yaml:"-"`
	PvpAttackMults        co.FPvpAttackMults    `yaml:"-"`
}

var gExposeConfigVar atomic.Pointer[FConfigVar]
var gCvarWatcher *fsnotify.Watcher
var gCvarFilePath string

// cheat variables
var CheatSpawnUnique atomic.Bool
var CheatSpawnRare atomic.Bool
var CheatBypassConsumeCash atomic.Bool
var CheatBypassConsumeAd atomic.Bool
var CheatBypassDgAntLock atomic.Bool
var CheatBypassDgAntInvestPack atomic.Bool
var CheatBypassTicketWaitTime atomic.Bool
var CheatBypassDgEventLock atomic.Bool
var CheatBypassOAuth atomic.Bool
var CheatBypassEmailCodeSend atomic.Bool
var CheatBypassArenaRestriction atomic.Bool
var CheatBypassMonthlySchedule atomic.Bool

func Var() *FConfigVar {
	return gExposeConfigVar.Load()
}

// be careful, only for testing
func SetVar(v *FConfigVar) {
	gExposeConfigVar.Store(v)
}

func IsToggleContentOn(content cms.EToggleContent) bool {
	return Var().ToggleContentArr[content]
}

func ToProtoToggleContents() []co.FToggleContent {
	return Var().ProtoToggleContents
}

func ToProtoClientCacheJsons() []co.FClientCacheJson {
	return Var().ProtoClientCacheJsons
}

// StopCvarWatcher stops the cvar file watcher
func StopCvarWatcher() {
	if gCvarWatcher != nil {
		gCvarWatcher.Close()
		gCvarWatcher = nil
	}
}

// FS1: Shop CMS 미구현 - 차후 복원
// func IsShopForbidden(shopNo cms.FShopNo) bool {
// 	return slices.Index(Var().ForbiddenShopNoArr, shopNo) != -1
// }

func loadCvar() error {
	if err := initCvarFilePath(); err != nil {
		return err
	}

	if err := loadCvarFile(); err != nil {
		return err
	}

	// 파일 와처 시작
	if err := startCvarFileWatcher(); err != nil {
		zapper.Warn("Failed to start cvar file watcher", "Error", err)
		// 와처 시작 실패는 치명적이지 않으므로 계속 진행
	}

	return nil
}

func initCvarFilePath() error {
	const key = "cvar.file"
	if !config.IsSet(key) {
		return fmt.Errorf("%s is not set", key)
	}
	filename := config.GetString(key)

	// 절대경로로 고정 (작업 디렉터리 이슈 방지)
	abs, err := filepath.Abs(filepath.Join("config", filename))
	if err != nil {
		return err
	}
	gCvarFilePath = abs
	return nil
}

func loadCvarFile() error {
	var cvar *FConfigVar

	if err := util.LoadYaml(gCvarFilePath, &cvar); err != nil {
		return fmt.Errorf("failed to load cvar file %s: %w", gCvarFilePath, err)
	}

	if err := postLoadCvarFile(cvar); err != nil {
		return fmt.Errorf("failed to post-process cvar file %s: %w", gCvarFilePath, err)
	}

	zapper.Info("Loaded cvar file",
		"File", gCvarFilePath,
		"AllocServersPerCluster", cvar.AllocServersPerCluster,
		"AllocPlayersPerServer", cvar.AllocPlayersPerServer,
		"AllocServerCcuMinParam", cvar.AllocServerCcuMinParam,
		"AllocServerCcuMultParam", cvar.AllocServerCcuMultParam,
		"MaxDgTrainingCostItemsPerMob", cvar.MaxDgTrainingCostItemsPerMob,
		"ArenaTimeoutMultParam", cvar.ArenaTimeoutMultParam,
		"ArenaCandidatePoolSizeMultParam", cvar.ArenaCandidatePoolSizeMultParam,
		"ArenaCandidatePoolExpireSec", cvar.ArenaCandidatePoolExpireSec,
		"ArenaOppEarnedScoreRate", cvar.ArenaOppEarnedScoreRate,
		"PvpGirlAttackMult", cvar.PvpGirlAttackMult,
		"PvpLordAttackMult", cvar.PvpLordAttackMult,
		"PvpMateAttackMult", cvar.PvpMateAttackMult,
		"MateAdvAttackMult", cvar.MateAdvAttackMult,
		"RequestBodyThresholdToLog", cvar.RequestBodyThresholdToLog,
		"ForbiddenShopNos", cvar.ForbiddenShopNos,
		"ToggleContents", cvar.ToggleContents,
		"ClientCacheJsons", cvar.ClientCacheJsons,
	)

	gExposeConfigVar.Store(cvar)

	return nil
}

func postLoadCvarFile(cvar *FConfigVar) error {
	// forbidden shop no
	// FS1: Shop CMS 미구현 - 차후 복원
	// cvar.ForbiddenShopNoArr = container.TransformSlice(cvar.ForbiddenShopNos,
	// 	func(num int) cms.FShopNo {
	// 		return cms.FShopNo(num)
	// 	})

	// toggle contents
	cvar.ToggleContentArr = make([]bool, cms.ToggleContentMax)
	cvar.ProtoToggleContents = make([]co.FToggleContent, cms.ToggleContentMax)
	for content := range cms.ToggleContentMax {
		key := strcase.ToLowerCamel(content.String())
		enabled, ok := cvar.ToggleContents[key]
		if !ok {
			return fmt.Errorf("toggleContents.%s is not set in cvar file", key)
		}

		cvar.ToggleContentArr[content] = enabled

		cvar.ProtoToggleContents[content] = co.FToggleContent{
			Content: content,
			Enabled: enabled,
		}
	}

	// client cache jsons
	cvar.ProtoClientCacheJsons = make([]co.FClientCacheJson, cms.ClientCacheJsonMax)
	for name := range cms.ClientCacheJsonMax {
		key := strcase.ToLowerCamel(name.String())
		enabled, ok := cvar.ClientCacheJsons[key]
		if !ok {
			return fmt.Errorf("clientCacheJsons.%s is not set in cvar file", key)
		}

		entry := co.FClientCacheJson{Name: name}
		if enabled {
			// FS1: LoadClientCacheJson CMS 미구현 - 차후 복원
			// jsonStr, err := cms.LoadClientCacheJson(name)
			// if err != nil {
			// 	return fmt.Errorf("failed to load client cache json %v: %w", name, err)
			// }
			// entry.JsonStr = jsonStr
			// zapper.Debug("Client cache json enabled", "Name", name, "Size", len(entry.JsonStr))
		}
		cvar.ProtoClientCacheJsons[name] = entry
	}

	// pvp damage mult
	cvar.PvpAttackMults.Girl = cvar.PvpGirlAttackMult
	cvar.PvpAttackMults.Lord = cvar.PvpLordAttackMult
	cvar.PvpAttackMults.Mate = cvar.PvpMateAttackMult

	return nil
}

func startCvarFileWatcher() error {
	watcher, err := fsnotify.NewWatcher()
	if err != nil {
		return fmt.Errorf("failed to create file watcher: %w", err)
	}
	gCvarWatcher = watcher

	dir := filepath.Dir(gCvarFilePath)

	// 파일이 아니라 "디렉터리"를 watch
	if err := watcher.Add(dir); err != nil {
		return fmt.Errorf("failed to add cvar dir to watcher: %w", err)
	}

	go func() {
		defer watcher.Close()
		debounce := time.NewTimer(time.Hour)
		if !debounce.Stop() {
			<-debounce.C
		}

		reload := func() {
			// 파일이 실제로 존재하는지 확인 (atomic replace 직후엔 잠깐 없을 수 있음)
			for i := 0; i < 25; i++ { // 최대 ~2.5초 대기
				if _, err := os.Stat(gCvarFilePath); err == nil {
					if err := loadCvarFile(); err != nil {
						zapper.Error("Failed to reload cvar file", "Error", err)
					}
					return
				}
				time.Sleep(100 * time.Millisecond)
			}
			zapper.Warn("Cvar file not found after change events", "File", gCvarFilePath)
		}

		for {
			select {
			case event, ok := <-watcher.Events:
				if !ok {
					zapper.Debug("File watcher closed")
					return
				}

				// 우리가 원하는 파일에 대한 이벤트만 필터
				if filepath.Clean(event.Name) != gCvarFilePath {
					continue
				}

				// Linux에서 흔한 교체/권한변경 패턴까지 모두 포착
				if event.Has(fsnotify.Write) ||
					event.Has(fsnotify.Create) ||
					event.Has(fsnotify.Rename) ||
					event.Has(fsnotify.Remove) ||
					event.Has(fsnotify.Chmod) {

					zapper.Info("Cvar change detected, scheduling reload", "Event", event)

					// 짧게 디바운스 (여러 이벤트 연속 발생 대비)
					if !debounce.Stop() {
						select {
						case <-debounce.C:
						default:
						}
					}
					debounce.Reset(200 * time.Millisecond)

					go func() {
						<-debounce.C
						reload()
					}()
				}

			case err, ok := <-watcher.Errors:
				if !ok {
					return
				}
				zapper.Error("File watcher error", "Error", err)
			}
		}
	}()

	return nil
}
