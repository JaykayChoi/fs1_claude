package main

import (
	"encoding/json"
	"flag"
	"fmt"
	"fs1/botm/kaiju"
	"fs1/cms"
	"fs1/common/app"
	"fs1/common/color"
	"fs1/common/random"
	"fs1/common/websvc"
	"fs1/common/zapper"
	"fs1/lobbyd/gconf"
	"fs1/lobbyd/route"
	"fs1/lobbyd/session"
	"fs1/lobbyd/social/server"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"
	"net/http/httptest"
	"os"
	"strconv"
	"strings"
	"testing"
	"time"
)

type fTestHttpClient struct {
}

var gVeryVerbose bool
var gKeepTestDb bool
var gLongTesting bool
var gWebSvc *websvc.FWebSvc

/*
var gInitialResetCounter map[cms.EResetContent]int
var gInitialServerResetCounter map[cms.FServerId]map[cms.EResetContent]int
*/

func TestDevLogin(t *testing.T) {
	/*
		cvar := gconf.Var()
		oldJsonStr := cvar.ProtoClientCacheJsons[0].JsonStr
		jsonStr, err := cms.LoadClientCacheJson(0)
		if err != nil {
			t.Fatalf("failed to load client cache json: %v", err)
		}
		cvar.ProtoClientCacheJsons[0].JsonStr = jsonStr
		gconf.SetVar(cvar)
		defer func() {
			cvar.ProtoClientCacheJsons[0].JsonStr = oldJsonStr
			gconf.SetVar(cvar)
		}()
	*/

	// create and login
	config := &kaiju.FConfig{
		HttpClient: newTestHttpClient(),
	}
	k := kaiju.New(config)
	k.DevLogin(random.Alphabet(6), "Pa1234$!")

	/* loginPacket := */ _ = k.LastL2cPacket().(*l2c.FLogin)

	if !verifyNewAccountLogin(t, k) {
		return
	}

	/*
		if !gKeepTestDb {
			defer removeKaijuFromDb(k)
		}
	*/

	if k.CfgSessionTimeout() != gconf.SessionTimeout {
		t.Fatal(color.Red("session timeout mismatch"))
	}

	/*
		if loginPacket.ClientCacheJsons[0].JsonStr != jsonStr {
			t.Fatalf("client cache json mismatch")
		}
	*/

	// login with same account/password
	k2 := kaiju.New(config)
	k2.DevLogin(k.DevAccount(), k.DevPassword())
	if k2.GetLastErr() != nil {
		t.Fatalf("kaiju2 login failed: %v", k.GetLastErr())
	}

	/*
		if !gKeepTestDb {
			defer removeKaijuFromDb(k2)
		}
	*/

	// login with different password
	k3 := kaiju.New(config)
	k3.DevLogin(k.DevAccount(), "deadbeef")
	if k3.GetLastErr() == nil {
		t.Fatalf("kaiju3 login should fail")
	}
	if k3.GetLastSerr() != serr.CodeAccountPasswordMismatch {
		t.Fatalf("kaiju3 login should be bad password")
	}
	if k3.IsAccountCreated() {
		t.Fatalf("kaiju3 account should not be created")
	}
}

