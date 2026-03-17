package l2g

import (
	"fs1/cms"
	"fs1/proto/gm"
)

var ProtocolVersion int32 = 1

type FGetBlockExceptGm struct {
	Enable bool
}

type FClearBlockExceptGm struct {
}

type FKickoutAccount struct {
	AccountId cms.FAccountId
	KickedOut bool
}

type FPunishRanking struct {
	UserId   cms.FUserId
	ServerId cms.FServerId
}

type FSystemGmMsg struct {
}
