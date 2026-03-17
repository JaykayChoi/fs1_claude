package wdb

import (
	"fmt"
	"fs1/cms"
	"fs1/common/dbe"
	"fs1/lobbyd/genv"
	"time"
)

type FResetShop struct {
	UserId       cms.FUserId
	No           cms.FShopNo
	ResetCounter int
}

type FIap struct {
	IapStore      cms.EIapStore
	ProductId     string
	OrderId       string
	Receipt       []byte
	TransactionId string
	IsValid       bool
}

type FBuyShop struct {
	UserId              cms.FUserId
	No                  cms.FShopNo
	ResetCounter        int
	OrderId             string
	BuyCount            int // delta
	BuyCountAfter       int // after buy
	IsLoaded            bool
	ItemDiff            *genv.FItemDiff
	TrackDiff           *genv.FTrackDiff
	Mail                *FMailToSave
	IapInfo             *FIap
	BoughtHotDealPackNo cms.FHotDealPackNo
}

func GetShop(userId cms.FUserId) (*genv.FShop, error) {
	shopStore := genv.NewDefaultShop()

	if err := getShops(userId, shopStore); err != nil {
		return nil, err
	}

	if err := getHotDeals(userId, shopStore); err != nil {
		return nil, err
	}

	if err := getDominoDeals(userId, shopStore); err != nil {
		return nil, err
	}

	return shopStore, nil
}

func getShops(userId cms.FUserId, shopStore *genv.FShop) error {
	const query string = `
	SELECT shop_no, reset_counter, buy_count FROM shops WHERE user_id = ?
	`

	rows, err := gDbe.Query(query, userId)
	if err != nil {
		return err
	}
	defer rows.Close()

	for rows.Next() {
		var sn, rc, bc int
		err := rows.Scan(&sn, &rc, &bc)
		if err != nil {
			return err
		}

		no := cms.FShopNo(sn)
		shopRow := cms.Shop[no]
		if shopRow == nil {
			return fmt.Errorf("shops table has invalid ShopNo: %d", sn)
		}

		entry := shopStore.Entries[shopRow.ShopIndex]
		entry.ResetCounter = rc
		entry.BuyCount = bc
		entry.IsLoaded = true
	}

	return rows.Err()
}

func getHotDeals(userId cms.FUserId, shopStore *genv.FShop) error {
	const query string = `
	SELECT pack_no, opened_no, bought, opened_dt FROM hot_deals WHERE user_id = ?
	`
	rows, err := gDbe.Query(query, userId)
	if err != nil {
		return err
	}
	defer rows.Close()

	for rows.Next() {
		var packNo, openedNo, bought int
		var openedDt time.Time
		if err := rows.Scan(&packNo, &openedNo, &bought, &openedDt); err != nil {
			return err
		}

		packRow := cms.HotDealPack[cms.FHotDealPackNo(packNo)]
		if packRow == nil {
			continue // 사라진 기획 데이터는 스킵
		}

		shopStore.HotDeals[packRow.No] = &genv.FShopHotDeal{
			PackRow:    packRow,
			OpenedRow:  cms.HotDeal[cms.FHotDealNo(openedNo)],
			OpenedTime: openedDt,
			Bought:     bought > 0,
		}
	}

	return rows.Err()
}

func getDominoDeals(userId cms.FUserId, shopStore *genv.FShop) error {
	const query string = `
	SELECT pack_no, opened_dt FROM domino_deals WHERE user_id = ?
	`
	rows, err := gDbe.Query(query, userId)
	if err != nil {
		return err
	}
	defer rows.Close()

	for rows.Next() {
		var packNo int
		var openedDt time.Time
		if err := rows.Scan(&packNo, &openedDt); err != nil {
			return err
		}

		packRow := cms.DominoDealPack[cms.FDominoDealPackNo(packNo)]
		if packRow == nil {
			continue // 사라진 기획 데이터는 스킵
		}

		shopStore.DominoDeals[packRow.No] = &genv.FShopDominoDeal{
			PackRow:    packRow,
			OpenedTime: openedDt,
		}
	}

	return rows.Err()
}

