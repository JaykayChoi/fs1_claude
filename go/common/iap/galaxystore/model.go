package galaxystore

// Notification Transaction Info
type FTransactionInfo struct {
	ItemId                 string `json:"itemId"`
	PaymentId              string `json:"paymentId"`
	OrderId                string `json:"orderId"`
	PackageName            string `json:"packageName"`
	ItemName               string `json:"itemName"`
	ItemDesc               string `json:"itemDesc"`
	PurchaseDate           string `json:"purchaseDate"`
	PaymentAmount          string `json:"paymentAmount"`
	Status                 string `json:"status"`
	PaymentMethod          string `json:"paymentMethod"`
	Mode                   string `json:"mode"`
	ConsumeYN              string `json:"consumeYN"`
	ConsumeDate            string `json:"consumeDate"`
	ConsumeDeviceModel     string `json:"consumeDeviceModel"`
	AcknowledgeYN          string `json:"acknowledgeYN"`
	AcknowledgeDate        string `json:"acknowledgeDate"`
	AcknowledgeDeviceModel string `json:"acknowledgeDeviceModel"`
	PassThroughParam       string `json:"passThroughParam"`
	CurrencyCode           string `json:"currencyCode"`
	CurrencyUnit           string `json:"currencyUnit"`
	CancelDate             string `json:"cancelDate"`
	ObfuscatedAccountId    string `json:"obfuscatedAccountId"`
	ObfuscatedProfileId    string `json:"obfuscatedProfileId"`
	ErrorCode              int    `json:"errorCode"`
	ErrorMessage           string `json:"errorMessage"`
}

type FConsumptionRequestBody struct {
	Action string `json:"action"`
}

type FPurchaseItem struct {
	PurchaseId   string `json:"purchaseId"`
	StatusCode   string `json:"statusCode"`
	StatusString string `json:"statusString"`
}

type FConsumptionResp struct {
	TotalCount       int             `json:"totalCount"`
	PurchaseItemList []FPurchaseItem `json:"purchaseItemList"`
}
