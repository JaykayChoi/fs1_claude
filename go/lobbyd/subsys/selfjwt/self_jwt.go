package selfjwt

import (
	"crypto/rsa"
	"crypto/x509"
	"encoding/pem"
	"errors"
	"fmt"
	"fs1/cms"
	"fs1/lobbyd/gconf"
	"os"
	"time"

	"github.com/golang-jwt/jwt/v5"
)

type CustomClaims struct {
	AccountId cms.FAccountId `json:"account_id"`
	AppleId   string         `json:"apple_id"`
	GoogleId  string         `json:"google_id"`
	Email     string         `json:"email"`
	jwt.RegisteredClaims
}

type FSelfJWT struct {
	Issuer          string
	PrivateKey      *rsa.PrivateKey
	PublicKey       *rsa.PublicKey
	RefreshInterval time.Duration
}

var gSelfJWT FSelfJWT

func Init() error {
	if !gconf.SelfJWTConfig.Enabled {
		return nil
	}

	privateKey, err := loadPrivateKey()
	if err != nil {
		return err
	}

	publicKey, err := loadPublicKey()
	if err != nil {
		return err
	}

	refreshIntervalInMin := gconf.SelfJWTConfig.RefreshIntervalInMin
	if refreshIntervalInMin < 10 {
		return fmt.Errorf("Too small JWT refresh interval in minute: %d", refreshIntervalInMin)
	}

	gSelfJWT = FSelfJWT{
		Issuer:          gconf.SelfJWTConfig.Issuer,
		PrivateKey:      privateKey,
		PublicKey:       publicKey,
		RefreshInterval: time.Duration(refreshIntervalInMin) * time.Minute,
	}

	return nil
}

func GenerateAccessTokenForApple(accountId cms.FAccountId, appleId string) (string, error) {
	return generateAccessToken(accountId, appleId, "", "")
}

func GenerateAccessTokenForGoogle(accountId cms.FAccountId, googleId string) (string, error) {
	return generateAccessToken(accountId, "", googleId, "")
}

func GenerateAccessTokenForEmail(accountId cms.FAccountId, email string) (string, error) {
	return generateAccessToken(accountId, "", "", email)
}

// RSA Access Token 검증
func ValidateAccessToken(tokenString string) (*CustomClaims, error) {
	if !gconf.SelfJWTConfig.Enabled {
		return nil, fmt.Errorf("selfJWT is disabled.")
	}

	token, err := jwt.ParseWithClaims(tokenString, &CustomClaims{}, func(token *jwt.Token) (interface{}, error) {
		return gSelfJWT.PublicKey, nil
	})

	if err != nil || !token.Valid {
		return nil, fmt.Errorf("invalid token: %v", err)
	}

	claims, ok := token.Claims.(*CustomClaims)
	if !ok {
		return nil, errors.New("invalid claims type")
	}

	return claims, nil
}

// RSA 비밀키 로드
func loadPrivateKey() (*rsa.PrivateKey, error) {
	data, err := os.ReadFile(gconf.SelfJWTConfig.PrivateKeyFile)
	if err != nil {
		return nil, err
	}
	block, _ := pem.Decode(data)
	if block == nil {
		return nil, errors.New("invalid private key")
	}

	switch block.Type {
	case "RSA PRIVATE KEY":
		// PKCS#1
		return x509.ParsePKCS1PrivateKey(block.Bytes)

	case "PRIVATE KEY":
		// PKCS#8
		key, err := x509.ParsePKCS8PrivateKey(block.Bytes)
		if err != nil {
			return nil, err
		}
		rsaKey, ok := key.(*rsa.PrivateKey)
		if !ok {
			return nil, errors.New("not RSA private key")
		}
		return rsaKey, nil

	default:
		return nil, errors.New("unsupported key type: " + block.Type)
	}
}

// RSA 공개키 로드
func loadPublicKey() (*rsa.PublicKey, error) {
	data, err := os.ReadFile(gconf.SelfJWTConfig.PublicKeyFile)
	if err != nil {
		return nil, err
	}
	block, _ := pem.Decode(data)
	if block == nil {
		return nil, errors.New("invalid public key")
	}
	pubInterface, err := x509.ParsePKIXPublicKey(block.Bytes)
	if err != nil {
		return nil, err
	}
	pubKey, ok := pubInterface.(*rsa.PublicKey)
	if !ok {
		return nil, errors.New("not RSA public key")
	}
	return pubKey, nil
}

// RSA Access Token 발급
func generateAccessToken(accountId cms.FAccountId, appleId string, googleId string, email string) (string, error) {
	if !gconf.SelfJWTConfig.Enabled {
		return "", fmt.Errorf("selfJWT is disabled.")
	}

	claims := CustomClaims{
		AccountId: accountId,
		AppleId:   appleId,
		GoogleId:  googleId,
		Email:     email,
		RegisteredClaims: jwt.RegisteredClaims{
			Issuer:    gSelfJWT.Issuer,
			IssuedAt:  jwt.NewNumericDate(time.Now()),
			ExpiresAt: jwt.NewNumericDate(time.Now().Add(gSelfJWT.RefreshInterval)),
		},
	}

	token := jwt.NewWithClaims(jwt.SigningMethodRS256, claims)
	return token.SignedString(gSelfJWT.PrivateKey)
}
