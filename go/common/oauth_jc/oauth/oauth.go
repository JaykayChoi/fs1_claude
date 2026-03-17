package oauth

import (
	"crypto/rsa"
	"crypto/x509"
	"encoding/base64"
	"errors"
	"sync"
	"time"

	"github.com/golang-jwt/jwt/v5"
	"github.com/lestrrat-go/jwx/jwk"
)

type FOauthId struct {
	Id            string
	Name          string // apple login의 경우 클라이언트가 id token 생성시 명시적으로 name을 요청해야 값이 있음
	Email         string
	EmailVerified bool
}

type FCachedKey struct {
	Key       *rsa.PublicKey
	ExpiresAt time.Time
}

const (
	DefaultCacheDuration = 6 * time.Hour // 기본 캐시 만료 시간
)

var (
	gKeyCache = make(map[string]FCachedKey)
	gCacheMux = sync.Mutex{}

	ErrTokenExpired     = errors.New("token has expired")
	ErrTokenNotValidYet = errors.New("token is not valid yet")
)

func GetCachedKey(kid string) (*rsa.PublicKey, bool) {
	gCacheMux.Lock()
	defer gCacheMux.Unlock()

	if cachedKey, exists := gKeyCache[kid]; exists {
		if time.Now().Before(cachedKey.ExpiresAt) {
			return cachedKey.Key, true
		}
	}
	return nil, false
}

func SetCachedKey(kid string, publicKey *rsa.PublicKey, selectedKey jwk.Key) {
	gCacheMux.Lock()
	defer gCacheMux.Unlock()

	expiresAt := getExpiresAt(selectedKey)
	gKeyCache[kid] = FCachedKey{Key: publicKey, ExpiresAt: expiresAt}
}

func Valid(c *jwt.RegisteredClaims) error {
	// 만료 시간(exp) 체크
	if c.ExpiresAt != nil && time.Now().After(c.ExpiresAt.Time) {
		return ErrTokenExpired
	}

	// 유효 시작 시간(nbf) 체크
	if c.NotBefore != nil && time.Now().Before(c.NotBefore.Time) {
		return ErrTokenNotValidYet
	}

	// 발급 시간(iat) 체크
	if c.IssuedAt != nil && time.Now().Before(c.IssuedAt.Time) {
		return ErrTokenNotValidYet
	}

	// 유효성 검사 통과
	return nil
}

// X.509 인증서에서 만료 시간 확인
func getExpiresAt(key jwk.Key) time.Time {
	expiresAt := time.Now().Add(DefaultCacheDuration)

	if x5c, ok := key.Get("x5c"); ok {
		certChain := x5c.([]interface{})
		if len(certChain) > 0 {
			certData, err := base64.StdEncoding.DecodeString(certChain[0].(string))
			if err != nil {
				return expiresAt
			}
			cert, err := x509.ParseCertificate(certData)
			if err != nil {
				return expiresAt
			}
			expiresAt = cert.NotAfter // 인증서 만료 시간
		}
	}

	return expiresAt
}
