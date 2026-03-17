package google

import (
	"github.com/golang-jwt/jwt/v5"
)

const (
	// 구글의 공개 키 엔드포인트
	tokenEndpoint     = "https://oauth2.googleapis.com/token"
	googleJWKEndpoint = "https://www.googleapis.com/oauth2/v3/certs"
	googleIssuer      = "https://accounts.google.com"
)

type TokenRequest struct {
	Code         string `json:"code"`
	ClientId     string `json:"client_id"`
	ClientSecret string `json:"client_secret"`
	RedirectUri  string `json:"redirect_uri"`
	GrantType    string `json:"grant_type"`
}

type TokenResponse struct {
	IDToken      string `json:"id_token"`
	AccessToken  string `json:"access_token"`
	ExpiresIn    int    `json:"expires_in"`
	RefreshToken string `json:"refresh_token,omitempty"`
	Scope        string `json:"scope"`
	TokenType    string `json:"token_type"`
}

type IDTokenClaims struct {
	jwt.RegisteredClaims // JWT 표준 등록된 클레임 (iss, sub, exp 등)

	Email          string `json:"email"`          // 사용자 이메일
	EmailVerified  bool   `json:"email_verified"` // 이메일 확인 여부
	FullName       string `json:"name"`           // 사용자 전체 이름 (Google에서는 "name" 필드로 제공)
	Picture        string `json:"picture"`        // 사용자 프로필 사진 URL
	Locale         string `json:"locale"`         // 사용자의 언어/로케일 정보
	GoogleIssuer   string `json:"iss"`            // 발급자 (Google의 issuer)
	GoogleAudience string `json:"aud"`            // 대상 (Google의 audience)
	GoogleClientId string `json:"azp"`            // 클라이언트 ID (Google에서 사용할 클라이언트 ID)
}
