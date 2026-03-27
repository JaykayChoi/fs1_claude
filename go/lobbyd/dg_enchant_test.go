package main

// FS1: 이전 프로젝트의 테스트 코드. 주석 처리된 패키지 의존으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"fs1/botm/kaiju"
	"fs1/cms"
	"fs1/common/color"
	"fs1/common/random"
	"fs1/lobbyd/gconf"
	"testing"
)

func TestDgEnchant(t *testing.T) {
	oldCacheEnabled := gconf.CacheEnabled
	gconf.CacheEnabled = false
	defer func() {
		gconf.CacheEnabled = oldCacheEnabled
	}()

	// login first
	config := &kaiju.FConfig{
		HttpClient: newTestHttpClient(),
	}
	k := kaiju.New(config)
	k.DevLogin(random.Alphabet(6), "Pa1234$!")
	if k.GetLastErr() != nil {
		t.Fatalf("login failed: %v", k.GetLastErr())
	}

	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	k.ReqStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
	}

	antPackNo := cms.CampingAntPackNo

	k.ContinueOnNoError(func() { kaiju.CheatToUnlock(k, cms.GetDgAntUnlockRow(antPackNo)) })

	k.ReqDgEnterAnt(antPackNo)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
	}

	ant, ok := k.Store().Dungeon.Ants[antPackNo]
	if !ok {
		t.Fatalf("no ant found")
	}
	if antPackNo != ant.AntPackRow.No {
		t.Fatalf("ant no mismatch")
	}

	facilityNo := cms.DgAnt04Arr[0].No

	k.ReqDgBuyFacility(facilityNo)
	if k.GetLastErr() == nil {
		t.Fatalf(color.Red("%s"), "must be failed without cost item")
	}

	k2 := kaiju.New(config)
	k2.DevLogin(k.DevAccount(), k.DevPassword())
	if k2.GetLastErr() != nil {
		t.Fatalf("login failed: %v", k2.GetLastErr())
	}

	k2.ReqStatus()
	if k2.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k2.GetLastErr())
	}

	k2.ReqDgEnterAnt(antPackNo)
	if k2.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k2.GetLastErr())
	}

	row := cms.DgAnt04[facilityNo]
	enchantRow, _ := cms.GetDgEnchantRowByLv(row.DgEnchantPackNo, 1)
	k2.ContinueOnNoError(func() { k2.CheatItem(enchantRow.ReqItemNo, int(enchantRow.ReqItemAmount)) })

	k2.ReqDgBuyFacility(facilityNo)
	if k2.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k2.GetLastErr())
	}

	k2.Logout()
	k2.DevLogin(k2.DevAccount(), k2.DevPassword())
	if k2.GetLastErr() != nil {
		t.Fatalf("login failed: %v", k2.GetLastErr())
	}

	k2.ReqStatus()
	if k2.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k2.GetLastErr())
	}

	if _, ok := k2.Store().Dungeon.Facilities[facilityNo]; !ok {
		t.Fatalf(color.Red("%s"), "Saved facility is not loaded after relogin")
	}

	k2.ReqDgEnchantFacility(facilityNo)
	if k2.GetLastErr() == nil {
		t.Fatalf(color.Red("%s"), "must be failed without cost item")
	}

	k3 := kaiju.New(config)
	k3.DevLogin(k.DevAccount(), k.DevPassword())
	if k3.GetLastErr() != nil {
		t.Fatalf("login failed: %v", k3.GetLastErr())
	}

	k3.ReqStatus()
	if k3.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k3.GetLastErr())
	}

	k3.ReqDgEnterAnt(antPackNo)
	if k3.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k3.GetLastErr())
	}

	enchantRow, _ = cms.GetDgEnchantRowByLv(row.DgEnchantPackNo, 2)
	k3.ContinueOnNoError(func() { k3.CheatItem(enchantRow.ReqItemNo, int(enchantRow.ReqItemAmount)) })

	k3.ReqDgEnchantFacility(facilityNo)
	if k3.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k2.GetLastErr())
	}
}
*/
