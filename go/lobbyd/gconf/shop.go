package gconf

// FS1: Shop CMS 데이터가 아직 없으므로 주석 처리. 차후 Shop 기획 데이터 추가 시 복원.

// import (
// 	"fmt"
// 	"fs1/cms"
// 	"fs1/common/num"
// 	"fs1/common/zapper"
// )

// var ShopPrice = make(map[cms.FShopNo]int)

func loadShop() error {
	// FS1: Shop CMS 미구현 - 차후 복원
	// for _, row := range cms.ShopArr {
	// 	displayPrice, err := getShopPriceColByLocale(row)
	// 	if err != nil {
	// 		return fmt.Errorf("no shop column: %w", err)
	// 	}
	// 	price, err := num.ExtractDigitsAsInt(displayPrice)
	// 	if err != nil {
	// 		return fmt.Errorf("cannot convert display price to int: %w", err)
	// 	}
	// 	ShopPrice[row.No] = price
	// }
	// zapper.Debug("Loaded shop prices", "Count", len(ShopPrice), "Locale", Locale)
	return nil
}

// func getShopPriceColByLocale(row *cms.FShopRow) (string, error) {
// 	switch Locale {
// 	case "kr":
// 		return row.PriceKr, nil
// 	case "th":
// 		return row.PriceTh, nil
// 	}
// 	return "", fmt.Errorf("unknown locale: %s", Locale)
// }
