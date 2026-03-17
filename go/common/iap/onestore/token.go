package onestore

import (
	"bytes"
	"encoding/json"
	"errors"
	"io"
	"net/http"
	"net/url"
	"sync"
	"time"
)

// generateResponse is the expected response from OneStore token API
type generateResponse struct {
	AccessToken string `json:"access_token"`
	ExpiresIn   int64  `json:"expires_in"` // in seconds
	TokenType   string `json:"token_type"` // should be "Bearer"
}

// Token represents an Apple Provider Authentication Token (JSON Web Token).
type Token struct {
	sync.Mutex

	ClientID     string
	ClientSecret string

	// internal variables
	HostUrl   string
	ExpiredAt int64  // The token’s expiration time, in UNIX time. Tokens that expire more than 60 minutes after the time in iat are not valid (Ex: 1623086400)
	Bearer    string // Authorized bearer token
}

func (t *Token) WithConfig(c *StoreConfig, hostUrl string) {
	t.ClientID = c.ClientID
	t.ClientSecret = c.ClientSecret
	t.HostUrl = hostUrl
}

// GenerateIfExpired checks to see if the token is about to expire and generates a new token.
func (t *Token) GenerateIfExpired() (string, error) {
	t.Lock()
	defer t.Unlock()

	if t.Expired() || t.Bearer == "" {
		err := t.Generate()
		if err != nil {
			return "", err
		}
	}

	return t.Bearer, nil
}

// Expired checks to see if the token has expired.
func (t *Token) Expired() bool {
	return time.Now().Unix() >= t.ExpiredAt
}

// Generate creates a new token.
func (t *Token) Generate() error {
	endpoint := t.HostUrl + "/v7/oauth/token"

	// Prepare form data
	form := url.Values{}
	form.Set("grant_type", "client_credentials")
	form.Set("client_id", t.ClientID)
	form.Set("client_secret", t.ClientSecret)

	// Create request
	req, err := http.NewRequest("POST", endpoint, bytes.NewBufferString(form.Encode()))
	if err != nil {
		return err
	}

	// Set headers
	req.Header.Set("Content-Type", "application/x-www-form-urlencoded")
	req.Header.Set("x-market-code", MarketCode)

	// Make request
	client := &http.Client{Timeout: 10 * time.Second}
	resp, err := client.Do(req)
	if err != nil {
		return err
	}
	defer resp.Body.Close()

	// Read response
	body, err := io.ReadAll(resp.Body)
	if err != nil {
		return err
	}

	if resp.StatusCode != http.StatusOK {
		return errors.New("failed to get access token: " + string(body))
	}

	// Parse JSON response
	var result generateResponse
	if err := json.Unmarshal(body, &result); err != nil {
		return err
	}

	if result.AccessToken == "" {
		return errors.New("empty access token in response")
	}

	// Save bearer token and expiration
	t.Bearer = result.AccessToken
	t.ExpiredAt = time.Now().Add(time.Duration(result.ExpiresIn) * time.Second).Unix()

	return nil
}
