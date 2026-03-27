package main

// FS1: 이전 프로젝트의 테스트 코드. 주석 처리된 패키지 의존으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"fmt"
	"fs1/botm/kaiju"
	"fs1/cms"
	"fs1/common/color"
	"fs1/common/random"
	"fs1/lobbyd/gconf"
	"fs1/lobbyd/wdb"
	"fs1/proto/l2c"
	"slices"
	"testing"
)

func TestAppleLink(t *testing.T) {
	oldCacheEnabled := gconf.CacheEnabled
	gconf.CacheEnabled = false
	gconf.CheatBypassOAuth.Store(true)
	defer func() {
		gconf.CacheEnabled = oldCacheEnabled
		gconf.CheatBypassOAuth.Store(false)
	}()

	if !gconf.SelfJWTConfig.Enabled {
		return
	}

	config := &kaiju.FConfig{
		HttpClient: newTestHttpClient(),
	}

	k := kaiju.New(config)
	k.AppleLogin("apple1234567890")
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

	k.DeleteAccount()
	if k.GetLastErr() != nil {
		t.Fatalf("verify failed: %v", k.GetLastErr())
	}

	k.Logout()
	if k.GetLastErr() != nil {
		t.Fatalf("verify failed: %v", k.GetLastErr())
	}

	k2 := kaiju.New(config)
	k2.GuestLogin()
	if k2.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k2.GetLastErr())
	}

	if !gKeepTestDb {
		defer removeKaijuFromDb(k2)
	}

	k2.ReqStatus()
	if k2.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k2.GetLastErr())
	}

	k2.AppleLink("apple1234567890")
	if k2.GetLastErr() == nil {
		t.Fatal(color.Red("deleted account must be failed with apple link"))
	}
}

func TestGoogleLink(t *testing.T) {
	oldCacheEnabled := gconf.CacheEnabled
	gconf.CacheEnabled = false
	gconf.CheatBypassOAuth.Store(true)
	defer func() {
		gconf.CacheEnabled = oldCacheEnabled
		gconf.CheatBypassOAuth.Store(false)
	}()

	if !gconf.SelfJWTConfig.Enabled {
		return
	}

	config := &kaiju.FConfig{
		HttpClient: newTestHttpClient(),
	}

	k := kaiju.New(config)
	k.GoogleLogin("google1234567890")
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

	k.DeleteAccount()
	if k.GetLastErr() != nil {
		t.Fatalf("verify failed: %v", k.GetLastErr())
	}

	k.Logout()
	if k.GetLastErr() != nil {
		t.Fatalf("verify failed: %v", k.GetLastErr())
	}

	k2 := kaiju.New(config)
	k2.GuestLogin()
	if k2.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k2.GetLastErr())
	}

	if !gKeepTestDb {
		defer removeKaijuFromDb(k2)
	}

	k2.ReqStatus()
	if k2.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k2.GetLastErr())
	}

	k2.GoogleLink("google1234567890")
	if k2.GetLastErr() == nil {
		t.Fatal(color.Red("deleted account must be failed with google link"))
	}
}

func TestUnlikedEmailLoginFailure(t *testing.T) {
	oldCacheEnabled := gconf.CacheEnabled
	gconf.CacheEnabled = false
	gconf.CheatBypassEmailCodeSend.Store(true)
	defer func() {
		gconf.CacheEnabled = oldCacheEnabled
		gconf.CheatBypassEmailCodeSend.Store(false)
	}()

	config := &kaiju.FConfig{
		HttpClient: newTestHttpClient(),
	}

	email := "jaehoon.choi@secondquest.co.kr"

	k := kaiju.New(config)
	k.EmailLogin(email)
	if k.GetLastErr() == nil {
		t.Fatal(color.Red("email login request must be failed with unlinked account"))
	}
}

func TestEmailLink(t *testing.T) {
	oldCacheEnabled := gconf.CacheEnabled
	gconf.CacheEnabled = false
	gconf.CheatBypassEmailCodeSend.Store(true)
	defer func() {
		gconf.CacheEnabled = oldCacheEnabled
		gconf.CheatBypassEmailCodeSend.Store(false)
	}()

	if !gconf.SelfJWTConfig.Enabled {
		t.Skip("selfJWT is disabled")
	}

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

	email := "jaehoon.choi@secondquest.co.kr"
	code := "123456"

	k.EmailLink(email)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
	}

	if err := wdb.UpsertEmailCode(email, code, 0); err != nil {
		t.Fatalf(color.Red("UpertEmailCode failed: %v"), err)
	}

	k.EmailLinkConfirm(email, code)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
	}

	accessToken := k.AccessToken()

	k.Logout()
	if k.GetLastErr() != nil {
		t.Fatalf("verify failed: %v", k.GetLastErr())
	}

	k2 := kaiju.New(config)
	k2.EmailLoginAuto(accessToken)
	if k2.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k2.GetLastErr())
	}

	k2.ReqStatus()
	if k2.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k2.GetLastErr())
	}

	k2.Logout()
	if k2.GetLastErr() != nil {
		t.Fatalf("verify failed: %v", k2.GetLastErr())
	}

	k3 := kaiju.New(config)
	k3.EmailLogin(email)
	if k3.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k3.GetLastErr())
	}

	code2 := "654321"
	if err := wdb.UpsertEmailCode(email, code2, 0); err != nil {
		t.Fatalf(color.Red("UpertEmailCode failed: %v"), err)
	}

	k3.EmailLoginConfirm(email, code2)
	if k3.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k3.GetLastErr())
	}

	k3.ReqStatus()
	if k3.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k3.GetLastErr())
	}
}

