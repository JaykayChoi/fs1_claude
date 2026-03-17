package g2l

import (
	"fs1/cms"
	"fs1/proto/co"
)

var ProtocolVersion int32 = 1

type FGetBlockExceptGm struct {
}

type FClearBlockExceptGm struct {
}

type FKickoutAccount struct {
	AccountId cms.FAccountId
	BanStatus cms.EGmBanStatus
	Reason    string
}

type FPunishRanking struct {
	UserId   cms.FUserId
	ServerId cms.FServerId
}

type FSystemGmMsg struct {
	L10NMsg co.FL10NMsg
}