func ResetShop(reset *FResetShop) error {
	const query string = `
	UPDATE shops SET reset_counter = ?, buy_count = 0, 
		updated_dt = CURRENT_TIMESTAMP()
		WHERE user_id = ? AND shop_no = ?
	`

	return gDbe.ModifySingle(query, reset.ResetCounter, reset.UserId, reset.No)
}

func BuyShop(buy *FBuyShop) error {
	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	if buy.ItemDiff.OkCount > 0 {
		saveInventoryBatch(buy.UserId, buy.ItemDiff, batch)
	}

	if buy.Mail != nil {
		sendMailBatch(buy.UserId, buy.Mail, batch)
	}

	if buy.IsLoaded {
		updateToBuyShopBatch(buy, batch)
	} else {
		insertToBuyShopBatch(buy, batch)
	}

	saveTrackDiffBatch(buy.UserId, buy.TrackDiff, batch)

	if buy.IapInfo.IsValid {
		iapInfo := buy.IapInfo
		switch iapInfo.IapStore {
		case cms.IapStoreApple:
			insertAppleReceiptBatch(buy.UserId, iapInfo, batch)
		case cms.IapStoreGoogle:
			insertGoogleReceiptBatch(buy.UserId, iapInfo, batch)
		case cms.IapStoreOneStore:
			insertOneStoreReceiptBatch(buy.UserId, iapInfo, batch)
		case cms.IapStoreGalaxyStore:
			insertGalaxyStoreReceiptBatch(buy.UserId, iapInfo, batch)
		}
	}

	if buy.BoughtHotDealPackNo != cms.HotDealPackNoInvalid {
		updateHotDealBoughtBatch(buy.UserId, buy.BoughtHotDealPackNo, batch)
	}

	return batch.End()
}

func isFinalizedReceipt(tableName, transactionId string) (bool, error) {
	// 테이블 이름과 transactionId를 동적으로 받아서 쿼리를 실행하는 함수
	const queryTemplate string = `
		SELECT COUNT(*) FROM %s WHERE transaction_id = ?
	`

	// 동적으로 쿼리 문자열을 생성
	query := fmt.Sprintf(queryTemplate, tableName)

	var count int
	err := gDbe.QueryRow(query, transactionId).Scan(&count) // transactionId를 쿼리에 전달
	if err != nil {
		return false, err
	}

	return count > 0, nil
}

// AppleReceipt의 경우
func IsFinalizedAppleReceipt(transactionId string) (bool, error) {
	return isFinalizedReceipt("apple_receipts", transactionId)
}

// GoogleReceipt의 경우
func IsFinalizedGoogleReceipt(transactionId string) (bool, error) {
	return isFinalizedReceipt("google_receipts", transactionId)
}

// OneStoreReceipt의 경우
func IsFinalizedOneStoreReceipt(transactionId string) (bool, error) {
	return isFinalizedReceipt("onestore_receipts", transactionId)
}

// GalaxyStoreReceipt의 경우
func IsFinalizedGalaxyStoreReceipt(transactionId string) (bool, error) {
	return isFinalizedReceipt("galaxystore_receipts", transactionId)
}

func updateToBuyShopBatch(buy *FBuyShop, batch dbe.IBatch) {
	// const query string = `
	// UPDATE shops SET buy_count = buy_count + ?, acc_buy_count = acc_buy_count + ?,
	// 	updated_dt = CURRENT_TIMESTAMP()
	// 	WHERE user_id = ? AND shop_no = ?
	// `

	// batch.ModifySingle(query, buy.BuyCount, buy.BuyCount, buy.UserId, buy.No)

	const query string = `
	UPDATE shops SET buy_count = ?, acc_buy_count = acc_buy_count + ?, 
		updated_dt = CURRENT_TIMESTAMP()
		WHERE user_id = ? AND shop_no = ?
	`

	batch.ModifySingle(query, buy.BuyCountAfter, buy.BuyCount, buy.UserId, buy.No)
}

