package onestore

import "fmt"

// Notification Transaction Info
type FTransactionInfo struct {
	ConsumptionState int    `json:"consumptionState"`
	DeveloperPayload string `json:"developerPayload"`
	PurchaseState    int    `json:"purchaseState"`
	PurchaseTime     int64  `json:"purchaseTime"`
	PurchaseId       string `json:"purchaseId"`
	AcknowledgeState int    `json:"acknowledgeState"`
	Quantity         int    `json:"quantity"`
}

type FVoidedPurchase struct {
	PurchaseId    string `json:"purchaseId"`
	PurchaseTime  int64  `json:"purchaseTime"`
	VoidedTime    int64  `json:"voidedTime"`
	PurchaseToken string `json:"purchaseToken"`
	MarketCode    string `json:"marketCode"`
}

type FVoidedPurchases struct {
	ContinueationKey   string            `json:"continuationKey"`
	VoidedPurchaseList []FVoidedPurchase `json:"voidedPurchaseList"`
}

type FConsumptionRequestBody struct {
	DeveloperPayload string `json:"developerPayload"`
}

type APIError struct {
	StatusCode int
	Code       string
	Message    string
}

func (e *APIError) Error() string {
	if e.Code != "" {
		return fmt.Sprintf("onestore API error: status=%d code=%s message=%s", e.StatusCode, e.Code, e.Message)
	}
	return fmt.Sprintf("onestore HTTP error: status=%d message=%s", e.StatusCode, e.Message)
}
