package main

// FS1: 이전 프로젝트의 테스트 코드. 주석 처리된 패키지 의존으로 전체 주석 처리. 차후 복원 예정.

/*

import (
	"fmt"
	"fs1/botm/kaiju"
	"fs1/cms"
	"fs1/common/color"
	"fs1/common/container"
	"fs1/common/random"
	"fs1/common/timeop"
	"fs1/lobbyd/gconf"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world/wmail"
	"fs1/proto/co"
	"reflect"
	"testing"
	"time"
)

func TestMailStatus(t *testing.T) {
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

	rollbackArr, rollbackMap := prepareMailCmsData()
	defer restoreMailCms(rollbackArr, rollbackMap)

	k.ReqStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
	}

	myMailbox := k.Store().Mailbox

	cnt := getMailCountByState(myMailbox, cms.MailStateCreated, true)
	if cnt != 2 {
		t.Fatalf(color.Red("mail create count mismatch: %d != 2"), cnt)
	}
}

func TestMailCapacity(t *testing.T) {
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

	// get gm mails
	k.MailStatus()
	tryClearMailbox(k)
	k.Logout()
	wdb.GetDbe().Modify("DELETE FROM mails WHERE user_id = ?", k.UserId())
	wdb.GetDbe().Modify("DELETE FROM mail_histories WHERE user_id = ?", k.UserId())

	rollbackArr, rollbackMap := prepareMailCmsData()
	defer restoreMailCms(rollbackArr, rollbackMap)

	for i := 0; i < gconf.MailConfig.Capacity; i++ {
		mailNo := int32(77777)
		insertMailRecord(k.UserId(), wmail.GenId(), mailNo)
	}

	k, _ = prepareDevCloneToPlay(k)

	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
	}

	myMailbox := k.Store().Mailbox

	if _, ok := myMailbox.Mails.Get(88888); ok {
		t.Fatal(color.Red("invalid mail is sent"))
	}
	if _, ok := myMailbox.Mails.Get(99999); ok {
		t.Fatal(color.Red("invalid mail is sent"))
	}

	if !myMailbox.MoreMailsAvailable {
		t.Fatal(color.Red("There should be more available mails"))
	}

	cnt := getMailCountByState(myMailbox, cms.MailStateCreated, true)
	if cnt != int(cms.MailboxSize) {
		t.Fatal(color.Red("mail create count mismatch: %d != %d"), cnt, cms.MailboxSize)
	}

	maxLoopCnt := gconf.MailConfig.Capacity - int(cms.MailboxSize) - 1
	for receiveCnt := 0; receiveCnt < maxLoopCnt; {
		for elem := myMailbox.Mails.Back(); elem != nil; elem = elem.Prev() {
			mail := elem.Value
			if receiveCnt >= maxLoopCnt {
				break
			}
			k.ReqMailReceiveItems(mail.MailId)
			if k.GetLastErr() != nil {
				t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
			}
			receiveCnt++
		}
		k.ReqMailDelete()
		if k.GetLastErr() != nil {
			t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
		}
		if !myMailbox.MoreMailsAvailable {
			t.Fatal(color.Red("There should be more available mails"))
		}
	}
	mail := kaiju.PickFirstMail(k)
	k.ReqMailReceiveItems(mail.MailId)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
	}
	k.ReqMailDelete()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
	}
	if myMailbox.MoreMailsAvailable {
		t.Fatal(color.Red("There should be no more available mails"))
	}
}

func TestMailReceiveItems(t *testing.T) {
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

	rollbackArr, rollbackMap := prepareMailCmsData()
	defer restoreMailCms(rollbackArr, rollbackMap)

	k.ReqStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
	}

	myMailbox := k.Store().Mailbox

	cnt := getMailCountByState(myMailbox, cms.MailStateCreated, true)
	if cnt != 2 {
		t.Fatalf(color.Red("mail create count mismatch: %d != 2"), cnt)
	}

	for elem := myMailbox.Mails.Back(); elem != nil; elem = elem.Prev() {
		mail := elem.Value
		if len(mail.AttachedItems) == 0 {
			t.Fatal(color.Red("empty attached mail items"))
		}

		beforeCounts := make(map[cms.FItemNo]int)
		for _, item := range mail.AttachedItems {
			beforeCounts[item.Row.No] += k.CountItem(item.Row.No)
		}

		k.ReqMailReceiveItems(mail.MailId)
		if k.GetLastErr() != nil {
			t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
		}

		retState := mail.State
		if retState != cms.MailStateRewarded {
			t.Fatalf(color.Red("Mail state mismatch after receiving items: %s != %s"), retState.String(), cms.MailStateRewarded.String())
		}

		afterCounts := make(map[cms.FItemNo]int)
		for _, item := range mail.AttachedItems {
			afterCounts[item.Row.No] += k.CountItem(item.Row.No)
		}

		for _, item := range mail.AttachedItems {
			if beforeCounts[item.Row.No]+int(item.Amount) != afterCounts[item.Row.No] {
				t.Fatalf(color.Red("Received item count mismatch for itemNo (%d)"), item.Row.No)
			}
		}
	}
}

func TestMailReceiveAllItems(t *testing.T) {
	rollbackArr, rollbackMap := prepareMailCmsData()
	defer restoreMailCms(rollbackArr, rollbackMap)

	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	// get gm mails
	k.MailStatus()

	myMailbox := k.Store().Mailbox

	cnt := getMailCountByState(myMailbox, cms.MailStateCreated, true)

	k.ReqMailReceiveAllItems()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
	}

	cnt2 := getMailCountByState(myMailbox, cms.MailStateRewarded, true)
	if cnt != cnt2 {
		t.Fatalf(color.Red("Mail count mismatch after receiving all items: %d != %d"), cnt, cnt2)
	}
}

func TestMailDelete(t *testing.T) {
	rollbackArr, rollbackMap := prepareMailCmsData()
	defer restoreMailCms(rollbackArr, rollbackMap)

	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	// get gm mails
	k.MailStatus()

	myMailbox := k.Store().Mailbox

	for elem := myMailbox.Mails.Back(); elem != nil; elem = elem.Prev() {
		mail := elem.Value

		t.Logf("%v account: %d | mail id %d | mail state %v | mail body: %v | items: %v", nowString(),
			k.AccountId(), mail.MailId, mail.State,
			kaiju.GetMailBody(mail), len(mail.AttachedItems))

		k.ReqMailReceiveItems(mail.MailId)
		if k.GetLastErr() != nil {
			t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
		}
	}

	k.ReqMailDelete()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
	}

	if k.Store().Mailbox.MoreMailsAvailable {
		t.Fatal(color.Red("There should be no more available mails"))
	}

	leftCnt := getMailCountByState(k.Store().Mailbox, cms.MailStateDeleted, false)
	if leftCnt != 0 {
		t.Fatalf(color.Red("mail is not deleted: %d left"), leftCnt)
	}
}

func TestMailDailyRefresh(t *testing.T) {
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

	// get gm mails
	k.MailStatus()
	tryClearMailbox(k)
	k.Logout()
	wdb.GetDbe().Modify("DELETE FROM mails WHERE user_id = ?", k.UserId())
	wdb.GetDbe().Modify("DELETE FROM mail_histories WHERE user_id = ?", k.UserId())

	rollbackArr, rollbackMap := prepareMailCmsData()
	defer restoreMailCms(rollbackArr, rollbackMap)

	k, _ = prepareDevCloneToPlay(k)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
	}

	myMailbox := k.Store().Mailbox

	// ReqMailStatus (called in ReqStatus) 에서 2개 발송
	retCnt := getMailCountByState(myMailbox, cms.MailStateCreated, true)
	if retCnt != 2 {
		t.Fatalf(color.Red("mail box mismatch %d != 2"), retCnt)
	}

	// 이미 발송된 메일들은 재발송되면 안됨
	k.ContinueOnNoError(func() { k.MailStatus() })
	retCnt = getMailCountByState(myMailbox, cms.MailStateCreated, true)
	if retCnt != 2 {
		t.Fatalf(color.Red("mail box mismatch %d != 2"), retCnt)
	}

	// 삭제후 재발송 여부 확인하기
	for elem := myMailbox.Mails.Back(); elem != nil; elem = elem.Prev() {
		mail := elem.Value
		k.ContinueOnNoError(func() { k.ReqMailReceiveItems(mail.MailId) })
	}
	k.ContinueOnNoError(func() { k.ReqMailDelete() })
	k.ContinueOnNoError(func() { k.MailStatus() })
	retCnt = getMailCountByState(myMailbox, cms.MailStateDeleted, false)
	if retCnt != 0 {
		t.Fatalf(color.Red("mail is not deleted: %d left"), retCnt)
	}

	k.Logout()
	if err := modifySentTimeOfMailRecord(k.UserId(), 99999, time.Now().AddDate(0, 0, -2)); err != nil {
		t.Fatal(color.Red("modifying delete time of mail record failed."))
	}

	k.DevLogin(k.DevAccount(), k.DevPassword())
	k.ReqStatus()

	myMailbox = k.Store().Mailbox

	retCnt = getMailCountByState(myMailbox, cms.MailStateCreated, true)
	if retCnt != 1 {
		t.Fatal(color.Red("daily mail is not sent"))
	}

	skipNos := []cms.FMailNo{88888}
	// don't touch mails of real cms data
	for _, mailRow := range rollbackArr {
		skipNos = append(skipNos, mailRow.No)
	}
	wdb.MoveDeletedSystemMailsWithSkipNos(skipNos)

	cnt, err := countMailHistory(k.UserId())
	if err != nil {
		t.Fatal(color.Red("couting records of the mail_history table failed."))
	}
	if cnt != 1 {
		t.Fatalf("failed dat moving deleted mail from mails to mail_histories.")
	}

	k.MailStatus()
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
	}

	retCnt = getMailCountByState(myMailbox, cms.MailStateDeleted, true)
	if retCnt != 0 {
		t.Fatal(color.Red("Moving deleted mail failed."))
	}
}

func TestShopMail(t *testing.T) {
	oldCacheEnabled := gconf.CacheEnabled
	gconf.CacheEnabled = false
	gconf.CheatBypassConsumeAd.Store(true)
	gconf.CheatBypassConsumeCash.Store(true)
	defer func() {
		gconf.CacheEnabled = oldCacheEnabled
		gconf.CheatBypassConsumeAd.Store(false)
		gconf.CheatBypassConsumeCash.Store(false)
	}()

	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	startEntry := kaiju.PickShopEntryToBuyStartLinkedToMailbox(k)
	if startEntry == nil {
		// no start entry to buy
		return
	}

	t.Run(fmt.Sprintf("TestShopMail-%d", startEntry.Row.No), func(t *testing.T) {
		testShopMailEntry(t, k, startEntry)
	})

	for {
		nextEntry := kaiju.PickShopEntryToBuyNextLinkedToMailbox(k, startEntry)
		if nextEntry == nil {
			break
		}

		t.Run(fmt.Sprintf("TestShopMail-%d", nextEntry.Row.No), func(t *testing.T) {
			testShopMailEntry(t, k, nextEntry)
		})

		startEntry = nextEntry
	}

	k2, err := prepareDevCloneToPlay(k)
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	k2Mailbox := k2.Store().Mailbox
	if k2Mailbox.Mails.Len() != 1 {
		t.Fatalf(color.Red("shop mail count %d != 1"), k2Mailbox.Mails.Len())
	}
	if err := hasMailShopGoods(kaiju.PickFirstMail(k2), startEntry); err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
}

func TestGmMail(t *testing.T) {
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

	tryClearMailbox(k)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Failed to clear mailbox: %v"), k.GetLastErr())
	}

	headers := []co.FLocalText{
		{Locale: "ko", Content: "GM 메일 제목"},
		{Locale: "en", Content: "GM Mail Title"},
	}
	bodies := []co.FLocalText{
		{Locale: "ko", Content: "GM 메일 본문"},
		{Locale: "en", Content: "GM Mail Body"},
	}
	items := []co.FStackDropItem{
		{No: cms.ItemNoGold, Amount: 10000},
		{No: cms.ItemNoCrystal, Amount: 1000},
		{No: cms.ItemNoDarkEnergy, Amount: 200},
	}

	if err := wmail.SendGmMailWithLocalText(k.UserId(), headers, bodies, items,
		time.Now().Add(-time.Minute), timeop.ReasonableEndDate); err != nil {
		t.Fatalf(color.Red("Failed to broadcast GM mail: %v"), err)
	}

	testGmMail := &genv.FGmMail{
		HeaderTexts: headers,
		BodyTexts:   bodies,
		DbItems:     items,
		UseTextNo:   false,
	}

	testGmMail.ConfItems = container.TransformSlice(testGmMail.DbItems,
		func(item co.FStackDropItem) *gconf.FItem {
			return &gconf.FItem{
				Row:    cms.Item[item.No],
				Amount: int(item.Amount),
			}
		})

	if err := checkInAndValidateNewGmMail(k, testGmMail, t); err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	k2, _ := prepareDevToPlay()
	if !gKeepTestDb {
		defer removeKaijuFromDb(k2)
	}
	tryClearMailbox(k2)
	if k2.GetLastErr() != nil {
		t.Fatalf(color.Red("Failed to clear mailbox: %v"), k2.GetLastErr())
	}

	if err := wmail.SendGmMailWithLocalText(k2.UserId(), headers, bodies, items,
		time.Now().Add(-time.Minute), timeop.ReasonableEndDate); err != nil {
		t.Fatalf(color.Red("Failed to broadcast GM mail: %v"), err)
	}

	k2.CheckInStatus()

	k3, err := prepareDevCloneToPlay(k2)
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	if err := validateNewGmMail(k3, testGmMail, t); err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
}

func TestGmMailWithTextNo(t *testing.T) {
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

	tryClearMailbox(k)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Failed to clear mailbox: %v"), k.GetLastErr())
	}

	items := []co.FStackDropItem{
		{No: cms.ItemNoGold, Amount: 10000},
		{No: cms.ItemNoCrystal, Amount: 1000},
		{No: cms.ItemNoDarkEnergy, Amount: 200},
	}

	testGmMail := &genv.FGmMail{
		HeaderTextRow: cms.Text[1],
		BodyTextRow:   cms.Text[2],
		DbItems:       items,
		UseTextNo:     true,
	}

	testGmMail.ConfItems = container.TransformSlice(testGmMail.DbItems,
		func(item co.FStackDropItem) *gconf.FItem {
			return &gconf.FItem{
				Row:    cms.Item[item.No],
				Amount: int(item.Amount),
			}
		})

	htn := testGmMail.HeaderTextRow.No
	btn := testGmMail.BodyTextRow.No
	if err := wmail.SendGmMailWithTextNo(k.UserId(), htn, btn, items,
		time.Now().Add(-time.Minute), timeop.ReasonableEndDate); err != nil {
		t.Fatalf(color.Red("Failed to broadcast GM mail: %v"), err)
	}

	if err := checkInAndValidateNewGmMail(k, testGmMail, t); err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	k2, _ := prepareDevToPlay()
	if !gKeepTestDb {
		defer removeKaijuFromDb(k2)
	}
	tryClearMailbox(k2)
	if k2.GetLastErr() != nil {
		t.Fatalf(color.Red("Failed to clear mailbox: %v"), k2.GetLastErr())
	}

	if err := wmail.SendGmMailWithTextNo(k2.UserId(), htn, btn, items,
		time.Now().Add(-time.Minute), timeop.ReasonableEndDate); err != nil {
		t.Fatalf(color.Red("Failed to broadcast GM mail: %v"), err)
	}

	k2.CheckInStatus()

	k3, err := prepareDevCloneToPlay(k2)
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	if err := validateNewGmMail(k3, testGmMail, t); err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
}

func TestGmBroadcastMailWithTextNo(t *testing.T) {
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

	tryClearMailbox(k)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Failed to clear mailbox: %v"), k.GetLastErr())
	}

	items := []co.FStackDropItem{
		{No: cms.ItemNoGold, Amount: 10000},
		{No: cms.ItemNoCrystal, Amount: 1000},
		{No: cms.ItemNoDarkEnergy, Amount: 200},
	}

	testGmMail := &genv.FGmMail{
		HeaderTextRow: cms.Text[3],
		BodyTextRow:   cms.Text[4],
		DbItems:       items,
		UseTextNo:     true,
	}

	testGmMail.ConfItems = container.TransformSlice(testGmMail.DbItems,
		func(item co.FStackDropItem) *gconf.FItem {
			return &gconf.FItem{
				Row:    cms.Item[item.No],
				Amount: int(item.Amount),
			}
		})

	htn := testGmMail.HeaderTextRow.No
	btn := testGmMail.BodyTextRow.No
	if err := wmail.BroadcastGmMailWithTextNo(htn, btn, items,
		time.Now().Add(-time.Minute), timeop.ReasonableEndDate); err != nil {
		t.Fatalf(color.Red("Failed to broadcast GM mail: %v"), err)
	}

	defer wdb.GetDbe().Modify("DELETE FROM gm_mails WHERE user_id = 0 AND header_text_no = ?",
		testGmMail.HeaderTextRow.No)

	if err := checkInAndValidateNewGmMail(k, testGmMail, t); err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	k2, _ := prepareDevToPlay()
	if !gKeepTestDb {
		defer removeKaijuFromDb(k2)
	}
	tryClearMailbox(k2)
	if k2.GetLastErr() != nil {
		t.Fatalf(color.Red("Failed to clear mailbox: %v"), k2.GetLastErr())
	}

	if err := wmail.BroadcastGmMailWithTextNo(htn, btn, items,
		time.Now().Add(-time.Minute), timeop.ReasonableEndDate); err != nil {
		t.Fatalf(color.Red("Failed to broadcast GM mail: %v"), err)
	}

	k2.CheckInStatus()

	k3, err := prepareDevCloneToPlay(k2)
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	if err := validateNewGmMail(k3, testGmMail, t); err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
}

func TestGmBroadcastExpiredMail(t *testing.T) {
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

	tryClearMailbox(k)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Failed to clear mailbox: %v"), k.GetLastErr())
	}

	items := []co.FStackDropItem{
		{No: cms.ItemNoGold, Amount: 10000},
		{No: cms.ItemNoCrystal, Amount: 1000},
		{No: cms.ItemNoDarkEnergy, Amount: 200},
	}

	testGmMail := &genv.FGmMail{
		HeaderTextRow: cms.Text[3],
		BodyTextRow:   cms.Text[4],
	}

	startTime := time.Now().Add(-48 * time.Hour)
	expireTime := time.Now().Add(-24 * time.Hour) // 이미 만료된 메일
	htn := testGmMail.HeaderTextRow.No
	btn := testGmMail.BodyTextRow.No

	if err := wmail.BroadcastGmMailWithTextNo(htn, btn, items, startTime, expireTime); err != nil {
		t.Fatalf(color.Red("Failed to broadcast GM mail: %v"), err)
	}

	defer wdb.GetDbe().Modify("DELETE FROM gm_mails WHERE user_id = 0 AND header_text_no = ?",
		testGmMail.HeaderTextRow.No)

	k.ContinueOnNoError(func() { k.CheckInStatus() })
	k.ContinueOnNoError(func() { k.MailStatus() })
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
	}

	mail := kaiju.PickFirstMail(k)
	if mail != nil {
		t.Logf("%v account: %d | mail id %d | mail state %v | mail body: %v | items: %v", nowString(),
			k.AccountId(), mail.MailId, mail.State, kaiju.GetMailBody(mail), len(mail.AttachedItems))
		t.Fatal(color.Red("Expired GM mail should not be sent."))
	}

}

func testShopMailEntry(t *testing.T, k *kaiju.FKaiju, entry *genv.FShopEntry) {
	myMailbox := k.Store().Mailbox

	tryClearMailbox(k)
	k.ContinueOnNoError(func() { k.ShopBuy(entry, 1) })
	k.ContinueOnNoError(func() { k.MailStatus() })

	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("shop buy failed: %v"), k.GetLastErr())
	}

	if myMailbox.Mails.Len() != 1 {
		t.Fatalf(color.Red("shop mail count %d != 1"), myMailbox.Mails.Len())
	}

	if err := hasMailShopGoods(kaiju.PickFirstMail(k), entry); err != nil {
		t.Fatalf(color.Red("%v"), err)
	}
}

func tryClearMailbox(k *kaiju.FKaiju) error {
	myMailbox := k.Store().Mailbox
	if myMailbox == nil {
		return fmt.Errorf("no mailbox")
	}
	if getMailCountByState(myMailbox, cms.MailStateCreated, true) > 0 {
		k.ContinueOnNoError(func() { k.ReqMailReceiveAllItems() })
		k.ContinueOnNoError(func() { k.ReqMailDelete() })
		return k.GetLastErr()
	}
	return nil
}

func hasMailShopGoods(mail *genv.FMailEx, entry *genv.FShopEntry) error {
	if len(mail.AttachedItems) != len(entry.Row.ShopGoodsPackNoRow.ShopGoodsNoRows) {
		return fmt.Errorf("mail item count mismatch %d != %d",
			len(mail.AttachedItems), len(entry.Row.ShopGoodsPackNoRow.ShopGoodsNoRows))
	}

	for i, item := range mail.AttachedItems {
		goodsRow := entry.Row.ShopGoodsPackNoRow.ShopGoodsNoRows[i]
		if item.Row.No != goodsRow.ItemNo {
			return fmt.Errorf("mail item no mismatch %d != %d", item.Row.No, goodsRow.ItemNo)
		}
		if item.Amount != int(goodsRow.ItemAmount) {
			return fmt.Errorf("mail item amount mismatch %d != %d", item.Amount, goodsRow.ItemAmount)
		}
	}

	return nil
}

func prepareMailCmsData() ([]*cms.FMailRow, map[cms.FMailNo]*cms.FMailRow) {
	// Keep original mail cms data
	rollbackArr := make([]*cms.FMailRow, 0)
	rollbackMap := make(map[cms.FMailNo]*cms.FMailRow)
	rollbackArr = append(rollbackArr, cms.MailArr...)
	for key, value := range cms.Mail {
		rollbackMap[key] = value
	}

	// Replace mail cms table with test data
	cms.MailArr = make([]*cms.FMailRow, 0)
	cms.Mail = make(map[cms.FMailNo]*cms.FMailRow)

	curTime := time.Now()
	dayBefore := curTime.Add(-24 * time.Hour)
	dayAfter := curTime.Add(24 * time.Hour)

	testRow0 := &cms.FMailRow{
		No:                  77777,
		MailTitleTextNo:     1,
		MailDescTextNo:      2,
		MailSendDate:        dayBefore,
		MailSendExpireDate:  dayBefore,
		DailyRefresh:        false,
		MailRewardPackNo:    cms.MailRewardPackArr[0].No,
		MailRewardPackNoRow: cms.MailRewardPackArr[0],
	}
	testRow1 := &cms.FMailRow{
		No:                  88888,
		MailTitleTextNo:     1,
		MailDescTextNo:      2,
		MailSendDate:        dayBefore,
		MailSendExpireDate:  dayAfter,
		DailyRefresh:        false,
		MailRewardPackNo:    cms.MailRewardPackArr[0].No,
		MailRewardPackNoRow: cms.MailRewardPackArr[0],
	}
	testRow2 := &cms.FMailRow{
		No:                  99999,
		MailTitleTextNo:     1,
		MailDescTextNo:      2,
		MailSendDate:        dayBefore,
		MailSendExpireDate:  dayAfter,
		DailyRefresh:        true,
		MailRewardPackNo:    cms.MailRewardPackArr[0].No,
		MailRewardPackNoRow: cms.MailRewardPackArr[0],
	}
	cms.MailArr = append(cms.MailArr, testRow0, testRow1, testRow2)
	cms.Mail[testRow0.No] = testRow0
	cms.Mail[testRow1.No] = testRow1
	cms.Mail[testRow2.No] = testRow2

	return rollbackArr, rollbackMap
}

func restoreMailCms(rollbackArr []*cms.FMailRow, rollbackMap map[cms.FMailNo]*cms.FMailRow) {
	cms.MailArr = make([]*cms.FMailRow, 0)
	cmsMail := make(map[cms.FMailNo]*cms.FMailRow)

	cms.MailArr = append(cms.MailArr, rollbackArr...)
	for key, value := range rollbackMap {
		cmsMail[key] = value
	}
}

// getMailCountByState는 주어진 메일박스에서 특정 상태(refState)와 일치하는 메일의 수를 셈.
// match가 true이면 refState와 일치하는 메일의 수를 셈.
// match가 false이면 refState와 일치하지 않는 메일의 수를 셈.
func getMailCountByState(mailbox *genv.FMailbox, refState cms.EMailState, match bool) int {
	cnt := 0
	for elem := mailbox.Mails.Front(); elem != nil; elem = elem.Next() {
		mail := elem.Value
		// match가 true이면 refState와 일치하는 메일을 세고,
		// 그렇지 않으면 refState와 일치하지 않는 메일을 셈.
		if (mail.State == refState) == match {
			cnt++
		}
	}
	return cnt
}

func countMailHistory(userId cms.FUserId) (int, error) {
	const query = `SELECT COUNT(*) AS record_count FROM mail_histories WHERE user_id = ?;`
	var cnt int

	err := wdb.GetDbe().QueryRow(query, userId).Scan(&cnt)
	if err != nil {
		return 0, err
	}

	return cnt, nil
}

func checkInAndValidateNewGmMail(k *kaiju.FKaiju, gmMail *genv.FGmMail, t *testing.T) error {
	k.ContinueOnNoError(func() { k.CheckInStatus() })
	k.ContinueOnNoError(func() { k.MailStatus() })
	if k.GetLastErr() != nil {
		return fmt.Errorf("check in and mail status: %v", k.GetLastErr())
	}

	status := k.GetLastCheckInStatus()
	if !status.RefreshMail {
		return fmt.Errorf("refresh mail should be true")
	}

	return validateNewGmMail(k, gmMail, t)
}

func validateNewGmMail(k *kaiju.FKaiju, gmMail *genv.FGmMail, t *testing.T) error {
	if !hasGmMail(k, gmMail, t) {
		return fmt.Errorf("no GM mail")
	}

	beforeAmount := make([]int, len(gmMail.DbItems))
	for i, item := range gmMail.DbItems {
		beforeAmount[i] = k.CountItem(item.No)
	}

	mail := kaiju.PickFirstMail(k)
	k.ReqMailReceiveItems(mail.MailId)
	if k.GetLastErr() != nil {
		return fmt.Errorf("failed to receive mail: %v", k.GetLastErr())
	}

	afterAmount := make([]int, len(gmMail.DbItems))
	for i, item := range gmMail.DbItems {
		afterAmount[i] = k.CountItem(item.No)
		if afterAmount[i] != beforeAmount[i]+int(item.Amount) {
			return fmt.Errorf("received item count mismatch for itemNo (%d): %d != %d",
				item.No, afterAmount[i], beforeAmount[i]+int(item.Amount))
		}
	}

	return tryClearMailbox(k)
}

func hasGmMail(k *kaiju.FKaiju, gmMail *genv.FGmMail, t *testing.T) bool {
	mail := kaiju.PickFirstMail(k)
	if mail == nil {
		return false
	}

	t.Logf("%v account: %d | mail id %d | mail state %v | mail body: %v | items: %v", nowString(),
		k.AccountId(), mail.MailId, mail.State, kaiju.GetMailBody(mail), len(mail.AttachedItems))

	if gmMail.UseTextNo {
		if mail.HeaderTextNo != gmMail.HeaderTextRow.No {
			return false
		}
		if mail.BodyTextNo != gmMail.BodyTextRow.No {
			return false
		}
	} else {
		if !reflect.DeepEqual(mail.HeaderLocalTexts, gmMail.HeaderTexts) {
			return false
		}

		if !reflect.DeepEqual(mail.BodyLocalTexts, gmMail.BodyTexts) {
			return false
		}

		if !reflect.DeepEqual(mail.AttachedItems, gmMail.ConfItems) {
			return false
		}
	}

	return true
}

func insertMailRecord(userId cms.FUserId, mail_id cms.FMailId, mail_no int32) error {
	const query string = `
		INSERT INTO mails(user_id, mail_id, origin_no, state, sent_dt) 
		VALUES(?, ?, ?, ?, ?)
	`
	curTime := time.Now()
	return wdb.GetDbe().ModifySingle(query, userId, mail_id, mail_no, cms.MailStateCreated, curTime)
}

func modifySentTimeOfMailRecord(userId cms.FUserId, mailNo cms.FMailNo, sentTime time.Time) error {
	const query string = `UPDATE mails SET sent_dt = ? WHERE user_id = ? AND mail_origin = 0 AND origin_no = ?`
	return wdb.GetDbe().ModifySingle(query, sentTime, userId, mailNo)
}

*/