func insertToBuyShopBatch(buy *FBuyShop, batch dbe.IBatch) {
	// const query string = `
	// INSERT INTO shops (user_id, shop_no, reset_counter, buy_count, acc_buy_count)
	// 	VALUES (?, ?, ?, ?, ?)
	// `

	// batch.ModifySingle(query, buy.UserId, buy.No, buy.ResetCounter, buy.BuyCount, buy.BuyCount)

	const query string = `
	INSERT INTO shops (user_id, shop_no, reset_counter, buy_count, acc_buy_count)
		VALUES (?, ?, ?, ?, ?)
	`

	batch.ModifySingle(query, buy.UserId, buy.No, buy.ResetCounter, buy.BuyCountAfter, buy.BuyCount)
}

func insertAppleReceiptBatch(userId cms.FUserId, iapInfo *FIap, batch dbe.IBatch) {
	const query string = `
	INSERT INTO apple_receipts(user_id, transaction_id, product_id, receipt) VALUES(?, ?, ?, ?) 
	`

	batch.ModifySingle(query, userId, iapInfo.TransactionId, iapInfo.ProductId, iapInfo.Receipt)
}

func insertGoogleReceiptBatch(userId cms.FUserId, iapInfo *FIap, batch dbe.IBatch) {
	const query string = `
	INSERT INTO google_receipts(user_id, transaction_id, order_id, product_id, receipt) VALUES(?, ?, ?, ?, ?) 
	`

	batch.ModifySingle(query, userId, iapInfo.TransactionId, iapInfo.OrderId, iapInfo.ProductId, iapInfo.Receipt)
}

func insertOneStoreReceiptBatch(userId cms.FUserId, iapInfo *FIap, batch dbe.IBatch) {
	const query string = `
	INSERT INTO onestore_receipts(user_id, transaction_id, order_id, product_id, receipt) VALUES(?, ?, ?, ?, ?) 
	`

	batch.ModifySingle(query, userId, iapInfo.TransactionId, iapInfo.OrderId, iapInfo.ProductId, iapInfo.Receipt)
}

func insertGalaxyStoreReceiptBatch(userId cms.FUserId, iapInfo *FIap, batch dbe.IBatch) {
	const query string = `
	INSERT INTO galaxystore_receipts(user_id, transaction_id, order_id, product_id, receipt) VALUES(?, ?, ?, ?, ?) 
	`

	batch.ModifySingle(query, userId, iapInfo.TransactionId, iapInfo.OrderId, iapInfo.ProductId, iapInfo.Receipt)
}

func SaveHotDealOpen(userId cms.FUserId, packNo cms.FHotDealPackNo, openedNo cms.FHotDealNo,
	openedDt time.Time) error {

	const query string = `
	INSERT INTO hot_deals(user_id, pack_no, opened_no, opened_dt, bought)
		VALUES (?, ?, ?, ?, 0)
		ON DUPLICATE KEY UPDATE opened_no = ?, opened_dt = ?, bought = 0
	`
	return gDbe.ModifyN(1, query, userId, packNo, openedNo, openedDt, openedNo, openedDt)
}

func SaveDominoDealOpen(userId cms.FUserId, packNo cms.FDominoDealPackNo,
	openedDt time.Time) error {

	const query string = `
	INSERT INTO domino_deals(user_id, pack_no, opened_dt)
		VALUES (?, ?, ?)
		ON DUPLICATE KEY UPDATE opened_dt = ?
	`
	return gDbe.ModifyN(1, query, userId, packNo, openedDt, openedDt)
}

func updateHotDealBoughtBatch(userId cms.FUserId, packNo cms.FHotDealPackNo, batch dbe.IBatch) {
	const query string = `
	UPDATE hot_deals SET bought = 1, updated_dt = CURRENT_TIMESTAMP()
	WHERE user_id = ? AND pack_no = ?
	`
	batch.ModifySingle(query, userId, packNo)
}
