// realmd 의 config — Phase H walking-skeleton 최소 set.
//
// 운영자가 yml 로 조정 가능한 항목:
//   - wredis (서비스 registry 연결)
//   - wdb (users 테이블 액세스)
//   - schedule (server-list provider 갱신 주기)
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

// Locale — cms.Init 로케일. 교역 시세 잡이 cms(Port/Goods) 를 읽으려면 realmd 도
// cms 를 로드해야 하고, 그 로드에 로케일이 필요하다. lobbyd 와 동일 값(기본 "kr").
var Locale string

// 외부 의존.
var (
	WdbConfig    dbe.FConfig
	WredisConfig wredis.FConfig
)

// SqflakeNodeId — 미래에 realmd 가 mail/notification 등 sqflake-tagged DB write
// 를 발행할 때 사용. 현재 realmd 는 UPDATE / SELECT DISTINCT 만 발행하므로 nil-
// guard 처럼 wiring 만 유지. yml `sqflake.nodeId` 누락 시 0 — 그 상태에서 sqflake-
// tagged write 코드가 추가되면 panic / 잘못된 id 발생하므로 yml 명시가 필수.
// lobbyd=1, pushd=2 와 충돌 없는 값 선택 필요 (default.yml 의 100).
var SqflakeNodeId int

// Admin HTTP 서비스.
var AdminSvcConfig FSvcConfig

// ScheduleServerListRefreshSec — scheduler 의 server-list provider 가 wdb.GetServers
// 캐시를 갱신하는 주기. servers 테이블은 서버 오픈/마이그레이션 때만 바뀌므로 길게
// 잡아도 됨. 0 또는 누락 시 코드 default (300).
var ScheduleServerListRefreshSec int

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

	Locale = config.GetString("locale")
	if Locale == "" {
		Locale = "kr"
	}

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
	// Sqflake — yml `sqflake.nodeId` 로 받음. realmd 자체는 현재 sqflake-tagged
	// write 안 발행 (UPDATE / SELECT DISTINCT 만). 미래 mail/notification insert
	// 같은 경로가 추가될 때 sqflake.NewGen(SqflakeNodeId) 호출 + 사용. yml 누락
	// 시 0 — 매 부팅 Warn 은 노이즈만 만들고 정작 위험은 sqflake write 추가 시점
	// 이라, write 코드가 들어가는 PR 에서 명시적 fail-on-zero 가드를 그 함수
	// 입구에 두는 패턴이 적절. 본 wiring 만 둠.
	//
	// TODO: realmd 에 sqflake-tagged INSERT (e.g. mail / notification) 추가하는
	// PR 에서 sqflake.NewGen 호출 직전에 `if gconf.SqflakeNodeId == 0 { Fatal(...) }`
	// 가드 추가. 이 wiring 만 있는 상태로 sqflake write 가 들어가면 lobbyd=1 /
	// pushd=2 와 ID 충돌 silent 발생.
	SqflakeNodeId = config.GetInt("sqflake.nodeId")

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

	// Scheduler server-list refresh period. default 300s.
	ScheduleServerListRefreshSec = config.GetInt("schedule.serverListRefreshSec")
	if ScheduleServerListRefreshSec == 0 {
		ScheduleServerListRefreshSec = 300
	}

	zapper.Info("realmd config loaded",
		"WdbDataSource", WdbConfig.DataSource,
		"WredisAddr", WredisConfig.Addr,
		"AdminBindAddr", AdminSvcConfig.BindAddr,
		"ScheduleServerListRefreshSec", ScheduleServerListRefreshSec,
		"SqflakeNodeId", SqflakeNodeId)

	return nil
}
