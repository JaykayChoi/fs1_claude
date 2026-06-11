package apple

import (
	"context"
	"crypto/rsa"
	"errors"
	"fs1/common/oauth_jc/oauth"

	"github.com/golang-jwt/jwt/v5"
	"github.com/lestrrat-go/jwx/jwk"
)

func VerifyAppleToken(token string) (*oauth.FOauthId, error) {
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
		validator := jwt.NewValidator(jwt.WithIssuer(AppleIss))
		err := validator.Validate(claims)
		if err != nil {
			return nil, err
		}

		if err := oauth.Valid(&claims.RegisteredClaims); err != nil {
			return nil, err
		}

		// 캐시에서 키 검색
		if cachedKey, found := oauth.GetCachedKey(kid); found {
			return cachedKey, nil
		}

		// get the public key for verifying the identity token signature
		set, err := jwk.Fetch(context.Background(), idTokenVerificationKeyEndpoint) // Jin 컨텍스트 기반으로 JWK 가져오기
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

	// A forged/expired token returns a non-nil err. Building an identity from a
	// failed parse would hand any caller that checks `oauthId != nil` an
	// authenticated attacker — fail closed BEFORE touching the claims.
	if err != nil {
		return nil, err
	}
	if idToken == nil || !idToken.Valid {
		return nil, errors.New("apple token invalid")
	}

	claims, ok := idToken.Claims.(*IDTokenClaims)
	if !ok {
		return nil, errors.New("invalid claims type")
	}

	oauthId := &oauth.FOauthId{
		Id:            claims.Subject,
		Name:          claims.Name,
		Email:         claims.Email,
		EmailVerified: claims.EmailVerified.Value(),
	}

	return oauthId, nil
}
