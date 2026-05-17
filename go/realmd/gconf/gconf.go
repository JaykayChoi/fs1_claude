// realmd 의 config — Phase H walking-skeleton 최소 set.
//
// 운영자가 yml 로 조정 가능한 항목:
//   - wredis (서비스 registry 연결)
//   - wdb (cleanup 대상 users 테이블 액세스)
//   - cleanup (idle 점검 주기, 한 cycle 안에서 처리할 timeout 등)
//   - admin (운영 HTTP 엔드포인트)
package gconf

import (
	"flag"
	"fs1/common/config"
	"fs1/common/dbe"
	"fs1/common/wredis"
	"fs1/common/zapper"
	"os"
	"time"
)

const (
	AppName      = "realmd"
	AppShortName = "rm"
)

// 부팅 인자 / runtime 환경.
var (
	RunEnv          string
	CpuProfile      string
	ShutdownTimeout time.Duration
	TrustedProxies  []string
)

// 외부 의존.
var (
	WdbConfig    dbe.FConfig
	WredisConfig wredis.FConfig
)

// Admin HTTP 서비스.
var AdminSvcConfig FSvcConfig

// Cleanup loop.
//
// IdleEntryTimeoutSec — registry 에서 사라진 (= TTL 만료된) nodeId 라 판정하는
// 기준이라기보다, "한 cycle 에서 처리할 idle 대상 판정 시각 — `Now-Timeout` 보다
// 오래된 last_lobbyd_id/last_pushd_id" 의미. wredis.IsLive 가 이미 freshness 필터
// 하고 있어서 default 는 wredis.RegistryTTL 동급 (30s) 보다 약간 큰 60s.
//
// CleanupPeriodSec — RunCleanupLoop 의 ticker. default 30s — TTL 보다 빠르게
// 돌아야 새로 evict 된 노드를 빠르게 정리.
var (
	CleanupPeriodSec int
)

// FSvcConfig — pushd/lobbyd 의 동일 구조를 가벼운 copy. 별도 common 으로
// 추출 가능하지만 walking-skeleton 에서는 중복 감수.
type FSvcConfig struct {
	Name              string
	BindAddr          string
	ReadHeaderTimeout time.Duration
	MaxHeaderBytes    int
	PreAcceptQueue    int
}

func InitBeforeApp() {
	flag.StringVar(&RunEnv, "env", "development", "Development or production run environment")
	flag.StringVar(&CpuProfile, "cpuprofile", "", "write cpu profile to file")
	usage := flag.Bool("help", false, "show usage")

	flag.Parse()

	if *usage {
		flag.Usage()
		os.Exit(0)
	}
}

func InitAfterApp() error {
	RunEnv = config.GetRunEnv()

	ShutdownTimeout = time.Second * time.Duration(config.GetInt("shutdownTimeoutSec"))
	TrustedProxies = config.GetStringSlice("trustedProxies")

	// Wdb — realmd 가 lobbyd 의 users 테이블 access. lobbyd 의 wdb 패키지 사용
	// 하되 InitWithConfig 로 자체 config 주입.
	//
	// MaxLifeTime/MaxIdleTime 가 0 이면 sql.DB 가 "forever" 로 해석 → MySQL 의
	// wait_timeout 이 connection 을 silently kill 해 intermittent 에러 유발.
	// yml 누락 시 코드 default 적용.
	WdbConfig.Name = "RealmdWdb"
	WdbConfig.DataSource = config.GetString("wdb.dataSource")
	WdbConfig.MaxOpenConns = config.GetInt("wdb.maxOpenConns")
	WdbConfig.MaxIdleConns = config.GetInt("wdb.maxIdleConns")
	WdbConfig.MaxLifeTime = time.Second * time.Duration(config.GetInt("wdb.maxLifeTimeSec"))
	if WdbConfig.MaxLifeTime == 0 {
		WdbConfig.MaxLifeTime = 10 * time.Minute
	}
	WdbConfig.MaxIdleTime = time.Second * time.Duration(config.GetInt("wdb.maxIdleTimeSec"))
	if WdbConfig.MaxIdleTime == 0 {
		WdbConfig.MaxIdleTime = 5 * time.Minute
	}
	// Phase H walking-skeleton: realmd 는 sqflake-tagged DB write (id 생성)를
	// 발행하지 않음 — 단순 UPDATE / SELECT DISTINCT 만 사용. SqflakeNodeId 는
	// 의도적으로 0. 미래에 mail/notification insert 같은 sqflake-id 사용 경로가
	// 추가되면 별도 config 키 (sqflake.nodeId) 도입 + lobbyd/pushd 와 충돌 없는
	// 값 할당 필요. SESSION_TODO 에 추적.

	// Wredis — gatewayd / lobbyd / pushd 가 등록한 노드 조회.
	WredisConfig.Addr = config.GetString("wredis.addr")
	WredisConfig.Password = config.GetString("wredis.password")
	WredisConfig.DB = config.GetInt("wredis.db")

	// Admin HTTP — /admin/allKick 같은 운영 endpoint.
	AdminSvcConfig.Name = "AdminSvc"
	AdminSvcConfig.BindAddr = config.GetString("admin.bindAddr")
	AdminSvcConfig.ReadHeaderTimeout = time.Second * time.Duration(config.GetInt("admin.readHeaderTimeoutSec"))
	AdminSvcConfig.MaxHeaderBytes = config.GetInt("admin.maxHeaderKb") << 10
	AdminSvcConfig.PreAcceptQueue = config.GetInt("admin.preAcceptQueue")

	// Cleanup loop period. default 30s.
	CleanupPeriodSec = config.GetInt("cleanup.periodSec")
	if CleanupPeriodSec == 0 {
		CleanupPeriodSec = 30
	}

	zapper.Info("realmd config loaded",
		"WdbDataSource", WdbConfig.DataSource,
		"WredisAddr", WredisConfig.Addr,
		"AdminBindAddr", AdminSvcConfig.BindAddr,
		"CleanupPeriodSec", CleanupPeriodSec)

	return nil
}
