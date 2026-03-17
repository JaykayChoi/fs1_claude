package botv2m

import (
	"fs1/proto/botco"
)

var ProtocolVersion int32 = 1

type FLogout struct {
}

type FGetStartFlags struct {
}

type FStop struct {
}

type FListBots struct {
}

type FListPackets struct {
}

type FGetBot struct {
	Index int32
}
