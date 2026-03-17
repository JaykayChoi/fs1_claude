package onestore

import (
	"context"
	"errors"
	"fs1/common/iap/onestore"
	"fs1/lobbyd/gconf"
)

var (
	gClient         *onestore.StoreClient
	gErrNonOneStore = errors.New("onestore is disabled")
)

func Init() error {
	if !gconf.InAppStore.Enabled {
		return nil
	}
	if !gconf.InAppStore.OneStore.Enabled {
		return nil
	}

	c := &onestore.StoreConfig{
		ClientID:     gconf.InAppStore.OneStore.ClientId,
		ClientSecret: gconf.InAppStore.OneStore.ClientSecret,
		Sandbox:      gconf.InAppStore.OneStore.EnableSandbox,
	}

	gClient = onestore.NewStoreClient(c)
	return nil
}

// Receipt 검증 함수
func ValidateReceipt(productId string, transactionId string) (*onestore.FTransactionInfo, bool, error) {
	if gClient == nil {
		return nil, false, gErrNonOneStore
	}

	resTransaction, err := gClient.GetTransactionInfo(context.TODO(), productId, transactionId)
	if err != nil {
		return nil, false, err
	}

	isCanceled := resTransaction.PurchaseState == 1
	return resTransaction, isCanceled, nil
}

func ConsumePurchase(productId string, transactionId string, developerPayload string) error {
	if gClient == nil {
		return gErrNonOneStore
	}
	return gClient.SendConsumptionInfo(context.TODO(), productId, transactionId, developerPayload)
}
