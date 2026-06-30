// Package cvar is the SHARED runtime-config-variable subsystem (the "cvar" hot-reload
// mechanism), loaded by BOTH lobbyd and realmd (decision #3a). It owns the
// FConfigVar struct, the YAML loader, the fsnotify hot-reload watcher, and the
// atomic-pointer accessor — extracted out of lobbyd so realmd does NOT have to reach
// into a lobbyd-internal package to read the same cvars.
//
// It is a shared module (alongside cms / proto / serr): it depends only on cms,
// proto/co, common/*, and codegen/schema/util — never on lobbyd or realmd, so either
// binary may import it without inverting any layer. lobbyd, realmd, and genv all import
// fs1/cvar DIRECTLY — lobbyd/gconf does NOT re-export it; gconf only calls cvar.Load()
// from InitAfterCms (after cms.Init). There is no re-export shim.
//
// Load reads the file named by the shared config key "cvar.file" and MUST run AFTER
// cms.Init (postLoadCvarFile validates ClientCacheJsons against cms enums).
package cvar

import (
	"fmt"
	"fs1/cms"
	"fs1/codegen/schema/util"
	"fs1/common/config"
	"fs1/common/zapper"
	"fs1/proto/co"
	"os"
	"path/filepath"
	"strings"
	"sync/atomic"
	"time"

	"github.com/fsnotify/fsnotify"
	"github.com/iancoleman/strcase"
)

// FConfigVar holds the runtime-tunable config variables (hot-reloaded from the cvar
// YAML file). Shared by lobbyd and realmd; each reads the fields it needs.
type FConfigVar struct {
	AllocServersPerCluster    int             `yaml:"allocServersPerCluster"`
	AllocUsersPerServer       int             `yaml:"allocPlayersPerServer"`
	AllocServerCcuMinParam    int             `yaml:"allocServerCcuMinParam"`
	AllocServerCcuMultParam   int             `yaml:"allocServerCcuMultParam"`
	RequestBodyThresholdToLog int             `yaml:"requestBodyThresholdToLog"`
	ClientCacheJsons          map[string]bool `yaml:"clientCacheJsons"`

	// 교역 시세(%) 도메인 튜닝. cvar 핫리로드로 런타임 조정 가능. 공유(발전도/동접) + schedule(주기 task,
	// phase 2 mean reversion) + impact(매수/매도 인라인, phase 4)를 한 우산 아래 둔다. schedule.cron 변경만
	// realmd 재시작 필요(잡 등록 시 1회만 읽음); 나머지 필드는 핫리로드.
	TradePricePercent FTradePricePercentCvar `yaml:"tradePricePercent"`

	// town(상업 발전/투자) 도메인 튜닝 — tradePricePercent 와 별개의 top-level 섹션. 현재는
	// PortLevel exp 시간 감소(decay) 스케줄(전용 cron)만; decay 는 10분 시세 스케줄과 무관한 독립 cron.
	Town FTownCvar `yaml:"town"`

	// converted fields
	ProtoClientCacheJsons []co.FClientCacheJson `yaml:"-"`
}

