package apple

import (
	"encoding/json"
	"errors"

	"github.com/golang-jwt/jwt/v5"
)

const (
	AppleIss                       = "https://appleid.apple.com"
	idTokenVerificationKeyEndpoint = "https://appleid.apple.com/auth/keys"
)

type IDTokenClaims struct {
	jwt.RegisteredClaims
	AccessTokenHash string     `json:"at_hash"`
	AuthTime        int        `json:"auth_time"`
	Email           string     `json:"email"`
	IsPrivateEmail  BoolString `json:"is_private_email"`
	EmailVerified   BoolString `json:"email_verified,omitempty"`
	Name            string     `json:"name,omitempty"`
}

// BoolString is a type that can be unmarshalled from a JSON field that can be either a boolean or a string.
// It is used to unmarshal some fields in the Apple ID token that can be sent as either boolean or string.
// See https://developer.apple.com/documentation/sign_in_with_apple/sign_in_with_apple_rest_api/authenticating_users_with_sign_in_with_apple#3383773
type BoolString struct {
	BoolValue   bool
	StringValue string
	IsValidBool bool
}

func (bs *BoolString) UnmarshalJSON(data []byte) error {
	var b bool
	if err := json.Unmarshal(data, &b); err == nil {
		bs.BoolValue = b
		bs.IsValidBool = true
		return nil
	}

	var s string
	if err := json.Unmarshal(data, &s); err == nil {
		bs.StringValue = s
		return nil
	}

	return errors.New("json field can be either boolean or string")
}

func (bs *BoolString) Value() bool {
	if bs.IsValidBool {
		return bs.BoolValue
	}
	return bs.StringValue == "true"
}
