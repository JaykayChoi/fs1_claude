package onestore

import (
	"bytes"
	"context"
	"encoding/json"
	"fmt"
	"io"
	"net/http"
	"net/url"
	"strings"
	"time"
)

const (
	HostSandBox    = "https://sbpp.onestore.net"
	HostProduction = "https://iap-apis.onestore.net"
	MarketCode     = "MKT_GLB"

	PathTransactionInfo    = "/v7/apps/{clientId}/purchases/inapp/products/{productId}/{purchaseToken}"
	PathConsumePurchase    = "/v7/apps/{clientId}/purchases/inapp/products/{productId}/{purchaseToken}/consume"
	PathGetVoidedPurchases = "/v7/apps/{clientId}/voided-purchases"

	// OneStore purchaseState: 0 = PURCHASED (valid), 1 = CANCELED.
	purchaseStatePurchased = 0
)

type StoreConfig struct {
	ClientID     string
	ClientSecret string
	Sandbox      bool // default is Production
}

type StoreClient struct {
	Token   *Token
	hostUrl string
}

// NewStoreClient creates a OneStore server API client
func NewStoreClient(config *StoreConfig) *StoreClient {
	hostUrl := HostProduction
	if config.Sandbox {
		hostUrl = HostSandBox
	}

	token := &Token{}
	token.WithConfig(config, hostUrl)

	client := &StoreClient{
		Token:   token,
		hostUrl: hostUrl,
	}
	return client
}

func (c *StoreClient) GetTransactionInfo(ctx context.Context, productId string, purchaseToken string) (*FTransactionInfo, error) {
	endpoint := c.hostUrl + PathTransactionInfo
	endpoint = strings.ReplaceAll(endpoint, "{clientId}", c.Token.ClientID)
	endpoint = strings.ReplaceAll(endpoint, "{productId}", productId)
	endpoint = strings.ReplaceAll(endpoint, "{purchaseToken}", purchaseToken)

	authToken, err := c.Token.GenerateIfExpired()
	if err != nil {
		return nil, fmt.Errorf("onestore generate token err: %w", err)
	}

	req, err := http.NewRequest(http.MethodGet, endpoint, nil)
	if err != nil {
		return nil, fmt.Errorf("onestore new http request err: %w", err)
	}

	req.Header.Set("Authorization", "Bearer "+authToken)
	req.Header.Set("Content-Type", "application/json")
	req = req.WithContext(ctx)

	client := &http.Client{Timeout: 10 * time.Second}
	resp, err := client.Do(req)
	if err != nil {
		return nil, fmt.Errorf("onestore http client do err: %w", err)
	}
	defer resp.Body.Close()

	byteData, err := io.ReadAll(resp.Body)
	if err != nil {
		return nil, fmt.Errorf("onestore read http body err: %w", err)
	}

	// 에러 응답 형태인지 먼저 검사
	var errResp struct {
		Error struct {
			Code    string `json:"code"`
			Message string `json:"message"`
		} `json:"error"`
	}
	if err := json.Unmarshal(byteData, &errResp); err == nil && errResp.Error.Code != "" && errResp.Error.Code != "0" {
		return nil, fmt.Errorf("onestore error: code=%s, message=%s", errResp.Error.Code, errResp.Error.Message)
	}

	// A non-200 without an error-shaped body would otherwise unmarshal into a
	// zero-value struct (purchaseState 0 == PURCHASED) and read as a valid grant.
	if resp.StatusCode != http.StatusOK {
		return nil, fmt.Errorf("onestore http status %d: %s", resp.StatusCode, string(byteData))
	}

	// 정상 응답 파싱
	var rsp FTransactionInfo
	if err := json.Unmarshal(byteData, &rsp); err != nil {
		return nil, fmt.Errorf("onestore success body unmarshal err: %w", err)
	}

	// purchaseState: 0 = PURCHASED (valid), 1 = CANCELED. Require the explicit
	// purchased state — the StatusCode/errResp guards above ensure this check only
	// runs on a real success body, never a zero-value struct from an error body.
	// (productId is bound into the request URL, so a response-side mismatch is not
	// possible here.)
	if rsp.PurchaseState != purchaseStatePurchased {
		return nil, fmt.Errorf("onestore purchase not in purchased state: purchaseState=%d", rsp.PurchaseState)
	}

	return &rsp, nil
}

