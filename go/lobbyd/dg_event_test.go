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

func TestDgEventEnter(t *testing.T) {
	oldCacheEnabled := gconf.CacheEnabled
	gconf.CacheEnabled = false
	defer func() {
		gconf.CacheEnabled = oldCacheEnabled
	}()

	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	evtTemplPackNo, evtCatRow := pickDgEvt(t, false)
	if evtTemplPackNo == cms.EventTemplatePackNoInvalid {
		return
	}

	evtCatNo := evtCatRow.No
	kaiju.CheatToUnlock(k, cms.GetDgEventUnlockRow(evtTemplPackNo))
	k.ContinueOnNoError(func() { k.TrackStatus() })
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
	}

	costItem := cms.DgEventCategory[evtCatNo].ItemTicketNoRow.TicketItemNo
	k.CheatItem(costItem, 1)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("cheat/item inc req failed: %v"), k.GetLastErr())
	}

	k.ReqDgEnterEvent(evtTemplPackNo, evtCatNo, 1)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Enter failed at dg event category %d: %v"), evtCatNo, k.GetLastErr())
	}

	evt := k.Store().Track.GetDungeon(evtTemplPackNo, evtCatNo)
	if evt == nil {
		t.Fatalf(color.Red("no dg event found: %d, %d"), evtTemplPackNo, evtCatNo)
	}
	if evtCatNo != evt.EvtCategoryRow.No {
		t.Fatalf(color.Red("dg event mismatch: %d != %d"), evtCatNo, evt.EvtCategoryRow.No)
	}
}

func TestDgEventWinLose(t *testing.T) {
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

	evtTemplPackNo, evtCatRow := pickDgEvt(t, false)
	if evtTemplPackNo == cms.EventTemplatePackNoInvalid {
		return
	}

	evtCatNo := evtCatRow.No
	k.ContinueOnNoError(func() { kaiju.CheatToUnlock(k, cms.GetDgEventUnlockRow(evtTemplPackNo)) })
	k.ReqStatus()

	costItem := evtCatRow.ItemTicketNoRow.TicketItemNo
	countInit := k.CountItem(costItem)
	expectedCnt := int(evtCatRow.ItemTicketNoRow.MaxTicketAmount)
	if countInit != expectedCnt {
		t.Fatalf(color.Red("ticket count mismatch %d != %d"), countInit, expectedCnt)
	}

	// 이벤트 던전에서 step은 enter에서만 지정하고 win이 반복적으로 수행되도 유지된다.
	k.ReqDgEnterEvent(evtTemplPackNo, evtCatNo, 1)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Enter failed at dg event%d: %v"), evtCatNo, k.GetLastErr())
	}

	countAfter := k.CountItem(costItem)
	if countAfter != expectedCnt {
		t.Fatalf(color.Red("ticket count mismatch %d != %d"), countAfter, expectedCnt)
	}

	for i := 0; i < expectedCnt; {
		k.ReqDgWinEvent(evtTemplPackNo, evtCatNo)
		if k.GetLastErr() != nil {
			t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
		}

		evt := k.Store().Track.GetDungeon(evtTemplPackNo, evtCatNo)
		if evt == nil {
			t.Fatal(color.Red("no dg event found"))
		}

		if evt.CurrentStageRow == nil {
			i += 1
		}
		countAfter = k.CountItem(costItem)
		if countAfter != expectedCnt-i {
			t.Fatalf(color.Red("cost item count %d != %d"), countAfter, expectedCnt-i-1)
		}

		if i < expectedCnt {
			if evt.CurrentStageRow == nil {
				k.ReqDgEnterEvent(evtTemplPackNo, evtCatNo, evt.HighestStep+1)
				if k.GetLastErr() != nil {
					t.Fatalf(color.Red("Enter failed at dg event%d: %v"), evtCatNo, k.GetLastErr())
				}
			}
		}
	}

	countAfter = k.CountItem(costItem)
	if countAfter != 0 {
		t.Fatalf(color.Red("cost item count %d != 0"), countAfter)
	}

	k.ReqDgWinEvent(evtTemplPackNo, evtCatNo)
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

	k2.ContinueOnNoError(func() { kaiju.CheatToUnlock(k2, cms.GetDgEventUnlockRow(evtTemplPackNo)) })
	k2.ReqStatus()

	costAmount := 2
	k2.CheatItem(costItem, costAmount)
	if k2.GetLastErr() != nil {
		t.Fatalf(color.Red("cheat/item inc req failed: %v"), k2.GetLastErr())
	}

	evt2 := k2.Store().Track.GetDungeon(evtTemplPackNo, evtCatNo)
	if evt2 == nil {
		t.Fatalf(color.Red("no dg event found: %d, %d"), evtTemplPackNo, evtCatNo)
	}
	step := evt2.CurCombatStep

	k2.ReqDgEnterEvent(evtTemplPackNo, evtCatNo, step)
	if k2.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k2.GetLastErr())
	}

	k2.ReqDgWinEvent(evtTemplPackNo, evtCatNo)
	if k2.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k2.GetLastErr())
	}

	evt := k2.Store().Track.GetDungeon(evtTemplPackNo, evtCatNo)
	if evt.CurrentStageRow == nil {
		k2.ReqDgEnterEvent(evtTemplPackNo, evtCatNo, evt.HighestStep+1)
		if k2.GetLastErr() != nil {
			t.Fatalf(color.Red("Call status: %v"), k2.GetLastErr())
		}
	}

	k2.ReqDgLoseEvent(evtTemplPackNo, evtCatNo)
	if k2.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k2.GetLastErr())
	}
}

