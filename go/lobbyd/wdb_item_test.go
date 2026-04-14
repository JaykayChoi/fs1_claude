package main

// FS1: 이전 프로젝트의 테스트 코드. 주석 처리된 패키지 의존으로 전체 주석 처리. 차후 복원 예정.
// 의존: wdb_test.go의 createTestAccount/removeTestAccount (wdb_test.go 전체 주석 처리됨)

/*
import (
	"fs1/cms"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world/witem"
	"fs1/proto/co"
	"slices"
	"testing"
)

func TestMonItemDrop(t *testing.T) {
	accountId, userId, _ := createTestAccount()

	if !gKeepTestDb {
		defer removeTestAccount(accountId, userId)
	}

	// check default value of time
	testDropItems := co.FMonDropInfo{
		Items: make([]co.FItem, 0),
	}

	testItem := co.FItem{
		Id:     cms.FItemId(witem.GenId()),
		No:     cms.FItemNo(100),
		Amount: 1,
	}
	testVault := co.FItem{
		Id:     cms.FItemId(witem.GenId()),
		No:     cms.FItemNo(3001),
		Amount: 100,
	}
	testDropItems.Items = append(testDropItems.Items, testItem, testVault)

	itemActions := make([]genv.IItemAction, 2)
	action1 := genv.NewItemActionIncStack(cms.Item[testItem.No], 0, int(testItem.Amount))
	action1.Id = testItem.Id
	action2 := genv.NewItemActionIncStack(cms.Item[testVault.No], 0, int(testVault.Amount))
	action2.Id = testVault.Id
	itemActions[0] = action1
	itemActions[1] = action2

	itemDiff := genv.NewItemDiff()
	itemDiff.Actions = itemActions
	itemDiff.OkCount = 2

	// test 1: save one pair of item and vault
	// save
	err := wdb.SaveInventory(userId, itemDiff)
	if err != nil {
		t.Fatalf("Saving drop failed")
	}
	// load
	collection, err := wdb.LoadInventory(userId)
	if err != nil {
		t.Fatalf("Inventory loading failed")
		return
	}
	if !slices.EqualFunc(testDropItems.Items, collection, func(s1 co.FItem, s2 *wdb.FItem) bool {
		return s1.Id == s2.Id && s1.No == s2.No && s1.Amount == cms.FI64Id(s2.Amount)
	}) {
		t.Fatalf("Saved and loaded items are not equal")
	}

	// test 2: save one more time
	// save
	itemDiff.State = genv.ItemDiffStateCreated
	err = wdb.SaveInventory(userId, itemDiff)
	if err != nil {
		t.Fatalf("Saving drop failed")
	}
	// load
	collection, err = wdb.LoadInventory(userId)
	if err != nil {
		t.Fatalf("Inventory loading failed")
		return
	}

	testDropItems2 := co.FMonDropInfo{}
	testItem2 := co.FItem{
		Id:     testItem.Id,
		No:     cms.FItemNo(100),
		Amount: 2,
	}
	testVault2 := co.FItem{
		Id:     testVault.Id,
		No:     cms.FItemNo(3001),
		Amount: 200,
	}
	testDropItems2.Items = append(testDropItems2.Items, testItem2, testVault2)

	if !slices.EqualFunc(testDropItems2.Items, collection, func(s1 co.FItem, s2 *wdb.FItem) bool {
		return s1.Id == s2.Id && s1.No == s2.No && s1.Amount == cms.FI64Id(s2.Amount)
	}) {
		t.Fatalf("Saved and loaded items are not equal")
	}
}
*/