func (c *StoreClient) GetVoidedPurchases(ctx context.Context, continuationKey string,
	startTime string, endTime string, maxResults int) (*FVoidedPurchases, error) {

	endpoint := c.hostUrl + PathGetVoidedPurchases
	endpoint = strings.ReplaceAll(endpoint, "{clientId}", c.Token.ClientID)

	// 쿼리 파라미터 구성
	query := url.Values{}
	if continuationKey != "" {
		query.Set("continuationKey", continuationKey)
	}
	if startTime != "" {
		query.Set("startTime", startTime)
	}
	if endTime != "" {
		query.Set("endTime", endTime)
	}
	if maxResults > 0 {
		query.Set("maxResults", fmt.Sprintf("%d", maxResults))
	}

	if encoded := query.Encode(); encoded != "" {
		endpoint += "?" + encoded
	}

	authToken, err := c.Token.GenerateIfExpired()
	if err != nil {
		return nil, fmt.Errorf("onestore generate token err: %w", err)
	}

	req, err := http.NewRequest(http.MethodGet, endpoint, nil)
	if err != nil {
		return nil, fmt.Errorf("onestore new http request err: %w", err)
	}

	req.Header.Set("Authorization", "Bearer "+authToken)
	req.Header.Set("Content-Type", "application/json")
	req = req.WithContext(ctx)

	client := &http.Client{Timeout: 10 * time.Second}
	resp, err := client.Do(req)
	if err != nil {
		return nil, fmt.Errorf("onestore http client do err: %w", err)
	}
	defer resp.Body.Close()

	byteData, err := io.ReadAll(resp.Body)
	if err != nil {
		return nil, fmt.Errorf("onestore read http body err: %w", err)
	}

	// 에러 응답 형태 검사
	var errResp struct {
		Error struct {
			Code    string `json:"code"`
			Message string `json:"message"`
		} `json:"error"`
	}
	if err := json.Unmarshal(byteData, &errResp); err == nil && errResp.Error.Code != "" && errResp.Error.Code != "0" {
		return nil, fmt.Errorf("onestore error: code=%s, message=%s", errResp.Error.Code, errResp.Error.Message)
	}

	var rsp FVoidedPurchases
	if err := json.Unmarshal(byteData, &rsp); err != nil {
		return nil, fmt.Errorf("onestore success body unmarshal err: %w", err)
	}

	return &rsp, nil
}

func (c *StoreClient) SendConsumptionInfo(ctx context.Context, productId string, purchaseToken string, developerPayload string) error {
	endpoint := c.hostUrl + PathConsumePurchase
	endpoint = strings.ReplaceAll(endpoint, "{clientId}", c.Token.ClientID)
	endpoint = strings.ReplaceAll(endpoint, "{productId}", productId)
	endpoint = strings.ReplaceAll(endpoint, "{purchaseToken}", purchaseToken)

	authToken, err := c.Token.GenerateIfExpired()
	if err != nil {
		return fmt.Errorf("onestore generate token err: %w", err)
	}

	// 요청 바디 구성
	body := &FConsumptionRequestBody{
		DeveloperPayload: developerPayload,
	}
	jsonBody, err := json.Marshal(body)
	if err != nil {
		return fmt.Errorf("onestore json marshal err: %w", err)
	}

	req, err := http.NewRequest(http.MethodPost, endpoint, bytes.NewReader(jsonBody))
	if err != nil {
		return fmt.Errorf("onestore new http request err: %w", err)
	}

	req.Header.Set("Authorization", "Bearer "+authToken)
	req.Header.Set("Content-Type", "application/json")
	req = req.WithContext(ctx)

	client := &http.Client{Timeout: 10 * time.Second}
	resp, err := client.Do(req)
	if err != nil {
		return fmt.Errorf("onestore http client do err: %w", err)
	}
	defer resp.Body.Close()

	byteData, err := io.ReadAll(resp.Body)
	if err != nil {
		return fmt.Errorf("onestore read http body err: %w", err)
	}

	var rsp struct {
		Result struct {
			ErrorCode    string `json:"code"`
			ErrorMessage string `json:"message"`
		} `json:"result"`
	}

	if err := json.Unmarshal(byteData, &rsp); err != nil {
		return fmt.Errorf("onestore success body unmarshal err: %w", err)
	}

	// 문서에는 대문자로 되어 있으나 혹시 몰라 대소문자 구분없이 검사
	if !strings.EqualFold(rsp.Result.ErrorCode, "Success") {
		return &APIError{
			StatusCode: resp.StatusCode,
			Code:       rsp.Result.ErrorCode,
			Message:    rsp.Result.ErrorMessage,
		}
	}

	return nil
}
