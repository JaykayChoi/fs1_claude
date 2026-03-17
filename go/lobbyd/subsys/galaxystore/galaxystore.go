package galaxystore

import (
	"context"
	"errors"
	"fs1/common/iap/galaxystore"
	"fs1/lobbyd/gconf"
	"strings"
)

var (
	gClient            *galaxystore.StoreClient
	gErrNonGalaxyStore = errors.New("galaxystore is disabled")
)

func Init() error {
	if !gconf.InAppStore.Enabled {
		return nil
	}
	if !gconf.InAppStore.GalaxyStore.Enabled {
		return nil
	}

	c := &galaxystore.StoreConfig{
		PackageName: gconf.InAppStore.GalaxyStore.PackageName,
		KeyId:       gconf.InAppStore.GalaxyStore.KeyId,
		KeyBytes:    gconf.InAppStore.GalaxyStore.KeyFile,
	}

	gClient = galaxystore.NewStoreClient(c)
	return nil
}

// Receipt 검증 함수
func ValidateReceipt(productId string, transactionId string) (*galaxystore.FTransactionInfo, bool, error) {
	if gClient == nil {
		return nil, false, gErrNonGalaxyStore
	}

	resTransaction, err := gClient.GetTransactionInfo(context.TODO(), productId, transactionId)
	if err != nil {
		return nil, false, err
	}

	isCanceled := strings.ToLower(resTransaction.Status) == "cancel"
	return resTransaction, isCanceled, nil
}

func ConsumePurchase(productId string, transactionId string) error {
	if gClient == nil {
		return gErrNonGalaxyStore
	}
	return gClient.SendConsumptionInfo(context.TODO(), productId, transactionId)
}
