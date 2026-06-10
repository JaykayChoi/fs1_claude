package gconf

import (
	"fmt"
	"strings"
)

type EReqMethodSessionId uint8

const (
	SessionIdByHeader EReqMethodSessionId = iota
	SessionIdByJson
	MaxReqMethodSessionId
)

var gStrsReqMethodSessionId = [...]string{
	"Header",
	"Json",
}

func (this EReqMethodSessionId) String() string {
	if this < MaxReqMethodSessionId {
		return gStrsReqMethodSessionId[this]
	}

	return fmt.Sprintf("EReqMethodSessionId(%d)", this)
}

func toReqMethodSessionId(str string) (EReqMethodSessionId, error) {
	for i, v := range gStrsReqMethodSessionId {
		if strings.EqualFold(v, str) {
			return EReqMethodSessionId(i), nil
		}
	}

	return 0, fmt.Errorf("no EReqMethodSessionId: %v", str)
}