// TestDevLoginCreatesAccountDefaults — 신규 계정 생성 직후 서버가 자동으로 부여하는
// 항목을 한 번에 검증한다.
//   1) 자동 닉네임: cms.AutoNicknamePrefix("Port") + 접미부(길이 AutoNicknamePostfixLen).
//      auth.createNicknameAuto 가 nicknames 테이블에 INSERT 했고 login 응답 / 세션
//      Store.User.Name 에 반영되어 k.Nickname() 으로 노출되어야 한다.
//   2) 기본 아이템 지급(cms.DefaultItemArr): auth.giveDefaultItems → wdb.SaveInventory.
//      ReqStatus → /item/status 응답으로 Inven 이 로드된 뒤 CountItem 으로 확인.
//   3) 기본 시설물 지급(cms.DefaultFacilityArr 중 IsOwned=true 만): auth.giveDefaultFacilities.
//      ReqFacilityStatus → /facility/status 응답으로 Store.Facility 가 로드된 뒤 확인.
//   4) 기본 함대 지급(cms.DefaultFleetArr): auth.giveDefaultFleets.
//      ReqFleetStatus → /fleet/status 응답으로 Store.Fleet 이 로드된 뒤 확인.
//
// 단 한 번의 dev login 으로 위 네 가지를 모두 검증하므로, giveDefaults 단계 중 하나가
// 깨지면 즉시 빨간색으로 드러난다. CMS 데이터 변경으로 default array 가 비게 되면
// 해당 sub-check 는 자연 패스 (no-op) — false-positive 위험 없음.
func TestDevLoginCreatesAccountDefaults(t *testing.T) {
	config := &kaiju.FConfig{
		HttpClient: newTestHttpClient(),
	}

	k := kaiju.New(config)
	k.DevLogin(random.Alphabet(6), "Pa1234$!")

	if !verifyNewAccountLogin(t, k) {
		return
	}

	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	// 1) 자동 닉네임 검증 — "Port" 접두 + 접미부 길이 = 4 + AutoNicknamePostfixLen.
	nickname := k.Nickname()
	if !strings.HasPrefix(nickname, cms.AutoNicknamePrefix) {
		t.Fatalf(color.Red("auto nickname missing prefix %q: got %q"),
			cms.AutoNicknamePrefix, nickname)
	}
	expectedLen := len(cms.AutoNicknamePrefix) + cms.AutoNicknamePostfixLen
	if len(nickname) != expectedLen {
		t.Fatalf(color.Red("auto nickname length mismatch: got %d (%q), want %d"),
			len(nickname), nickname, expectedLen)
	}

	// 2) 기본 아이템 — Inven 을 채우기 위해 ReqStatus 호출 (현 FS1 의 ReqStatus 는 ItemStatus 만).
	k.ReqStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("ReqStatus failed: %v"), k.GetLastErr())
	}
	// 가드: CMS 데이터 누락으로 DefaultItemArr 가 비면 본 test 가 "신규 계정 기본 지급" 을
	// 실제로 검증하지 못한 채 조용히 통과한다. CMS 가 적어도 한 행을 갖고 있다고 단정.
	if len(cms.DefaultItemArr) == 0 {
		t.Fatal(color.Red("cms.DefaultItemArr is empty — CMS 데이터 누락"))
	}
	for _, df := range cms.DefaultItemArr {
		got := k.CountItem(df.ItemNo)
		if got < int(df.Amount) {
			t.Fatalf(color.Red("default item shortfall: itemNo=%d want>=%d got=%d"),
				df.ItemNo, df.Amount, got)
		}
	}

	// 3) 기본 시설물 — IsOwned=true 인 row 만 nicknames 테이블처럼 INSERT 되었어야 한다.
	k.ReqFacilityStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("ReqFacilityStatus failed: %v"), k.GetLastErr())
	}
	if len(cms.DefaultFacilityArr) == 0 {
		t.Fatal(color.Red("cms.DefaultFacilityArr is empty — CMS 데이터 누락"))
	}
	for _, df := range cms.DefaultFacilityArr {
		if !df.IsOwned {
			continue
		}
		// 위치(PosX,PosY) 와 facility_no 가 일치하는 시설이 한 건 이상이면 통과.
		found := false
		for _, item := range k.GetFacility().MapByFacilityId {
			if item.No == df.FacilityNo && item.PosX == df.PosX && item.PosY == df.PosY {
				found = true
				break
			}
		}
		if !found {
			t.Fatalf(color.Red("default facility missing: no=%d pos=(%d,%d)"),
				df.FacilityNo, df.PosX, df.PosY)
		}
	}

	// 4) 기본 함대 — DefaultFleet.No 가 그대로 fleet idx 로 사용됨 (auth.giveDefaultFleets).
	k.ReqFleetStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("ReqFleetStatus failed: %v"), k.GetLastErr())
	}
	if len(cms.DefaultFleetArr) == 0 {
		t.Fatal(color.Red("cms.DefaultFleetArr is empty — CMS 데이터 누락"))
	}
	fleet := k.GetFleet()
	for _, df := range cms.DefaultFleetArr {
		item, ok := fleet.MapByIdx[df.No]
		if !ok {
			t.Fatalf(color.Red("default fleet missing: idx(no)=%d"), df.No)
		}
		if item.PosX != df.PosX || item.PosY != df.PosY {
			t.Fatalf(color.Red("default fleet pos mismatch: idx=%d want=(%d,%d) got=(%d,%d)"),
				df.No, df.PosX, df.PosY, item.PosX, item.PosY)
		}
	}
}

