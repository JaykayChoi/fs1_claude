package apple

import (
	"context"
	"fmt"
	"fs1/common/iap/appstore"
	"fs1/lobbyd/gconf"
)

/*
	한개의 transaction은 아래의 구조로 이루어져 있다.

		type JWSTransaction struct {
		AppTransactionId            string            `json:"appTransactionId,omitempty"`
		TransactionID               string            `json:"transactionId,omitempty"`
		OriginalTransactionId       string            `json:"originalTransactionId,omitempty"`
		WebOrderLineItemId          string            `json:"webOrderLineItemId,omitempty"`
		BundleID                    string            `json:"bundleId,omitempty"`
		ProductID                   string            `json:"productId,omitempty"`
		SubscriptionGroupIdentifier string            `json:"subscriptionGroupIdentifier,omitempty"`
		PurchaseDate                int64             `json:"purchaseDate,omitempty"`
		OriginalPurchaseDate        int64             `json:"originalPurchaseDate,omitempty"`
		ExpiresDate                 int64             `json:"expiresDate,omitempty"`
		Quantity                    int32             `json:"quantity,omitempty"`
		Type                        IAPType           `json:"type,omitempty"`
		AppAccountToken             string            `json:"appAccountToken,omitempty"`
		InAppOwnershipType          string            `json:"inAppOwnershipType,omitempty"`
		SignedDate                  int64             `json:"signedDate,omitempty"`
		OfferType                   int32             `json:"offerType,omitempty"`
		OfferPeriod                 string            `json:"offerPeriod,omitempty"`
		OfferIdentifier             string            `json:"offerIdentifier,omitempty"`
		RevocationDate              int64             `json:"revocationDate,omitempty"`
		RevocationReason            *int32            `json:"revocationReason,omitempty"`
		IsUpgraded                  bool              `json:"isUpgraded,omitempty"`
		Storefront                  string            `json:"storefront,omitempty"`
		StorefrontId                string            `json:"storefrontId,omitempty"`
		TransactionReason           TransactionReason `json:"transactionReason,omitempty"`
		Environment                 Environment       `json:"environment,omitempty"`
		Price                       int64             `json:"price,omitempty"`
		Currency                    string            `json:"currency,omitempty"`
		OfferDiscountType           OfferDiscountType `json:"offerDiscountType,omitempty"`
		}
*/

var gClients []*appstore.StoreClient

func Init() error {
	if !gconf.InAppStore.Enabled {
		return nil
	}

	gClients = []*appstore.StoreClient{
		appstore.NewStoreClient(&appstore.StoreConfig{
			KeyContent: gconf.InAppStore.AppleStore.KeyFile,
			KeyID:      gconf.InAppStore.AppleStore.KeyId,
			BundleID:   gconf.InAppStore.AppleStore.BundleId,
			Issuer:     gconf.InAppStore.AppleStore.IssuerId,
			Sandbox:    false, // 1. Production
		}),
		appstore.NewStoreClient(&appstore.StoreConfig{
			KeyContent: gconf.InAppStore.AppleStore.KeyFile,
			KeyID:      gconf.InAppStore.AppleStore.KeyId,
			BundleID:   gconf.InAppStore.AppleStore.BundleId,
			Issuer:     gconf.InAppStore.AppleStore.IssuerId,
			Sandbox:    true, // 2. Sandbox fallback
		}),
	}

	return nil
}

// Receipt 검증 함수
func ValidateReceipt(transactionId, productId string) (*appstore.JWSTransaction, bool, error) {
	// Production url에 요청 후 없으면 sandbox url에 요청
	client := gClients[0]
	resTransaction, err := client.GetTransactionInfo(context.TODO(), transactionId)
	if err != nil {
		client = gClients[1]
		resTransaction, err = client.GetTransactionInfo(context.TODO(), transactionId)
		if err != nil {
			return nil, false, err
		}
	}

	resRefund, err := client.GetRefundHistory(context.TODO(), transactionId)
	if err != nil {
		return nil, false, err
	}

	transactions, err := client.ParseSignedTransactions([]string{resTransaction.SignedTransactionInfo})
	if err != nil {
		return nil, false, fmt.Errorf("ParseSignedTransactions failed: %v", err)
	}

	respTransaction := transactions[0]
	if respTransaction.TransactionID != transactionId {
		return nil, false, fmt.Errorf("transaction id mismatch: %s != %s", transactions[0].TransactionID, transactionId)
	}

	// 검증된 영수증의 product id와 요청한 product id가 동일한지 검사
	requestedProductId := productId
	if respTransaction.ProductID != requestedProductId {
		return nil, false, fmt.Errorf("ProductId mismatch: %s != %s", respTransaction.ProductID, requestedProductId)
	}

	isCanceled := false
	for _, rsp := range resRefund {
		trans, err := client.ParseSignedTransactions(rsp.SignedTransactions)
		if err != nil {
			return nil, false, fmt.Errorf("ParseRefundedSignedTransactions failed: %v", err)
		}
		isCanceled = len(trans) > 0
	}

	return respTransaction, isCanceled, nil
}
