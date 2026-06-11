package google

import (
	"bytes"
	"context"
	"crypto/rsa"
	"encoding/json"
	"errors"
	"fmt"
	"io"
	"fs1/common/oauth_jc/oauth"
	"net/http"

	"github.com/golang-jwt/jwt/v5"
	"github.com/lestrrat-go/jwx/jwk"
)

func ExchangeAuthCodeForIDToken(clientId string, clientSecret string, authCode string) (string, string, error) {
	// 요청 데이터 생성
	requestBody := TokenRequest{
		Code:         authCode,
		ClientId:     clientId,
		ClientSecret: clientSecret,
		RedirectUri:  "urn:ietf:wg:oauth:2.0:oob",
		GrantType:    "authorization_code",
	}

	// JSON으로 변환
	_, err := json.Marshal(requestBody)
	if err != nil {
		return "", "", fmt.Errorf("failed to marshal request body: %v", err)
	}

	bodyStr := fmt.Sprintf("code=%s&client_id=%s&client_secret=%s&redirect_uri=https://localhost:9001/code&grant_type=authorization_code&scope=openid%%20email", authCode, clientId, clientSecret)
	// HTTP POST 요청
	//resp, err := http.Post(tokenEndpoint, "application/x-www-form-urlencoded", bytes.NewBuffer(body))
	resp, err := http.Post(tokenEndpoint, "application/x-www-form-urlencoded", bytes.NewBuffer([]byte(bodyStr)))
	if err != nil {
		return "", "", fmt.Errorf("failed to send POST request: %v", err)
	}
	defer resp.Body.Close()

	// 응답 확인
	if resp.StatusCode != http.StatusOK {
		bodyBytes, _ := io.ReadAll(resp.Body)
		return "", "", fmt.Errorf("failed to exchange auth code, status: %d, response: %s", resp.StatusCode, string(bodyBytes))
	}

	// 응답 데이터 파싱
	body, err := io.ReadAll(resp.Body)
	if err != nil {
		return "", "", fmt.Errorf("failed to read response body: %v", err)
	}

	var tokenResponse TokenResponse
	err = json.Unmarshal(body, &tokenResponse)
	if err != nil {
		return "", string(body), fmt.Errorf("failed to decode response body: %v", err)
	}

	// `idToken` 반환
	return tokenResponse.IDToken, string(body), nil
}

func VerifyGoogleToken(token string) (*oauth.FOauthId, error) {
	idToken, err := jwt.ParseWithClaims(token, &IDTokenClaims{}, func(t *jwt.Token) (interface{}, error) {
		kid, ok := t.Header["kid"].(string) // JWT 헤더에서 키 ID 추출
		if !ok {
			return nil, errors.New("missing or non-string kid header")
		}
		claims, ok := t.Claims.(*IDTokenClaims)
		if !ok {
			return nil, errors.New("invalid claims type")
		}
		// 클레임 유효성 검증
		validator := jwt.NewValidator()
		err := validator.Validate(claims)
		if err != nil {
			return nil, fmt.Errorf("google validate err: %v", err.Error())
		}

		if err := oauth.Valid(&claims.RegisteredClaims); err != nil {
			return nil, fmt.Errorf("google claims error: %v", err.Error())
		}

		// 캐시에서 키 검색
		if cachedKey, found := oauth.GetCachedKey(kid); found {
			return cachedKey, nil
		}

		// 구글의 공개 키를 가져와 서명 검증
		set, err := jwk.Fetch(context.Background(), googleJWKEndpoint) // JWK 가져오기
		if err != nil {
			return nil, err
		}
		selectedKey, found := set.LookupKeyID(kid)
		if !found {
			return nil, errors.New("could not find matching public key")
		}

		pubKey := &rsa.PublicKey{}
		err = selectedKey.Raw(pubKey)
		if err != nil {
			return nil, err
		}

		oauth.SetCachedKey(kid, pubKey, selectedKey)

		return pubKey, nil
	})

	if err != nil {
		return nil, err
	}
	if idToken == nil || !idToken.Valid {
		return nil, errors.New("google token invalid")
	}

	claims, ok := idToken.Claims.(*IDTokenClaims)
	if !ok {
		return nil, errors.New("invalid claims type")
	}

	oauthId := &oauth.FOauthId{
		Id:            claims.Subject,
		Name:          claims.FullName,
		Email:         claims.Email,
		EmailVerified: claims.EmailVerified,
	}

	// 토큰이 유효하면 반환
	return oauthId, nil
}