/*
func TestGuestLogin(t *testing.T) {
	config := &kaiju.FConfig{
		HttpClient: newTestHttpClient(),
	}
	k := kaiju.New(config)
	k.GuestLogin()

	if !verifyNewAccountLogin(t, k) {
		return
	}

	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	config.DeviceId = k.DeviceId()
	k2 := kaiju.New(config)
	k2.GuestLogin()
	if k2.GetLastErr() != nil {
		t.Fatalf("kaiju2 login failed: %v", k.GetLastErr())
	}
	if k2.IsAccountCreated() {
		t.Fatalf("kaiju3 account should not be created")
	}
}

func TestDeleteAccount(t *testing.T) {
	config := &kaiju.FConfig{
		HttpClient: newTestHttpClient(),
	}
	k := kaiju.New(config)
	k.GuestLogin()

	if !verifyNewAccountLogin(t, k) {
		return
	}

	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	config.DeviceId = k.DeviceId()

	k.DeleteAccount()
	if k.GetLastErr() != nil {
		t.Fatalf("verify failed: %v", k.GetLastErr())
	}

	k2 := kaiju.New(config)
	k2.GuestLogin()
	t.Logf("passed failure test with error: %v", k2.GetLastErr())
	if k2.GetLastErr() == nil {
		t.Fatalf("login must be failed after delete account")
	}
}

func TestPreLaunchGmAccessFail(t *testing.T) {
	restore := setPreLaunchGmAccess(true)
	defer restorePreLaunchGmAccess(restore)

	config := &kaiju.FConfig{
		HttpClient: newTestHttpClient(),
	}

	k := kaiju.New(config)
	// TODO burp: 계정이 삭제되지 않고 디비에 남고 있음
	k.GuestLogin()
	if k.GetLastErr() == nil {
		t.Fatalf("login must be failed by PreLaunchGmAccess: %v", k.GetLastErr())
	}
	if !gKeepTestDb {
		removeKaijuFromDbUsingDeviceId(k.DeviceId())
	}

	k2 := kaiju.New(config)
	k2.DevLogin(random.Alphabet(6), "Pa1234$!")
	if k2.GetLastErr() == nil {
		t.Fatalf("login must be failed by PreLaunchGmAccess: %v", k.GetLastErr())
	}
	if !gKeepTestDb {
		removeKaijuFromDbUsingDevAccount(k2.DevAccount())
	}
}

func TestPreLaunchGmAccessPass(t *testing.T) {
	restore := setPreLaunchGmAccess(false)
	defer restorePreLaunchGmAccess(restore)

	config := &kaiju.FConfig{
		HttpClient: newTestHttpClient(),
	}
	k := kaiju.New(config)
	k.GuestLogin()
	if k.GetLastErr() != nil {
		t.Fatalf("login failed without PreLaunchGmAccess: %v", k.GetLastErr())
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}
	k.Logout()

	k2 := kaiju.New(config)
	k2.DevLogin(random.Alphabet(6), "Pa1234$!")
	if k2.GetLastErr() != nil {
		t.Fatalf("login failed without PreLaunchGmAccess: %v", k.GetLastErr())
	}
	if !gKeepTestDb {
		defer removeKaijuFromDb(k2)
	}
}

func TestSessionTimeout(t *testing.T) {
	oldTimeout := gconf.SessionTimeout
	gconf.SessionTimeout = time.Millisecond * 100
	t.Logf("session timeout: %v => 100ms", oldTimeout)

	defer func() {
		gconf.SessionTimeout = oldTimeout
		t.Logf("session timeout: 100ms => %v", oldTimeout)
	}()

	config := &kaiju.FConfig{
		HttpClient: newTestHttpClient(),
	}
	k := kaiju.New(config)
	k.GuestLogin()

	if !verifyNewAccountLogin(t, k) {
		return
	}

	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	testSleepDuration := gconf.SessionTimeout * 7 / 10
	time.Sleep(testSleepDuration)
	k.VerifySession()
	if k.GetLastErr() != nil {
		t.Fatalf("verify failed: %v", k.GetLastErr())
	}

	testSleepDuration = gconf.SessionTimeout * 13 / 10
	time.Sleep(testSleepDuration)
	k.VerifySession()
	if k.GetLastErr() == nil {
		t.Fatalf("kaiju should not be able to verify session")
	}
	if k.GetLastStatusCode() != http.StatusUnauthorized {
		t.Fatalf("kaiju session should be expired")
	}
}

func TestParallelLogin(t *testing.T) {
	const parallel int = 10

	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	kaijuArr := make([]*kaiju.FKaiju, parallel)
	var wg sync.WaitGroup

	for i := 0; i < parallel; i++ {
		wg.Add(1)
		index := i
		go func(index int) {
			defer wg.Done()
			kaijuArr[index], _ = prepareDevCloneToPlay(k)
		}(index)
	}

	wg.Wait()

	var successCount atomic.Int32

	for i := range kaijuArr {
		wg.Add(1)
		index := i
		func(index int) {
			defer wg.Done()
			k := kaijuArr[index]
			if k == nil || k.GetLastErr() != nil {
				return
			}
			k.VerifySession()
			if k.GetLastErr() != nil {
				return
			}
			successCount.Add(1)
		}(index)
	}

	wg.Wait()

	if count := successCount.Load(); count != 1 {
		t.Fatalf("only 1 session should be alive: %d", count)
	}
}

func TestStoreCache(t *testing.T) {
	gconf.CacheEnabled = true

	config := &kaiju.FConfig{
		HttpClient: newTestHttpClient(),
	}
	k := kaiju.New(config)
	k.GuestLogin()
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	k.VerifySession()
	if verified := k.LastVerified(); verified.Cached == true {
		t.Fatalf("session should not be cached")
	}

	cstatBefore := session.CacheStat()

	config.DeviceId = k.DeviceId()
	k2 := kaiju.New(config)
	k2.GuestLogin()
	k2.VerifySession()
	if verified := k2.LastVerified(); verified.Cached == false {
		t.Fatalf("session should be cached")
	}
	k2.Logout()

	cstatAfter := session.CacheStat()

	reqCount := cstatAfter.ReqCount - cstatBefore.ReqCount
	if reqCount != 1 {
		t.Fatalf("cache req count: %d", reqCount)
	}

	hitCount := cstatAfter.HitCount - cstatBefore.HitCount
	if hitCount != 1 {
		t.Fatalf("cache hit count: %d", hitCount)
	}

	if !session.HasCache(k2.AccountId()) {
		t.Fatal(color.Red("should be in cache"))
	}
}

func TestPing(t *testing.T) {
	// login first
	k, err := prepareGuestToPlay("")
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	k.Ping()
	if err = k.GetLastErr(); err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	stat := k.LastPingStat()
	if stat == nil {
		t.Fatal(color.Red("no ping stat"))
	}
	if stat.Latency > time.Second {
		t.Fatal(color.Red("ping pong latecny too big"))
	}
	if stat.ServerPongTime.Unix() < stat.PingTime.Unix() {
		t.Fatal(color.Red("server time too early"))
	}
	if stat.ServerPongTime.Unix() > time.Now().Unix() {
		t.Fatal(color.Red("server time too late"))
	}
}

func TestAccountId(t *testing.T) {
	idSet := make(map[cms.FAccountId]bool)

	for i := 0; i < 10000; i++ {
		id := aid.New()
		if idSet[id] {
			t.Fatal("duplicate")
		}
		idSet[id] = true

		if id < 100000000 || id > 999999999 {
			t.Fatalf("out of range: %v", id)
		}

		if i < 5 {
			t.Logf("new id: %v", id)
		}
	}
}

func TestCalcAge(t *testing.T) {
	loc := time.Local
	base := time.Date(2025, 1, 1, 0, 0, 0, 0, loc)

	oldPivot := gconf.ResetCycleHour
	gconf.ResetCycleHour = 0
	defer func() { gconf.ResetCycleHour = oldPivot }()

	reset := func(dayOffset int) time.Time {
		return base.AddDate(0, 0, dayOffset).Add(time.Duration(gconf.ResetCycleHour) * time.Hour)
	}

	tests := []struct {
		name      string
		createdDt time.Time
		now       time.Time
		want      int
	}{
		{"first_calc_before_reset", reset(0).Add(-1 * time.Hour), reset(0).Add(-1 * time.Hour), 1},
		{"first_calc_after_reset_same_day", reset(0).Add(1 * time.Hour), reset(0).Add(2 * time.Hour), 1},
		{"first_calc_next_day_before_reset", reset(0).Add(1 * time.Hour), reset(1).Add(-1 * time.Hour), 1},
		{"first_calc_next_day_after_reset", reset(0).Add(1 * time.Hour), reset(1).Add(1 * time.Hour), 2},
		{"first_calc_third_day_after_reset", reset(0).Add(1 * time.Hour), reset(2).Add(1 * time.Hour), 3},

		{"created_exactly_at_reset", reset(0), reset(0), 1},
		// {"now_before_created", reset(1), reset(0), 1},
		{"created_at_midnight_should_start_from_yesterday_reset",
			time.Date(2025, 1, 1, 0, 0, 0, 0, loc),
			time.Date(2025, 1, 1, 0, 0, 0, 0, loc), 1},
	}

	for _, tc := range tests {
		t.Run(tc.name, func(t *testing.T) {
			got := server.CalcAge(tc.createdDt, tc.now)
			if got != tc.want {
				t.Errorf("%s: CalcAge(createdDt=%v, now=%v) = %d; want %d",
					tc.name, tc.createdDt, tc.now, got, tc.want)
			}
		})
	}
}
*/

