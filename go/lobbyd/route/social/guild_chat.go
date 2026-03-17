package social

import (
	"fs1/cms"
	"fs1/lobbyd/session"
	"fs1/lobbyd/subsys/notifier"
)

func joinGuildChannel(userId cms.FUserId, guildId cms.FGuildId) error {
	if !session.IsOnlineByUserId(userId) {
		return nil
	}

	return notifier.JoinGuildChannel(userId, guildId)
}

func leaveGuildChannel(userId cms.FUserId, guildId cms.FGuildId) error {
	if !session.IsOnlineByUserId(userId) {
		return nil
	}

	return notifier.LeaveGuildChannel(userId, guildId)
}
