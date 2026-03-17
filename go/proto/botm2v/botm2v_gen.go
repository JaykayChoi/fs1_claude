package botm2v

import (
	"fs1/proto/botco"
)

var ProtocolVersion int32 = 1

type FError struct {
	Msg string
}

type FLogin struct {
	SessionId string
	Running   bool
}

type FLogout struct {
	Status string
}

type FStart struct {
}

type FStop struct {
}

type FGetBot struct {
	Index  int32
	Name   string
	HeroLv int32
}