// FTradePricePercentCvar — 교역 시세(%) 도메인의 전역 튜닝 상수 우산. 세 부분:
//   - 공유(발전도 stability / 동접 ccuFactor): schedule task 와 impact 가 함께 사용.
//   - Schedule: 주기적으로 시세를 100(기준)으로 당기는 스케줄 잡(현재 task=mean reversion).
//   - Impact: 매수/매도 시 거래량을 시세에 즉시 반영(인라인; 스케줄 아님).
//
// 선택된 설계(mean reversion): 안정도=선형+시너지 / 동접 배수=기울기+클램프 / 당기는 방식=확률 편향.
// 항구별 입력은 여기 cvar가 아니라 CMS/런타임 상태에 있다:
// 시세 밴드=Goods.Upper/LowerLimitPricePercent, TradePower=Port.TradePower, 상업 레벨=런타임 Redis(phase 5).
// localbackend 미러: FS1 `LocalTradePricePercentCvar.cs`(라이브 리로드 없는 const) — SERVER-PARITY (INTENTIONAL DIVERGENCE).
type FTradePricePercentCvar struct {
	// 공유: 발전도(stability)/동접(ccuFactor). schedule task + impact 둘 다 사용.
	CommerceWeight   int `yaml:"commerceWeight"`   // 안정도: 상업레벨 비중(tradePowerWeight와 비율)
	TradePowerWeight int `yaml:"tradePowerWeight"` // 안정도: TradePower 비중
	SynLinWeight     int `yaml:"synLinWeight"`     // 안정도: 선형항 비중(synSynWeight와 합으로 정규화)
	SynSynWeight     int `yaml:"synSynWeight"`     // 안정도: 시너지(곱)항 비중
	CcuBase          int `yaml:"ccuBase"`          // 동접 배수 기준 인원(이 값이면 ×1.0; 반드시 >=1 — ComputeCcuFactor의 분모/기준 차감값)
	CcuSlopeBp       int `yaml:"ccuSlopeBp"`       // 동접 민감도(bp; 10000=기준대비 변화율 1:1)
	CcuMinFactorBp   int `yaml:"ccuMinFactorBp"`   // 동접 배수 하한(bp; 5000=×0.5)
	CcuMaxFactorBp   int `yaml:"ccuMaxFactorBp"`   // 동접 배수 상한(bp; 20000=×2.0)

	Schedule FTradePriceScheduleCvar `yaml:"schedule"` // 주기 스케줄 잡(트리거 1개 + 하위 task)
	Impact   FTradeImpactCvar        `yaml:"impact"`   // 매수/매도 인라인 거래량 반영(스케줄 아님)
}

// FTownCvar — town(상업 발전 + 투자) 도메인 cvar 튜닝 우산. invest 액션의 밸런스 스칼라
// (골드→point 환산·exp divisor·누적 상한)는 CMS Const 에 있고, cvar 에는 PortLevel exp 시간 감소(decay)
// 스케줄만 둔다. tradePricePercent 와 별개의 top-level 섹션 — decay 는 10분 시세 스케줄과 무관한 독립
// cron 이라 시세 도메인이 아닌 town 도메인에 속한다. localbackend 미러: FS1 `LocalInvestCvar`.
type FTownCvar struct {
	PortLevelExpDecay FPortLevelExpDecayCvar `yaml:"portLevelExpDecay"`
}

// FPortLevelExpDecayCvar — 항구 상업 레벨(PortLevel) exp 의 시간 감소(decay) 전용 스케줄 잡(phase 6) 튜닝.
// schedule(10분 mean reversion) 과 별개의 cron 으로 도는 별도 realmd 잡: 발화마다 모든 비정착 항구의
// commerce exp 를 permille 비율로 깎고 레벨을 재계산한다(레벨 하락 가능). 감소된 exp 는 phase-2 시세
// 회복속도(stability)를 낮춘다. invest(상업 투자)로 오른 exp 를 시간이 다시 깎는 수명주기의 감소 측.
// catch-up: realmd 다운타임에 누락된 fire 만큼 따라잡는다(phase 2 mean reversion 과 동일 패턴).
// localbackend 는 cron 이 없어 wall-clock catch-up 으로 같은 간격(IntervalSec)을 적용한다.
// localbackend 미러: FS1 `LocalInvestCvar.PortLevelExpDecay`(permille) + 코드 상수 IntervalSec.
type FPortLevelExpDecayCvar struct {
	Cron     string `yaml:"cron"`     // 전용 wake-up cron(5필드, 예 "0 0,8,16 * * *" = 8h·하루 3회). realmd 전용; 변경은 재시작 후 적용(잡 등록 시 1회만 읽음).
	Permille int    `yaml:"permille"` // 발화당 exp 감소율(permille; 1=0.001). exp -= ceil(exp × permille / 1000)
}

// FTradePriceScheduleCvar — 10분 주기 스케줄 잡의 공용 트리거 + 하위 task 튜닝. 미래 task 는
// MeanReversion 형제로 추가(각자 stamp/주기로 every-Nth-fire 가능).
//
// 한 fire 의 task 수행 순서 = 선언 순서: TradeEvent(이벤트 발생/삭제) 먼저, 그다음 MeanReversion(시세 갱신).
// TradeEvent 는 발생/삭제만 결정하고 시세는 MeanReversion 이 정한다(이벤트 중이면 이벤트 밴드 내 랜덤).
type FTradePriceScheduleCvar struct {
	Cron          string             `yaml:"cron"`          // 공용 wake-up cron(5필드). realmd 전용; 이 값 변경은 realmd 재시작 후 적용(잡 등록 시 1회만 읽음).
	TradeEvent    FTradeEventCvar    `yaml:"tradeEvent"`    // task: 교역 이벤트 발생/유지 주사위(폭등/폭락/품귀/과잉). MeanReversion 보다 먼저, catch-up 없이 fire 당 1회.
	MeanReversion FMeanReversionCvar `yaml:"meanReversion"` // task: 시세 100 평균회귀
}

