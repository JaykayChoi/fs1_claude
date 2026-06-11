package galaxystore

import (
	"bytes"
	"context"
	"encoding/json"
	"fmt"
	"io"
	"fs1/common/zapper"
	"net/http"
	"strings"
	"time"
)

const (
	Host    = "https://iap.samsungapps.com"
	ApiHost = "https://devapi.samsungapps.com"

	PathTransactionInfo = "/iap/v6/receipt?purchaseID={purchaseToken}"
	PathConsumePurchase = "/iap/v6/applications/{packageName}/purchases/{purchaseToken}"

	// statusCharged is the only Samsung receipt `status` that denotes a completed,
	// paid purchase. Every other state (cancel/refund/etc.) is not a valid grant.
	statusCharged = "CHARGED"
)

type StoreConfig struct {
	PackageName string
	KeyId       string
	KeyBytes    []byte
}

type StoreClient struct {
	PackageName string
	Token       *Token
	hostUrl     string
	apiHostUrl  string
}

func NewStoreClient(config *StoreConfig) *StoreClient {
	token := &Token{}
	token.WithConfig(config, ApiHost)

	client := &StoreClient{
		PackageName: config.PackageName,
		Token:       token,
		hostUrl:     Host,
		apiHostUrl:  ApiHost,
	}
	return client
}

func (c *StoreClient) GetTransactionInfo(ctx context.Context, productId string, purchaseToken string) (*FTransactionInfo, error) {
	endpoint := c.hostUrl + PathTransactionInfo
	endpoint = strings.ReplaceAll(endpoint, "{purchaseToken}", purchaseToken)

	authToken, err := c.Token.GenerateIfExpired()
	if err != nil {
		return nil, fmt.Errorf("galaxystore generate token err: %w", err)
	}

	req, err := http.NewRequest(http.MethodGet, endpoint, nil)
	if err != nil {
		return nil, fmt.Errorf("galaxystore new http request err: %w", err)
	}

	req.Header.Set("Authorization", "Bearer "+authToken)
	req.Header.Set("Content-Type", "application/json")
	req = req.WithContext(ctx)

	client := &http.Client{Timeout: 10 * time.Second}
	resp, err := client.Do(req)
	if err != nil {
		return nil, fmt.Errorf("galaxystore http client do err: %w", err)
	}
	defer resp.Body.Close()

	byteData, err := io.ReadAll(resp.Body)
	if err != nil {
		return nil, fmt.Errorf("galaxystore read http body err: %w", err)
	}

	// A non-200 / empty / error body would otherwise unmarshal into a zero-value
	// struct that reads as "valid, not cancelled". Require HTTP 200 first.
	if resp.StatusCode != http.StatusOK {
		return nil, fmt.Errorf("galaxystore http status %d: %s", resp.StatusCode, string(byteData))
	}

	var rsp FTransactionInfo
	if err := json.Unmarshal(byteData, &rsp); err != nil {
		return nil, fmt.Errorf("galaxystore success body unmarshal err: %w", err)
	}

	// Samsung carries a non-zero errorCode on a failed receipt lookup.
	if rsp.ErrorCode != 0 {
		return nil, fmt.Errorf("galaxystore receipt error: code=%d message=%s", rsp.ErrorCode, rsp.ErrorMessage)
	}

	// Require the explicit paid state, no cancellation, and a matching product id.
	// "not cancelled" alone is NOT sufficient — an empty/zero struct passes that.
	if !strings.EqualFold(rsp.Status, statusCharged) {
		return nil, fmt.Errorf("galaxystore purchase not in paid state: status=%q", rsp.Status)
	}
	if rsp.CancelDate != "" {
		return nil, fmt.Errorf("galaxystore purchase cancelled: cancelDate=%q", rsp.CancelDate)
	}
	if rsp.ItemId != productId {
		return nil, fmt.Errorf("galaxystore product id mismatch: got=%q want=%q", rsp.ItemId, productId)
	}

	return &rsp, nil
}

func (c *StoreClient) SendConsumptionInfo(ctx context.Context, productId string, purchaseToken string) error {
	endpoint := c.apiHostUrl + PathConsumePurchase
	endpoint = strings.ReplaceAll(endpoint, "{packageName}", c.PackageName)
	endpoint = strings.ReplaceAll(endpoint, "{purchaseToken}", purchaseToken)

	authToken, err := c.Token.GenerateIfExpired()
	if err != nil {
		return fmt.Errorf("onestore generate token err: %w", err)
	}

	// 요청 바디 구성
	body := &FConsumptionRequestBody{
		Action: "consume",
	}
	jsonBody, err := json.Marshal(body)
	if err != nil {
		return fmt.Errorf("galaxystore json marshal err: %w", err)
	}

	req, err := http.NewRequest(http.MethodPatch, endpoint, bytes.NewReader(jsonBody))
	if err != nil {
		return fmt.Errorf("galaxystore new http request err: %w", err)
	}

	req.Header.Set("Content-Type", "application/json")
	req.Header.Set("Authorization", "Bearer "+authToken)
	req.Header.Set("service-account-id", c.Token.KeyId)
	req = req.WithContext(ctx)

	client := &http.Client{Timeout: 10 * time.Second}
	resp, err := client.Do(req)
	if err != nil {
		return fmt.Errorf("galaxystore http client do err: %w", err)
	}
	defer resp.Body.Close()

	byteData, err := io.ReadAll(resp.Body)
	if err != nil {
		return fmt.Errorf("galaxystore read http body err: %w", err)
	}

	// NEVER serialize the raw request — it carries Authorization: Bearer <token>.
	// The resolved endpoint ALSO embeds the purchase token as a path segment
	// (PathConsumePurchase), so log the host + the un-substituted path template
	// only, never the resolved URL.
	zapper.Debug("Galaxy store consumption response",
		"Method", req.Method, "Host", req.URL.Host, "Path", PathConsumePurchase,
		"Status", resp.StatusCode)

	var rsp FConsumptionResp

	if err := json.Unmarshal(byteData, &rsp); err != nil {
		return fmt.Errorf("galaxystore success body unmarshal err: %w", err)
	}

	if rsp.TotalCount < 1 {
		return fmt.Errorf("total count is less than 1")
	}

	// TODO : 응답의 statusCode로 잘 소모되었는지 확인이 필요함

	return nil
}
