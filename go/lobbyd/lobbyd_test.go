package main

import (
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
	"fs1/lobbyd/social/server"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"
	"net/http/httptest"
	"os"
	"strconv"
	"strings"
	"testing"
)

type fTestHttpClient struct {
}

var gVeryVerbose bool
var gKeepTestDb bool
var gLongTesting bool
var gWebSvc *websvc.FWebSvc


func TestDevLogin(t *testing.T) {
	// create and login
	config := &kaiju.FConfig{
		HttpClient: newTestHttpClient(),
	}
	k := kaiju.New(config)
	k.DevLogin(random.Alphabet(6), "Pa1234$!")

	_ = k.LastL2cPacket().(*l2c.FLogin)

	if !verifyNewAccountLogin(t, k) {
		return
	}

	// Reap the freshly created dev account (k) from the dev RDB at test end.
	// k2 logs into k's existing account and k3 fails auth, so only k creates a
	// new account — cleaning it covers the whole test. Without this defer the
	// account leaks: its random dev_account matches no cleanup prefix, so
	// neither the integration `it-%` sweep nor any later run ever reclaims it.
	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	if k.CfgSessionTimeout() != gconf.SessionTimeout {
		t.Fatal(color.Red("session timeout mismatch"))
	}

	// login with same account/password
	k2 := kaiju.New(config)
	k2.DevLogin(k.DevAccount(), k.DevPassword())
	if k2.GetLastErr() != nil {
		t.Fatalf("kaiju2 login failed: %v", k.GetLastErr())
	}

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
	// Facility/crew-type default items route through the unified grant pipeline into the
	// facilities/crews tables (NOT the inven) — see the unify-item-grant-pipeline change
	// (witem.ApplyToInventory dispatches IsFacilityType/IsCrewType actions to the facility/
	// crew apply funcs). So CountItem (an inven read) would see 0 for them; assert those in
	// their own tables below and only check the plain (inven-backed) defaults here.
	for _, df := range cms.DefaultItemArr {
		if df.ItemNoRow != nil &&
			(cms.IsFacilityType(df.ItemNoRow.ItemType) || cms.IsCrewType(df.ItemNoRow.ItemType)) {
			continue
		}
		got := k.CountItem(df.ItemNo)
		if got < int(df.Amount) {
			t.Fatalf(color.Red("default item shortfall: itemNo=%d want>=%d got=%d"),
				df.ItemNo, df.Amount, got)
		}
	}

	// 2b) Crew-type default items must have landed in the crews table (the pipeline routes
	// them there, not the inven). A fresh status sweep (ReqStatus above) loaded Store().Crew.
	for _, df := range cms.DefaultItemArr {
		if df.ItemNoRow == nil || !cms.IsCrewType(df.ItemNoRow.ItemType) {
			continue
		}
		for _, crewNo := range df.ItemNoRow.CrewNo {
			if crew := k.GetCrew(); crew == nil || crew.Map[crewNo] == nil {
				t.Fatalf(color.Red("default crew item %d → crew_no %d missing from crews store"),
					df.ItemNo, crewNo)
			}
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

	_ = lastServer

	ret := m.Run()

	gconf.GoTestingCleanup = true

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


func init() {
	flag.BoolVar(&gVeryVerbose, "vv", false, "very verbose with -v together")
	flag.BoolVar(&gKeepTestDb, "keep-test-db", false, "keep all test records in db")
	flag.BoolVar(&gLongTesting, "long", false, "long testing")
}