// FTradeEventCvar — 교역 이벤트(phase 5) task 고유 튜닝. 매 fire 마다 (port,goods) 마다 발생 주사위를
// 굴려(occurProbBp) 당첨되면 4종(폭등 Soar/폭락 Slump/품귀 Shortage/과잉 Glut) 중 1/4 균등으로 발생,
// 이미 이벤트가 있는 키는 유지 주사위(retainProbBp)만 굴린다. 이벤트 발생/삭제만 여기서 결정하고 시세는
// MeanReversion 이 각 이벤트 밴드[Lower,Upper] 내 랜덤으로 정한다. 확률은 bp(1/10000): 10=0.1%, 8000=80%.
// localbackend 미러: FS1 `LocalTradePricePercentCvar.Schedule.TradeEvent`.
type FTradeEventCvar struct {
	OccurProbBp  int                 `yaml:"occurProbBp"`  // (port,goods) 당 이벤트 발생 확률(bp; 10=0.1%)
	RetainProbBp int                 `yaml:"retainProbBp"` // 이미 발생한 이벤트가 이번 fire 에 유지될 확률(bp; 8000=80%)
	Soar         FTradeEventBandCvar `yaml:"soar"`         // 폭등 시세 밴드(예 130~200)
	Slump        FTradeEventBandCvar `yaml:"slump"`        // 폭락 시세 밴드(예 50~80)
	Shortage     FTradeShortageCvar  `yaml:"shortage"`     // 품귀 시세 밴드 + 시장 판매 상품 구매가능수량 축소 배수
	Glut         FTradeGlutCvar      `yaml:"glut"`         // 과잉 시세 밴드 + 비시장 매도 impact 과적용 배수 + 구매가능수량 증가 배수
}

// FTradeEventBandCvar — 이벤트 활성 시 시세가 머무는 밴드[Lower,Upper]. MeanReversion 이 이 밴드 내 랜덤으로
// 매 틱 시세를 재설정한다(평균회귀 대신). 시세 효과만 있는 이벤트(폭등/폭락)용.
type FTradeEventBandCvar struct {
	Lower int `yaml:"lower"`
	Upper int `yaml:"upper"`
}

// FTradeShortageCvar — 품귀(Shortage) 이벤트. 시세 밴드 + 시장 판매 중인 상품(in-market)의 구매가능수량
// (buyableCount) 축소 배수. BuyableMultBp 는 항구 재입고 stock 에 곱하는 bp 배수(3000=×0.3): 이벤트는 매 요청
// 라이브 오버레이로 stock 상한에만 곱하고 bought 윈도우(30분)는 건드리지 않는다 — 이벤트가 10분마다 바뀌어도
// 윈도우 경계와 커플링되지 않는다. 비시장 매도 impact 는 건너뛰므로(시세 변화 없음) impact 배수는 없다.
// 0 또는 미설정이면 무시(×1.0)되어 사고로 항구가 잠기지 않는다(applyEventBuyableMod 의 fail-safe).
type FTradeShortageCvar struct {
	Lower         int `yaml:"lower"`
	Upper         int `yaml:"upper"`
	BuyableMultBp int `yaml:"buyableMultBp"` // 품귀 시 in-market stock 배수(bp; 3000=×0.3)
}

