package galaxystore

import (
	"crypto/rsa"
	"crypto/x509"
	"encoding/json"
	"encoding/pem"
	"errors"
	"io"
	"net/http"
	"sync"
	"time"

	"github.com/golang-jwt/jwt/v5"
)

type FCreatedItem struct {
	AccessToken string `json:"accessToken"`
}

type FGenerateResponse struct {
	Ok          bool         `json:"ok"`
	CreatedItem FCreatedItem `json:"createdItem"`
}

// Token represents an Apple Provider Authentication Token (JSON Web Token).
type Token struct {
	KeyId    string
	keyBytes []byte
	HostUrl  string

	// internal variables
	sync.Mutex
	AuthKey   *rsa.PrivateKey
	ExpiredAt int64  // The token’s expiration time, in UNIX time.
	Bearer    string // Authorized bearer token
}

func (t *Token) WithConfig(c *StoreConfig, hostUrl string) {
	t.KeyId = c.KeyId
	t.keyBytes = c.KeyBytes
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

func (t *Token) CreateJWT() (string, error) {
	// 1. RSA 개인 키 로드 (이 부분은 정상 작동)
	block, _ := pem.Decode(t.keyBytes)
	if block == nil {
		return "", errors.New("failed to decode PEM block")
	}

	privateKey, err := x509.ParsePKCS8PrivateKey(block.Bytes)
	if err != nil {
		privateKey, err = x509.ParsePKCS1PrivateKey(block.Bytes)
		if err != nil {
			return "", errors.New("failed to parse private key")
		}
	}

	rsaPrivateKey, ok := privateKey.(*rsa.PrivateKey)
	if !ok {
		return "", errors.New("parsed key is not an RSA private key")
	}

	// AuthKey에 로드된 *rsa.PrivateKey 저장 (이 키로 서명해야 함)
	t.AuthKey = rsaPrivateKey

	now := time.Now()
	issuedAt := now.Unix()
	expiredAt := issuedAt + 1200

	// 2. JWT 생성: RS256 알고리즘 사용하도록 수정
	jwtToken := &jwt.Token{
		Header: map[string]interface{}{
			"alg": "RS256",
			"typ": "JWT",
		},

		Claims: jwt.MapClaims{
			"iss":    t.KeyId,
			"scopes": []string{"publishing", "gss"},
			"iat":    issuedAt,
			"exp":    expiredAt,
		},
		Method: jwt.SigningMethodRS256,
	}

	// 3. 서명: t.AuthKey(*rsa.PrivateKey)를 SignedString에 전달
	ret, err := jwtToken.SignedString(t.AuthKey)
	if err != nil {
		return "", err
	}

	return ret, nil
}

// Generate creates a new token.
func (t *Token) Generate() error {
	endpoint := t.HostUrl + "/auth/accessToken"

	jwtString, err := t.CreateJWT()
	if err != nil {
		return err
	}

	// Create request
	req, err := http.NewRequest("POST", endpoint, nil)
	if err != nil {
		return err
	}

	// Set headers
	req.Header.Set("Content-Type", "application/json")
	req.Header.Set("Authorization", "Bearer "+jwtString)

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
	var result FGenerateResponse
	if err := json.Unmarshal(body, &result); err != nil {
		return err
	}

	if result.Ok != true {
		return errors.New("empty access token in response")
	}

	// Save bearer token and expiration
	t.Bearer = result.CreatedItem.AccessToken
	t.ExpiredAt = time.Now().AddDate(0, 0, 30).Unix()

	return nil
}