func TestMain(m *testing.M) {
	gconf.InitBeforeApp()

	app.Init(&app.FContext{
		Name:      "lobbydtest",
		ShortName: "LT",
		RunEnv:    "development",
	})

	if !gVeryVerbose {
		zapper.Mute()
	}

	initToServe()

	gconf.GoTestingStarted = true
	gconf.IsPushdEnabled = false

	gWebSvc = websvc.Init(&websvc.FDesc{
		Name:            gconf.UserSvcName,
		BindAddr:        gconf.UserBindAddr,
		ShutdownTimeout: gconf.ShutdownTimeout,
	})

	route.Init(gWebSvc)

	kaiju.Init(gconf.HeaderSessionIdKey)

	lastServer := server.GetLast()

	/*
		gInitialResetCounter = make(map[cms.EResetContent]int)
		gInitialServerResetCounter = make(map[cms.FServerId]map[cms.EResetContent]int)
		for e := cms.EResetContent(0); e < cms.ResetContentMax; e++ {
			if cms.IsServerResetContent(e) {
				for serverId := cms.FServerId(1); serverId <= lastServer.ServerId; serverId++ {
					gInitialServerResetCounter[serverId] = make(map[cms.EResetContent]int)
					gInitialServerResetCounter[serverId][e] = world.ServerResetCounter(serverId, e)
				}
			} else {
				gInitialResetCounter[e] = world.ResetCounter(e)
			}
		}
	*/
	_ = lastServer

	gconf.AntiHack.DetectEnabled = false

	ret := m.Run()

	gconf.GoTestingCleanup = true

	/* removeTestServers(lastServer) */

	cleanupAfterServe()

	os.Exit(ret)
}