// FTradeGlutCvar — 과잉(Glut) 이벤트. 시세 밴드 + 비시장 상품 매도 시 trade impact 를 과하게 적용하는 배수 +
// 시장 판매 중인 상품(in-market)의 구매가능수량(buyableCount) 증가 배수.
// ImpactMultBp 는 phase-4 impact mag 에 곱하는 bp 배수(20000=×2.0; 비시장 매도 한정).
// BuyableMultBp 는 재입고 stock 에 곱하는 bp 배수(20000=×2.0; 시장 판매 상품 구매가능수량 증가). Shortage 와
// 동일한 라이브 오버레이 방식 — stock 상한에만 곱하고 bought 윈도우는 건드리지 않는다.
type FTradeGlutCvar struct {
	Lower         int `yaml:"lower"`
	Upper         int `yaml:"upper"`
	ImpactMultBp  int `yaml:"impactMultBp"`  // 과잉+비시장 매도 시 impact mag 배수(bp; 20000=×2.0)
	BuyableMultBp int `yaml:"buyableMultBp"` // 과잉 시 in-market stock 배수(bp; 20000=×2.0)
}

// FMeanReversionCvar — mean reversion task 고유 튜닝. 값은 schedule.cron 캐이던스에 맞춰 스케일됨
// (default_cvar.yml 헤더의 캐이던스 스케일 주석 참고). localbackend 미러는 LocalTradePricePercentCvar.Schedule.MeanReversion.
type FMeanReversionCvar struct {
	StepSize      int `yaml:"stepSize"`      // 한 틱 랜덤 충격(이동) 기본 크기 S
	ProbBase      int `yaml:"probBase"`      // 확률편향: 100쪽 기본 확률(%)
	ProbDistDiv   int `yaml:"probDistDiv"`   // 확률편향: |편차| 나눔값(상한 포화 방지)
	ProbPortBonus int `yaml:"probPortBonus"` // 확률편향: 안정도·동접 확률 보너스 최대(%p)
	ProbPCap      int `yaml:"probPCap"`      // 확률편향: 100쪽 확률 상한(%)
	ProbStepAsym  int `yaml:"probStepAsym"`  // 확률편향: 이동량 비대칭 기준(bp)
	ProbAsymCapBp int `yaml:"probAsymCapBp"` // 확률편향: 이동량 비대칭 상한(bp; away 음수 방지)
}

// FTradeImpactCvar — 한 거래(매수/매도)가 그 (항구,교역품) 시세를 거래량에 비례해 즉시 움직이는
// 폭(trade impact, phase 4)의 전역 튜닝 상수. 매수는 시세를 올리고 매도는 내리며, 거래 커밋 시점에
// lobbyd buy/sell 핸들러(+ localbackend 트윈)에서 인라인으로 적용된다(스케줄 잡 아님).
//
// 발전도(stability)·동접(ccuFactor) 계산은 phase-2 `tradePricePercent` cvar의 상수(commerceWeight/
// tradePowerWeight/synLinWeight/synSynWeight, ccuBase/ccuSlopeBp/ccuMin/MaxFactorBp)를 그대로 재사용한다.
// 여기에는 impact 고유 상수만 둔다. 항구별 입력은 CMS/런타임:
// basePrice=Goods.BasePrice, 시세 밴드=Goods.Upper/LowerLimitPricePercent, TradePower=Port.TradePower,
// 상업 레벨=런타임 Redis. 선택된 설계: 발전도완화=가중(weight) / 본식=거래대금(notional) /
// 거래량 곡선=로그(log) / 위치감쇠=밴드 가장자리(edge).
// cvar 위치: `tradePricePercent.impact` (FTradePricePercentCvar.Impact). 공유 발전도/동접은 부모(tradePricePercent)에서 읽음.
// localbackend 미러: FS1 `LocalTradePricePercentCvar.Impact`(라이브 리로드 없는 const) — SERVER-PARITY (INTENTIONAL DIVERGENCE).
//
// 파이프라인(S=10000 고정):
//
//	devBp       = S + stability*devSpreadBp/1000                     # 발전도 → 안정화 bp
//	ccuFactor   = clamp(S + (ccu-ccuBase)*ccuSlopeBp/ccuBase, …)     # phase-2 식 재사용
//	rawBp       = devBp*ccuFactor/S
//	impactDevBp = S + (rawBp-S)*devImpactWeightBp/S                  # 가중완화
//	coreMag     = count*basePrice*volBp / (coinDepth*impactDevBp)    # 거래대금 본식(double)
//	shaped      = shapeScale*ln(1 + coreMag/shapeScale)             # 로그 곡선(double)
//	mag         = (room<edgeStartPercent) ? shaped*room/edgeStartPercent : shaped; mag=min(mag,room)
//	newPercent  = clamp(p + side*mag, lower, upper)                  # side: 매수 +1 / 매도 -1, double 누적
type FTradeImpactCvar struct {
	DevSpreadBp       int `yaml:"devSpreadBp"`       // 발전도 안정화 폭(bp; stability 1000일 때 devBp=S+이 값)
	DevImpactWeightBp int `yaml:"devImpactWeightBp"` // 발전도 가중완화(bp; impactDevBp가 rawBp 편차를 얼마나 반영하는지; 10000=완화없음)
	VolBp             int `yaml:"volBp"`             // 거래량 민감도(bp; 본식 분자 계수)
	CoinDepth         int `yaml:"coinDepth"`         // 거래대금 깊이(본식 분모 스케일; 클수록 충격 작아짐; >=1)
	EdgeStartPercent  int `yaml:"edgeStartPercent"`  // 밴드 가장자리 감쇠 시작 여유(%p; 남은 room이 이 값 미만이면 비례 감쇠; >=1)
	ShapeScale        int `yaml:"shapeScale"`        // 로그 곡선 스케일(%p; 이 값 아래선 ~선형, 위로 갈수록 완만; >=1)
}

