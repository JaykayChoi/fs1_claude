// global variables, constants, structs to remove package dependency
package genv

import (
	"fmt"
	"fs1/cms"
	"fs1/proto/co"

	"github.com/google/uuid"
)

type FGameClient struct {
	DeviceId uuid.UUID
	Platform cms.EClientPlatform
	Lang     cms.EClientLanguage
	Region   string
}

type FRankGuildFields struct {
	GuildName string
	// FS1: GuildEmblemNo cms.FGuildEmblemNo 미생성
}

type FRankUserGuild struct {
	UserId  cms.FUserId
	GuildId cms.FGuildId

	*FRankGuildFields
}

type ISession interface {
	AccountId() cms.FAccountId
	NumAccountId() int
	UserId() cms.FUserId
	NumUserId() int
	ServerId() cms.FServerId
	NumServerId() int
	Store() *FStore
	Client() *FGameClient
	AccPlayTimeSec() int
	CanLogItemDiff() bool
	UrlPath() string
}

var GConsumeAd func(s ISession) error
var GWdbUpdatePlayTrack func(userId cms.FUserId, playTracks map[string]int32) error
var GGetRankGuildFields func(guildId cms.FGuildId) *FRankGuildFields
var GGetGuildIds func() []cms.FGuildId
var GGetGuildLv func(guildId cms.FGuildId) int
var GFriendLvUp func(userId cms.FUserId, newLv int)

// set by server.go
var GGetProtoRegServerFn func(serverId cms.FServerId, out *co.FRegServer) error
var GLogMetrics func()
var GIncCcu func(serverId cms.FServerId)
var GDecCcu func(serverId cms.FServerId)

// set by guild.go
var GGetGuildMemberUserIds func(guildId cms.FGuildId) []cms.FUserId

func ValidateGameClient(packet *co.FLoginClient) (*FGameClient, error) {
	var platform cms.EClientPlatform
	if err := platform.Set(packet.Platform); err != nil {
		return nil, fmt.Errorf("invalid platform %s", packet.Platform)
	}

	deviceId, err := uuid.Parse(packet.DeviceId)
	if err != nil {
		return nil, fmt.Errorf("device id: %w", err)
	}

	return &FGameClient{
		DeviceId: deviceId,
		Platform: platform,
		Lang:     packet.Lang,
		Region:   packet.Region,
	}, nil
}
