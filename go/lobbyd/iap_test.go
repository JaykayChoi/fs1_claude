package main

// FS1: 이전 프로젝트의 테스트 코드. 주석 처리된 패키지 의존으로 전체 주석 처리. 차후 복원 예정.

/*

import (
	"context"
	"encoding/json"
	"fs1/botm/kaiju"
	"fs1/cms"
	"fs1/common/color"
	"fs1/common/iap/appstore"
	"fs1/lobbyd/gconf"
	"fs1/lobbyd/subsys/admob"
	"fs1/lobbyd/subsys/galaxystore"
	"fs1/lobbyd/subsys/onestore"
	"fs1/proto/co"
	"testing"
)

// 아래의 두 transaction id는 cms상의 첫번째 캐시템에 대한 값이어야 테스트가 성공한다.
// 애플은 구매 검증 이후 로직에서 product id를 검사하지만
const testSandboxTransactionId = "2000000876667789"

func TestAppStore(t *testing.T) {
	t.Skip("app store test is skipped")

	if !gconf.InAppStore.Enabled {
		return
	}

	c := &appstore.StoreConfig{
		KeyContent: gconf.InAppStore.AppleStore.KeyFile,
		KeyID:      gconf.InAppStore.AppleStore.KeyId,
		BundleID:   gconf.InAppStore.AppleStore.BundleId,
		Issuer:     gconf.InAppStore.AppleStore.IssuerId,
		Sandbox:    true,
	}

	transactionId := testSandboxTransactionId

	a := appstore.NewStoreClient(c)
	response, err := a.GetTransactionInfo(context.TODO(), transactionId)
	if err != nil {
		t.Fatalf("GetTransactionInfo failed: %v", err)
	}

	transactions, err := a.ParseSignedTransactions([]string{response.SignedTransactionInfo})
	if err != nil {
		t.Fatalf("ParseSignedTransactions failed: %v", err)
	}

	if transactions[0].TransactionID != transactionId {
		t.Fatalf("transaction id mismatch: %s != %s", transactions[0].TransactionID, transactionId)
	}
}

func TestIapApple(t *testing.T) {
	t.Skip("app store test is skipped")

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

	if !gconf.InAppStore.Enabled {
		return
	}

	myShop := k.GetShop()
	if myShop == nil {
		t.Fatal(color.Red("no shop"))
	}

	iapReceipt := co.FIapReceipt{
		IapStore:      cms.IapStoreApple,
		TransactionId: testSandboxTransactionId,
	}
	testEntry := kaiju.PickCacheItemToBuyToInven(k, "fill apple product id")
	if testEntry == nil {
		t.Fatal(color.Red("no cache item to buy"))
	}
	k.ShopBuyCacheItem(testEntry, 1, iapReceipt)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("shop buy failed: %v"), k.GetLastErr())
	}
}

func TestIapGoogle(t *testing.T) {
	// 구글의 경우 구매 검증을 위해 product id를 전달한다.
	const testPlayStoreTransactionId = ""
	// 테스트하려면 첫번째 유료 상품에 대한 검증 가능한 transaction id를 준비한다.
	t.Skip("google play store test is skipped")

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

	if !gconf.InAppStore.Enabled {
		return
	}

	myShop := k.GetShop()
	if myShop == nil {
		t.Fatal(color.Red("no shop"))
	}

	iapReceipt := co.FIapReceipt{
		IapStore:      cms.IapStoreGoogle,
		TransactionId: testPlayStoreTransactionId,
	}
	testEntry := kaiju.PickCacheItemToBuyToInven(k, "fill android product id")
	if testEntry == nil {
		t.Fatal(color.Red("no cache item to buy"))
	}
	k.ShopBuyCacheItem(testEntry, 1, iapReceipt)
	if k.GetLastErr() != nil {
		t.Fatalf(color.Red("shop buy failed: %v"), k.GetLastErr())
	}
}

func TestAdMob(t *testing.T) {
	t.Skip("adMob test is skipped")

	if !gconf.AdMob.Enabled {
		return
	}

	account_id := "1"

	transactionInfo, err := admob.FetchAdMobTransactionInfo(account_id)
	if err != nil {
		t.Fatalf(color.Red("FetchAdMobTransactionInfo failed: %v"), err)
	}
	if transactionInfo == nil {
		t.Logf("Empty transactionInfo")
	} else {
		if jsonBytes, err := json.Marshal(transactionInfo); err == nil {
			t.Logf("TransactionInfo: %v", string(jsonBytes))
		}
	}
}

func TestOneStore(t *testing.T) {
	t.Skip("onestore test is skipped")

	if !gconf.InAppStore.Enabled || !gconf.InAppStore.OneStore.Enabled {
		return
	}

	productId := "divineedge.kr.aos.303"
	transactionId := "SANDBOXT000002408285"

	resp, isCanceled, err := onestore.ValidateReceipt(productId, transactionId)
	if err != nil {
		t.Fatalf("onestore receipt validation failed: %v", err)
	}
	if isCanceled {
		t.Fatalf("onestore receipt validation failed by cancel")
	}

	if err := onestore.ConsumePurchase(productId, transactionId, resp.DeveloperPayload); err != nil {
		t.Fatalf("ConsumePurchase failed: %v", err)
	}
}

func TestGalaxyStore(t *testing.T) {
	t.Skip("galaxystore test is skipped")

	if !gconf.InAppStore.Enabled || !gconf.InAppStore.GalaxyStore.Enabled {
		return
	}

	productId := "divineedge.kr.galaxy.303"
	transactionId := "SANDBOXT000002408285"

	_, isCanceled, err := galaxystore.ValidateReceipt(productId, transactionId)
	if err != nil {
		t.Fatalf("galaxystore receipt validation failed: %v", err)
	}
	if isCanceled {
		t.Fatalf("galaxystore receipt validation failed by cancel")
	}

	if err := galaxystore.ConsumePurchase(productId, transactionId); err != nil {
		t.Fatalf("ConsumePurchase failed: %v", err)
	}
}

*/