func TestDgEventRaid(t *testing.T) {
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

	evtTemplPackNo, evtCatRow := pickDgEvt(t, true)
	if evtTemplPackNo == cms.EventTemplatePackNoInvalid {
		return
	}

	evtCatNo := evtCatRow.No
	k.ContinueOnNoError(func() { kaiju.CheatToUnlock(k, cms.GetDgEventUnlockRow(evtTemplPackNo)) })
	k.ReqStatus()

	costItem := evtCatRow.ItemTicketNoRow.TicketItemNo
	k.CheatItem(costItem, 2)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("cheat/item inc req failed: %v"), k.GetLastErr())
	}

	k.ReqDgEnterEventRaid(evtTemplPackNo, evtCatNo)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Enter failed at dg event%d: %v"), evtCatNo, k.GetLastErr())
	}

	k.ReqDgEndEventRaid(evtTemplPackNo, evtCatNo, 2, 1000)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
	}

	evt := k.Store().Track.GetDungeon(evtTemplPackNo, evtCatNo)
	if evt == nil {
		t.Fatal(color.Red("no dg event found"))
	}
	if evt.Score.HighestLv != 2 || evt.Score.HighestScore != 1000 {
		t.Fatalf("Invalid dg event raid score")
	}

	k.ReqDgEnterEventRaid(evtTemplPackNo, evtCatNo)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Enter failed at dg event%d: %v"), evtCatNo, k.GetLastErr())
	}

	k.ReqDgEndEventRaid(evtTemplPackNo, evtCatNo, 1, 999)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
	}

	evt = k.Store().Track.GetDungeon(evtTemplPackNo, evtCatNo)
	if evt == nil {
		t.Fatal(color.Red("no dg event found"))
	}
	if evt.Score.HighestLv != 2 || evt.Score.HighestScore != 1000 {
		t.Fatalf("Invalid dg event raid score")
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

	k2.ContinueOnNoError(func() { kaiju.CheatToUnlock(k2, cms.GetDgEventUnlockRow(evtTemplPackNo)) })
	k2.ReqStatus()

	evt2 := k2.Store().Track.GetDungeon(evtTemplPackNo, evtCatNo)
	if evt2 == nil {
		t.Fatalf("no dg event found: %d", evtCatNo)
	}

	if evt2.Score.HighestScore != evt.Score.HighestScore {
		t.Fatalf(color.Red("highest score mismatch: %d != %d"), evt2.Score.HighestScore, evt.Score.HighestScore)
	}
}

func TestDgEventSweep(t *testing.T) {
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

	evtTemplPackNo, evtCatRow := pickDgEvt(t, false)
	if evtTemplPackNo == cms.EventTemplatePackNoInvalid {
		return
	}

	evtCatNo := evtCatRow.No
	k.ContinueOnNoError(func() { kaiju.CheatToUnlock(k, cms.GetDgEventUnlockRow(evtTemplPackNo)) })
	k.ReqStatus()

	costItem := evtCatRow.ItemTicketNoRow.TicketItemNo
	k.CheatItem(costItem, 3)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("cheat/item inc req failed: %v"), k.GetLastErr())
	}

	step := int32(1)
	if cms.IsRaidTypeDgEvent(evtCatRow) {
		k.ReqDgEnterEventRaid(evtTemplPackNo, evtCatNo)
		if k.GetLastErr() != nil {
			t.Fatalf(color.Red("Enter failed at dg event%d: %v"), evtCatNo, k.GetLastErr())
		}
		k.ReqDgEndEventRaid(evtTemplPackNo, evtCatNo, 1, 1000)
		if k.GetLastErr() != nil {
			t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
		}
	} else {
		k.ReqDgEnterEvent(evtTemplPackNo, evtCatNo, step)
		if k.GetLastErr() != nil {
			t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
		}

		evt := k.Store().Track.GetDungeon(evtTemplPackNo, evtCatNo)
		stageCnt := len(evt.CurrentStageRow.DgAreaNoRow.DgStageNoRows)
		for i := 0; i < stageCnt; i++ {
			k.ReqDgWinEvent(evtTemplPackNo, evtCatNo)
			if k.GetLastErr() != nil {
				t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
			}
		}
	}

	k.ReqDgSweepEvent(evtTemplPackNo, evtCatNo, step)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Sweep failed at dg event%d: %v"), evtCatNo, k.GetLastErr())
	}
	k.ReqDgSweepEvent(evtTemplPackNo, evtCatNo, step+1)
	if k.GetLastErr() == nil {
		t.Fatal(color.Red("Sweep must be failed above highest step"))
	}
}

func pickDgEvt(t *testing.T, isRaidType bool) (cms.FEventTemplatePackNo, *cms.FDgEventCategoryRow) {
	for _, packRow := range cms.EventTemplatePackArr {
		if !cms.IsValidRegion(packRow.Regions, gconf.Locale) {
			continue
		}
		if cms.IsEventPlayExpired(packRow) {
			continue
		}
		for _, row := range packRow.EventTemplateNoRows {
			if row.BtnType != cms.EventBtnTypeDgEventPack {
				continue
			}
			evtPackRow := cms.DgEventPack[cms.FDgEventPackNo(row.Value)]
			if evtPackRow == nil {
				t.Fatalf("no event pack row: %d", row.Value)
			}
			for _, evtCatPackRow := range evtPackRow.DgEventCategoryPackNoRows {
				for _, evt := range evtCatPackRow.DgEventCategoryNoRows {
					if cms.IsDgEventPlayExpired(packRow.DgEventTemplateNoRow, evt.DgEventCategoryPackNoRow) {
						continue
					}
					if cms.IsRaidTypeDgEvent(evt) == isRaidType {
						return packRow.No, evt
					}
				}
			}
		}
	}
	return cms.EventTemplatePackNoInvalid, nil
}
*/
