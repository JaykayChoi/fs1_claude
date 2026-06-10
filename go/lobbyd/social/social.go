package social

import (
	"fs1/lobbyd/social/friend"
	"fs1/lobbyd/social/server"
)

func Init() error {
	if err := server.Init(); err != nil {
		return err
	}

	// FS1: lookup/guild/battlefield/ranking 미구현

	if err := friend.Init(); err != nil {
		return err
	}

	return nil
}

func Shutdown() {
	// FS1: ranking 미구현
}
