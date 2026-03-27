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

func TestDgMainEnter(t *testing.T) {
	oldCacheEnabled := gconf.CacheEnabled
	gconf.CacheEnabled = false
	defer func() {
		gconf.CacheEnabled = oldCacheEnabled
	}()

	// login first
	k, err := prepareSettleAdv(0)
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	k.ReqStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
	}

	mainCatRow := pickDgMain(t, false)
	mainCatNo := mainCatRow.No
	kaiju.CheatToUnlock(k, mainCatRow.UnlockNoRow)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
	}
	k.ReqStatus()

	costItem := mainCatRow.ItemTicketNoRow.TicketItemNo
	k.CheatItem(costItem, 1)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("cheat/item inc req failed: %v"), k.GetLastErr())
	}

	k.ReqDgEnterMain(mainCatNo, 1)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Enter failed at dg main%d: %v"), mainCatNo, k.GetLastErr())
	}

	dgMain, ok := k.Store().Dungeon.Mains[mainCatNo]
	if !ok {
		t.Fatalf(color.Red("no dg main found: %d"), mainCatNo)
	}
	if mainCatNo != dgMain.MainCategoryRow.No {
		t.Fatalf(color.Red("dg main mismatch: %d != %d"), mainCatNo, dgMain.MainCategoryRow.No)
	}
}

func TestDgMainWinLose(t *testing.T) {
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
		t.Fatalf(color.Red("login failed: %v"), k.GetLastErr())
	}

	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	k.ReqStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
	}

	mainCatRow := pickDgMain(t, false)
	mainCatNo := mainCatRow.No
	k.ContinueOnNoError(func() { kaiju.CheatToUnlock(k, mainCatRow.UnlockNoRow) })
	k.ReqStatus()

	costItem := mainCatRow.ItemTicketNoRow.TicketItemNo
	countInit := k.CountItem(costItem)
	expectedCnt := int(mainCatRow.ItemTicketNoRow.MaxTicketAmount)
	if countInit != expectedCnt {
		t.Fatalf(color.Red("ticket count mismatch %d != %d"), countInit, expectedCnt)
	}

	// 메인던전에서 step은 enter에서만 지정하고 win이 반복적으로 수행되도 유지된다.
	k.ReqDgEnterMain(mainCatNo, 1)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Enter failed at dg main%d: %v"), mainCatNo, k.GetLastErr())
	}

	countAfter := k.CountItem(costItem)
	if countAfter != expectedCnt {
		t.Fatalf(color.Red("ticket count mismatch %d != %d"), countAfter, expectedCnt)
	}

	for i := 0; i < expectedCnt; {
		k.ReqDgWinMain(mainCatNo)
		if k.GetLastErr() != nil {
			t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
		}

		dgMain, ok := k.Store().Dungeon.Mains[mainCatNo]
		if !ok {
			t.Fatal(color.Red("no dg main found"))
		}

		if dgMain.CurrentStageRow == nil {
			i += 1
		}
		countAfter = k.CountItem(costItem)
		if countAfter != expectedCnt-i {
			t.Fatalf(color.Red("cost item count %d != %d"), countAfter, expectedCnt-i-1)
		}

		if i < expectedCnt {
			if dgMain.CurrentStageRow == nil {
				k.ReqDgEnterMain(mainCatNo, dgMain.HighestStep+1)
				if k.GetLastErr() != nil {
					t.Fatalf(color.Red("Enter failed at dg main%d: %v"), mainCatNo, k.GetLastErr())
				}
			}
		}
	}

	countAfter = k.CountItem(costItem)
	if countAfter != 0 {
		t.Fatalf(color.Red("cost item count %d != 0"), countAfter)
	}

	k.ReqDgWinMain(mainCatNo)
	if k.GetLastErr() == nil {
		t.Fatalf(color.Red("%s"), "must be failed without cost")
	}

	// Relogin after error

	k2 := kaiju.New(config)
	k2.DevLogin(k.DevAccount(), k.DevPassword())
	if k2.GetLastErr() != nil {
		t.Fatalf(color.Red("login failed: %v"), k2.GetLastErr())
	}

	k2.ReqStatus()
	if k2.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k2.GetLastErr())
	}

	k2.ContinueOnNoError(func() { kaiju.CheatToUnlock(k2, mainCatRow.UnlockNoRow) })
	k2.ReqStatus()

	costAmount := 2
	k2.CheatItem(costItem, costAmount)
	if k2.GetLastErr() != nil {
		t.Fatalf(color.Red("cheat/item inc req failed: %v"), k2.GetLastErr())
	}

	dgMain2, ok := k2.Store().Dungeon.Mains[mainCatNo]
	if !ok {
		t.Fatalf(color.Red("no dg main found: %d"), mainCatNo)
	}
	step := dgMain2.CurCombatStep

	k2.ReqDgEnterMain(mainCatNo, step)
	if k2.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k2.GetLastErr())
	}

	k2.ReqDgWinMain(mainCatNo)
	if k2.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k2.GetLastErr())
	}

	dgMain := k2.Store().Dungeon.Mains[mainCatNo]
	if dgMain.CurrentStageRow == nil {
		k2.ReqDgEnterMain(mainCatNo, dgMain.HighestStep+1)
		if k2.GetLastErr() != nil {
			t.Fatalf(color.Red("Call status: %v"), k2.GetLastErr())
		}
	}

	k2.ReqDgLoseMain(mainCatNo)
	if k2.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k2.GetLastErr())
	}
}