var gExposeConfigVar atomic.Pointer[FConfigVar]
var gCvarWatcher *fsnotify.Watcher
var gCvarFilePath string

// Var returns the current hot-reloaded config-variable snapshot.
func Var() *FConfigVar {
	return gExposeConfigVar.Load()
}

// SetVar overrides the snapshot. be careful, only for testing.
func SetVar(v *FConfigVar) {
	gExposeConfigVar.Store(v)
}

// ToProtoClientCacheJsons returns the converted client-cache-json proto slice.
func ToProtoClientCacheJsons() []co.FClientCacheJson {
	return Var().ProtoClientCacheJsons
}

// StopWatcher stops the cvar file watcher.
func StopWatcher() {
	if gCvarWatcher != nil {
		gCvarWatcher.Close()
		gCvarWatcher = nil
	}
}

// Load resolves the cvar file path, loads + post-processes it into the exposed
// FConfigVar pointer, and starts the hot-reload file watcher. It is the SHARED cvar
// loader (#3a): lobbyd calls it from gconf.InitAfterCms, and realmd calls it directly
// at boot (after cms.Init, which the ClientCacheJsons post-load validation needs).
// Both processes therefore read the SAME cvar file through this ONE function — no
// duplicated loader, no second FConfigVar shape.
func Load() error {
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
	abs, err := filepath.Abs(cvarFileTarget(filename))
	if err != nil {
		return err
	}
	gCvarFilePath = abs
	return nil
}

// cvarFileTarget resolves the cvar file path BEFORE it is made absolute, applying the
// #3a shared-file rule (kept pure + unexported so it is unit-tested directly):
//   - a BARE filename (no path separator) resolves under this process's ./config dir —
//     lobbyd's convention (cvar.file: "default_cvar.yml").
//   - a value containing a path separator (or absolute) is used AS-IS, so realmd can
//     point cvar.file at lobbyd's SHARED cvar yml (e.g. "../lobbyd/config/default_cvar.yml")
//     and both processes load the ONE file through this ONE loader — no duplicate cvar
//     file to drift. (Deployment note: when realmd runs on a host without lobbyd's tree,
//     set cvar.file to wherever the file is deployed; the watcher hot-reloads that path.)
func cvarFileTarget(filename string) string {
	if strings.ContainsAny(filename, `/\`) {
		return filename
	}
	return filepath.Join("config", filename)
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
		"AllocUsersPerServer", cvar.AllocUsersPerServer,
		"AllocServerCcuMinParam", cvar.AllocServerCcuMinParam,
		"AllocServerCcuMultParam", cvar.AllocServerCcuMultParam,
		"RequestBodyThresholdToLog", cvar.RequestBodyThresholdToLog,
		"ClientCacheJsons", cvar.ClientCacheJsons,
		"TradePricePercent", cvar.TradePricePercent,
	)

	gExposeConfigVar.Store(cvar)

	return nil
}

func postLoadCvarFile(cvar *FConfigVar) error {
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
			// FS1: cms.LoadClientCacheJson 미구현 — JsonStr 빈 값 유지.
		}
		cvar.ProtoClientCacheJsons[name] = entry
	}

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