func TestChangeEmailLink(t *testing.T) {
	oldCacheEnabled := gconf.CacheEnabled
	gconf.CacheEnabled = false
	gconf.CheatBypassEmailCodeSend.Store(true)
	defer func() {
		gconf.CacheEnabled = oldCacheEnabled
		gconf.CheatBypassEmailCodeSend.Store(false)
	}()

	if !gconf.SelfJWTConfig.Enabled {
		t.Skip("selfJWT is disabled")
	}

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

	email := "jaehoon.choi@secondquest.co.kr"
	code := "123456"

	k.EmailLink(email)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
	}

	if err := wdb.UpsertEmailCode(email, code, 0); err != nil {
		t.Fatalf(color.Red("UpertEmailCode failed: %v"), err)
	}

	k.EmailLinkConfirm(email, code)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
	}

	accessToken1 := k.AccessToken()

	k.Logout()
	if k.GetLastErr() != nil {
		t.Fatalf("verify failed: %v", k.GetLastErr())
	}

	k2 := kaiju.New(config)
	k2.EmailLoginAuto(accessToken1)
	if k2.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k2.GetLastErr())
	}

	k2.ReqStatus()
	if k2.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k2.GetLastErr())
	}

	email2 := "jaehoon.choi02@secondquest.co.kr"
	code2 := "234567"

	k2.EmailLink(email2)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
	}

	if err := wdb.UpsertEmailCode(email2, code2, 0); err != nil {
		t.Fatalf(color.Red("UpertEmailCode failed: %v"), err)
	}

	k2.EmailLinkConfirm(email2, code2)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
	}

	accessToken2 := k2.AccessToken()

	k2.Logout()
	if k2.GetLastErr() != nil {
		t.Fatalf("verify failed: %v", k2.GetLastErr())
	}

	k3 := kaiju.New(config)
	k3.EmailLoginAuto(accessToken1)
	if k3.GetLastErr() == nil {
		t.Fatalf(color.Red("EmailLoginAuto must be failed with wrong access token: %v"), k3.GetLastErr())
	}

	k4 := kaiju.New(config)
	k4.EmailLoginAuto(accessToken2)
	if k4.GetLastErr() != nil {
		t.Fatalf("verify failed: %v", k4.GetLastErr())
	}

	k4.ReqStatus()
	if k4.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k4.GetLastErr())
	}
}

func TestChangeEmailLinkWithExistingEmail(t *testing.T) {
	oldCacheEnabled := gconf.CacheEnabled
	gconf.CacheEnabled = false
	gconf.CheatBypassEmailCodeSend.Store(true)
	defer func() {
		gconf.CacheEnabled = oldCacheEnabled
		gconf.CheatBypassEmailCodeSend.Store(false)
	}()

	if !gconf.SelfJWTConfig.Enabled {
		t.Skip("selfJWT is disabled")
	}

	config := &kaiju.FConfig{
		HttpClient: newTestHttpClient(),
	}

	// 유저 1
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

	email := "t1@secondquest.co.kr"
	code := "123456"

	k.EmailLink(email)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
	}

	if err := wdb.UpsertEmailCode(email, code, 0); err != nil {
		t.Fatalf(color.Red("UpertEmailCode failed: %v"), err)
	}

	k.EmailLinkConfirm(email, code)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
	}

	accessToken1 := k.AccessToken()

	k.Logout()
	if k.GetLastErr() != nil {
		t.Fatalf("verify failed: %v", k.GetLastErr())
	}

	// 유저 2
	k2 := kaiju.New(config)
	k2.DevLogin(random.Alphabet(6), "Pa1234$!")
	if k2.GetLastErr() != nil {
		t.Fatalf(color.Red("login failed: %v"), k2.GetLastErr())
	}

	if !gKeepTestDb {
		defer removeKaijuFromDb(k2)
	}

	k2.ReqStatus()
	if k2.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k2.GetLastErr())
	}

	email2 := "t2@secondquest.co.kr"
	code2 := "234567"

	k2.EmailLink(email2)
	if k2.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k2.GetLastErr())
	}

	if err := wdb.UpsertEmailCode(email2, code2, 0); err != nil {
		t.Fatalf(color.Red("UpertEmailCode failed: %v"), err)
	}

	k2.EmailLinkConfirm(email2, code2)
	if k2.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k2.GetLastErr())
	}

	k2.Logout()
	if k2.GetLastErr() != nil {
		t.Fatalf("verify failed: %v", k2.GetLastErr())
	}

	// 유저 1이 유저 2의 이메일로 링크 시도
	k3 := kaiju.New(config)
	k3.EmailLoginAuto(accessToken1)
	if k3.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k3.GetLastErr())
	}

	k3.ReqStatus()
	if k3.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k3.GetLastErr())
	}

	k3.EmailLink(email2)
	if k3.GetLastErr() == nil {
		t.Fatal(color.Red("email link must be failed with existing email"))
	}

	k3.Logout()
	if k2.GetLastErr() != nil {
		t.Fatalf("verify failed: %v", k2.GetLastErr())
	}
}

