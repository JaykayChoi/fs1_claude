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
		kid := t.Header["kid"].(string) // JWT 헤더에서 키 ID 추출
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

	oauthId := &oauth.FOauthId{
		Id:            idToken.Claims.(*IDTokenClaims).Subject,
		Name:          idToken.Claims.(*IDTokenClaims).Name,
		Email:         idToken.Claims.(*IDTokenClaims).Email,
		EmailVerified: idToken.Claims.(*IDTokenClaims).EmailVerified.Value(),
	}

	return oauthId, err
}
