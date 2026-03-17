package google

import (
	"context"
	"fmt"
	"fs1/lobbyd/gconf"

	"google.golang.org/api/androidpublisher/v3"
	"google.golang.org/api/option"
)

var gClient *androidpublisher.Service

func Init() error {
	if !gconf.InAppStore.Enabled {
		return nil
	}

	// Android Publisher API 클라이언트 생성
	service, err := androidpublisher.NewService(context.Background(),
		option.WithCredentialsJSON(gconf.InAppStore.GoogleStore.KeyFile))

	if err != nil {
		return fmt.Errorf("failed to create Android Publisher service: %v", err)
	}

	gClient = service

	return nil
}

// PurchaseState: The purchase state of the order. Possible values are:
// 0. Purchased 1. Canceled 2. Pending
func ValidateReceipt(transactionId, productId string) (*androidpublisher.ProductPurchase, error) {
	// 앱의 패키지 이름
	packageName := gconf.InAppStore.GoogleStore.PackageName

	// 인앱 구매 검증
	// 애플과 달리 구글은 product id를 검증시 전달한다.
	response, err := gClient.Purchases.Products.Get(packageName, productId, transactionId).Do()
	if err != nil {
		return nil, fmt.Errorf("failed to verify purchase: %v", err)
	}

	return response, nil
}