func TestEmailCode(t *testing.T) {
	oldCacheEnabled := gconf.CacheEnabled
	gconf.CacheEnabled = false
	gconf.CheatBypassEmailCodeSend.Store(true)
	defer func() {
		gconf.CacheEnabled = oldCacheEnabled
		gconf.CheatBypassEmailCodeSend.Store(false)
	}()

	if !gconf.SelfJWTConfig.Enabled {
		t.Skip("selfJWT is disabled")
	}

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

	email := "test@secondquest.co.kr"

	k.EmailLink(email)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), k.GetLastErr())
	}

	for i := 0; i < int(cms.EmailCodeMaxTryCnt); i++ {
		k.EmailLinkConfirm(email, "12")
		if k.GetLastErr() == nil {
			t.Fatal(color.Red("EmailLinkConfirm must be failed with wrong verificaiton code"))
		}
		sentCode, fail_count, _, err := wdb.LoadEmailCode(email)
		if i < int(cms.EmailCodeMaxTryCnt)-1 {
			if sentCode == "" || fail_count != i+1 || err != nil {
				t.Fatalf(color.Red("EmailCode Operation error below maximum fail_count: %s, %d"), sentCode, fail_count)
			}
		} else {
			if sentCode != "" && fail_count != 0 || err != nil {
				t.Fatalf(color.Red("EmailCode Operation error below maximum fail_count: %s, %d"), sentCode, fail_count)
			}
		}
	}
}

// go test . -v -run ^TestComeback$ -long
// you need to prepare multiple servers
func TestComeback(t *testing.T) {
	if !gLongTesting {
		t.Skip("long testing skipped")
	}

	k, err := prepareDevToPlay()
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	initialServerId := k.Store().Hero.RegServer.ServerId

	t.Logf("%v server id: %d", nowString(), initialServerId)

	if initialServerId <= 1 {
		t.Skip("not enough servers for comeback test")
	}

	gconf.CheatBypassConsumeCash.Store(true)
	defer func() {
		gconf.CheatBypassConsumeCash.Store(false)
	}()

	const buyCount = 2
	paidCash := 0

	for range buyCount {
		testEntry := kaiju.PickCashShopEntryToBuyToInven(k)

		if testEntry.Row.UnlockNoRow != nil {
			kaiju.CheatToUnlock(k, testEntry.Row.UnlockNoRow)
		}

		k.ShopBuy(testEntry, 1)
		if k.GetLastErr() != nil {
			t.Fatalf(color.Red("shop buy failed: %v"), k.GetLastErr())
		}

		price := gconf.ShopPrice[testEntry.Row.No]
		t.Logf("%v shop buy done: price %d", nowString(), price)

		paidCash += price
	}

	trackKey := fmt.Sprintf("%d:0:0", cms.TrackingTypeSpendCash)
	trackCash := k.Store().Track.PlayTracks[trackKey]
	if int(trackCash) != paidCash {
		t.Fatalf(color.Red("track cash mismatch: %d vs %d"), trackCash, paidCash)
	}

	k.AuthChangeServer(1)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("change server failed: %v"), k.GetLastErr())
	}

	k2, err := prepareDevCloneToPlay(k)
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	movedServerId := k2.Store().Hero.RegServer.ServerId
	t.Logf("%v moved to server id: %d", nowString(), movedServerId)
	if movedServerId != 1 {
		t.Fatalf(color.Red("unexpected server id: %d"), movedServerId)
	}

	k2.PlayerGetServersForComeback()
	if k2.GetLastErr() != nil {
		t.Fatalf(color.Red("get servers for comeback failed: %v"), k2.GetLastErr())
	}

	packet := k2.LastL2cPacket().(*l2c.FGetServersForComeback)
	if len(packet.Servers) != 1 {
		t.Fatalf(color.Red("there should be one comeback server: %d"), len(packet.Servers))
	}
	oldServer := packet.Servers[0]

	t.Logf("%v event applied: %v, comeback server id: %d, paid cash: %d, rebate diamond: %d",
		nowString(),
		packet.IsEventApplied,
		oldServer.ServerId, oldServer.PaidCash, oldServer.RebateDiamond)

	if oldServer.ServerId != initialServerId {
		t.Fatalf(color.Red("unexpected comeback server id: %d"), oldServer.ServerId)
	}
	if oldServer.PaidCash != int32(paidCash) {
		t.Fatalf(color.Red("unexpected paid cash: %d vs %d"), oldServer.PaidCash, paidCash)
	}

	diamondBefore := k2.CountItem(cms.ItemNoDiamond)

	k2.PlayerConfirmServerForComeback(packet.IsEventApplied, initialServerId)
	if k2.GetLastErr() != nil {
		t.Fatalf(color.Red("confirm server for comeback failed: %v"), k2.GetLastErr())
	}

	diamondAfter := k2.CountItem(cms.ItemNoDiamond)
	rebate := diamondAfter - diamondBefore
	t.Logf("%v comeback done, diamond before: %d, after: %d, rebate: %d",
		nowString(), diamondBefore, diamondAfter, rebate)

	if rebate != int(oldServer.RebateDiamond) {
		t.Fatalf(color.Red("rebate diamond mismatch: %d vs %d"), rebate, oldServer.RebateDiamond)
	}

	k2.AuthChangeServer(initialServerId)
	if k2.GetLastErr() == nil {
		t.Fatal(color.Red("change server should fail"))
	}

	t.Logf("%v expectedly failed to change to old server: %v", nowString(), k2.GetLastErr())
}