func verifyNewAccountLogin(t *testing.T, k *kaiju.FKaiju) bool {
	if k.GetLastErr() != nil {
		t.Fatalf("login failed: %v", k.GetLastErr())
		return false
	}
	if !k.IsAccountCreated() {
		t.Fatalf("account should be created")
		return false
	}

	// verify
	k.VerifySession()
	if k.GetLastErr() != nil {
		t.Fatalf("verify failed: %v", k.GetLastErr())
		return false
	}
	verified := k.LastVerified()
	if !strings.EqualFold(verified.DevAccount, k.DevAccount()) {
		t.Fatal("account mismatch")
		return false
	}
	if verified.SessionId != strconv.FormatUint(k.SessionId(), 10) {
		t.Fatal("session id mismatch")
		return false
	}

	return true
}

func prepareDevToPlay() (*kaiju.FKaiju, error) {
	config := &kaiju.FConfig{
		HttpClient: newTestHttpClient(),
	}
	k := kaiju.New(config)
	k.DevLogin(random.Alphabet(6), random.Alphabet(6)+"$!")

	if k.GetLastErr() != nil {
		return nil, fmt.Errorf("login failed: %v", k.GetLastErr())
	}

	return prepareAfterLogin(k)
}

func prepareDevCloneToPlay(exist *kaiju.FKaiju) (*kaiju.FKaiju, error) {
	config := &kaiju.FConfig{
		HttpClient: newTestHttpClient(),
	}
	k := kaiju.New(config)
	k.DevLogin(exist.DevAccount(), exist.DevPassword())

	if k.GetLastErr() != nil {
		return nil, fmt.Errorf("login failed: %v", k.GetLastErr())
	}

	return prepareAfterLogin(k)
}