func TestDgMainRaid(t *testing.T) {
	oldCacheEnabled := gconf.CacheEnabled
	gconf.CacheEnabled = false
	defer func() {
		gconf.CacheEnabled = oldCacheEnabled
	}()

	// login first
	config := &kaiju.FConfig{
		HttpClient: newTestHttpClient(),
	}
	k, err := prepareSettleAdv(0)
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	k.ReqStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
	}

	mainCatRow := pickDgMain(t, true)
	mainCatNo := mainCatRow.No
	k.ContinueOnNoError(func() { kaiju.CheatToUnlock(k, mainCatRow.UnlockNoRow) })
	k.ReqStatus()

	if mainCatRow.ItemTicketNoRow != nil {
		costItem := mainCatRow.ItemTicketNoRow.TicketItemNo
		k.CheatItem(costItem, 1)
		if k.GetLastErr() != nil {
			t.Fatalf(color.Red("cheat/item inc req failed: %v"), k.GetLastErr())
		}
	}

	k.ReqDgEnterMainRaid(mainCatNo)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Enter failed at dg main%d: %v"), mainCatNo, k.GetLastErr())
	}

	k.ReqDgEndMainRaid(mainCatNo, 2, 1000)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
	}

	dgMain, ok := k.Store().Dungeon.Mains[mainCatNo]
	if !ok {
		t.Fatal(color.Red("no dg main found"))
	}
	if dgMain.Score.HighestLv != 2 || dgMain.Score.HighestScore != 1000 {
		t.Fatalf("Invalid dg event raid score")
	}

	k.ReqDgEnterMainRaid(mainCatNo)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Enter failed at dg main%d: %v"), mainCatNo, k.GetLastErr())
	}

	k.ReqDgEndMainRaid(mainCatNo, 1, 999)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
	}

	dgMain = k.Store().Dungeon.Mains[mainCatNo]
	if dgMain == nil {
		t.Fatal(color.Red("no dg main found"))
	}
	if dgMain.Score.HighestLv != 2 || dgMain.Score.HighestScore != 1000 {
		t.Fatal("Invalid dg main raid score")
	}

	// Relogin after error

	k2 := kaiju.New(config)
	k2.DevLogin(k.DevAccount(), k.DevPassword())
	if k2.GetLastErr() != nil {
		t.Fatalf(color.Red("login failed: %v"), k2.GetLastErr())
	}

	k2.ReqStatus()
	if k2.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k2.GetLastErr())
	}

	k2.ContinueOnNoError(func() { kaiju.CheatToUnlock(k2, mainCatRow.UnlockNoRow) })
	k2.ReqStatus()

	dgMain2, ok2 := k2.Store().Dungeon.Mains[mainCatNo]
	if !ok2 {
		t.Fatalf("no dg main found: %d", mainCatNo)
	}

	if dgMain2.Score.HighestScore != dgMain.Score.HighestScore {
		t.Fatalf(color.Red("highest score mismatch: %d != %d"), dgMain2.Score.HighestScore, dgMain.Score.HighestScore)
	}
}

func TestDgMainSweep(t *testing.T) {
	oldCacheEnabled := gconf.CacheEnabled
	gconf.CacheEnabled = false
	defer func() {
		gconf.CacheEnabled = oldCacheEnabled
	}()

	// login first
	k, err := prepareSettleAdv(0)
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	k.ReqStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
	}

	mainCatRow := pickDgMain(t, false)
	mainCatNo := mainCatRow.No
	k.ContinueOnNoError(func() { kaiju.CheatToUnlock(k, mainCatRow.UnlockNoRow) })
	k.ReqStatus()

	costItem := mainCatRow.ItemTicketNoRow.TicketItemNo
	k.CheatItem(costItem, 3)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("cheat/item inc req failed: %v"), k.GetLastErr())
	}

	step := int32(1)
	if cms.IsRaidTypeDgMain(mainCatRow) {
		k.ReqDgEnterMainRaid(mainCatNo)
		if k.GetLastErr() != nil {
			t.Fatalf(color.Red("Enter failed at dg main%d: %v"), mainCatNo, k.GetLastErr())
		}
		k.ReqDgEndMainRaid(mainCatNo, 1, 1000)
		if k.GetLastErr() != nil {
			t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
		}
	} else {
		k.ReqDgEnterMain(mainCatNo, step)
		if k.GetLastErr() != nil {
			t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
		}

		evt := k.Store().Dungeon.Mains[mainCatNo]
		stageCnt := len(evt.CurrentStageRow.DgAreaNoRow.DgStageNoRows)
		for i := 0; i < stageCnt; i++ {
			k.ReqDgWinMain(mainCatNo)
			if k.GetLastErr() != nil {
				t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
			}
		}
	}

	k.ReqDgSweepMain(mainCatNo, step)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Sweep failed dat dg main%d: %v"), mainCatNo, k.GetLastErr())
	}

	k.ReqDgSweepMain(mainCatNo, step+1)
	if k.GetLastErr() == nil {
		t.Fatal(color.Red("Sweep musts be failed above highest step"))
	}
}

func pickDgMain(_ *testing.T, isRaidType bool) *cms.FDgMainCategoryRow {
	for _, mainCatRow := range cms.DgMainCategoryPackArr {
		for _, row := range mainCatRow.DgMainCategoryNoRows {
			if cms.IsRaidTypeDgMain(row) == isRaidType {
				return row
			}
		}
	}
	return nil
}
*/