func TestFriend(t *testing.T) {
	k, err := prepareSettleAdv(0)
	if err != nil {
		t.Fatalf(color.Red("%v"), err)
	}

	if !gKeepTestDb {
		defer removeKaijuFromDb(k)
	}

	invitorNickname := k.Nickname()

	const friendsCount = 3
	friends := []*kaiju.FKaiju{}
	for range friendsCount {
		friend, err := prepareSettleAdv(0)
		if err != nil {
			t.Fatalf(color.Red("%v"), err)
		}
		if !gKeepTestDb {
			defer removeKaijuFromDb(friend)
		}
		friends = append(friends, friend)
	}

	friends[0].SocialLookupPlayerByNickname(invitorNickname)
	if friends[0].GetLastErr() != nil {
		t.Fatalf(color.Red("lookup player: %v"), friends[0].GetLastErr())
	}
	lp := friends[0].LastL2cPacket().(*l2c.FSocialLookupPlayer)
	if lp.Basic.Nickname != invitorNickname {
		t.Fatalf(color.Red("lookup player: nickname mismatch: %s vs %s"),
			lp.Basic.Nickname, invitorNickname)
	}

	for i, friend := range friends {
		friend.SocialFriendAccept(k.UserId())
		lvRow, _ := cms.GetHeroLv(i + 10)
		friend.ContinueOnNoError(func() { friend.CheatItem(cms.ItemNoExp, int(lvRow.ExpAcc)) })
		if friend.GetLastErr() != nil {
			t.Fatalf(color.Red("friend accept: %v"), friend.GetLastErr())
		}
	}

	for _, friend := range friends {
		friend.SocialFriendAccept(k.UserId())
		if friend.GetLastErr() == nil {
			t.Fatal(color.Red("friend accept should fail"))
		}

		t.Logf("%v accept failed: %v", nowString(), friend.GetLastErr())
	}

	k.CheckInStatus()

	invitorFriends := k.Store().CheckIn.Friends
	if len(invitorFriends) != friendsCount {
		t.Fatalf(color.Red("invitor friends count mismatch: %d vs %d"),
			len(invitorFriends), friendsCount)
	}

	for _, invitorFriend := range invitorFriends {
		index := slices.IndexFunc(friends, func(f *kaiju.FKaiju) bool {
			return f.UserId() == invitorFriend.UserId
		})
		if index == -1 {
			t.Fatalf(color.Red("cannot find friend userId: %d"), invitorFriend.UserId)
		}

		if invitorFriend.Lv != friends[index].GetHero().LvRow.Lv {
			t.Fatalf(color.Red("invitor friend lv mismatch: %d vs %d"),
				invitorFriend.Lv, friends[index].GetHero().LvRow.Lv)
		}

		t.Logf("%v invitor friend: userId %d, lv %d",
			nowString(), invitorFriend.UserId, invitorFriend.Lv)
	}
}
*/