/*
// device id can be empty string to create new guest
func prepareGuestToPlay(deviceId string) (*kaiju.FKaiju, error) {
	config := &kaiju.FConfig{
		HttpClient: newTestHttpClient(),
		DeviceId:   deviceId,
	}
	k := kaiju.New(config)

	k.GuestLogin()
	if k.GetLastErr() != nil {
		return nil, fmt.Errorf("login failed: %v", k.GetLastErr())
	}

	return prepareAfterLogin(k)
}
*/

func prepareAfterLogin(k *kaiju.FKaiju) (*kaiju.FKaiju, error) {
	if len(k.Nickname()) == 0 {
		k.RegisterNickname(random.Alphabet(int(cms.NicknameMaxLength)))
		if k.GetLastErr() != nil {
			return k, fmt.Errorf("register nickname failed: %v", k.GetLastErr())
		}
	}

	k.ReqStatus()
	if k.GetLastErr() != nil {
		return k, fmt.Errorf("req status failed: %v", k.GetLastErr())
	}

	return k, nil
}

/*
func nowString() string {
	return time.Now().Format("2006-01-02 15:04:05.000")
}
*/

func newTestHttpClient() *fTestHttpClient {
	return &fTestHttpClient{}
}

func (this *fTestHttpClient) Do(req *http.Request) (*http.Response, error) {
	rec := httptest.NewRecorder()
	gWebSvc.Engine().ServeHTTP(rec, req)
	return rec.Result(), nil
}

func setPreLaunchGmAccess(val bool) bool {
	prev := gconf.BlockExceptGm.Load()
	gconf.BlockExceptGm.Store(val)
	return prev
}

func restorePreLaunchGmAccess(restoreVal bool) {
	gconf.BlockExceptGm.Store(restoreVal)
}

/*
func shouldMarshal(v any, t *testing.T) string {
	b, err := json.Marshal(v)
	if err != nil {
		t.Fatalf(color.Red("failed to marshal: %v"), err)
	}
	return string(b)
}
*/

func init() {
	flag.BoolVar(&gVeryVerbose, "vv", false, "very verbose with -v together")
	flag.BoolVar(&gKeepTestDb, "keep-test-db", false, "keep all test records in db")
	flag.BoolVar(&gLongTesting, "long", false, "long testing")
}

// suppress unused import warnings (packages used only in commented-out code)
var _ = json.Marshal
var _ = session.CacheStat
var _ = time.Now
