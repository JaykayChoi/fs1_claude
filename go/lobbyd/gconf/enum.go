package gconf

import (
	"fmt"
	"strings"
)

type EReqMethodSessionId uint8
type EReloadRankingMode uint8

const (
	SessionIdByHeader EReqMethodSessionId = iota
	SessionIdByJson
	MaxReqMethodSessionId
)

const (
	ReloadRankingDisabled EReloadRankingMode = iota
	ReloadRankingOnCondition
	ReloadRankingAlways
	MaxReloadRankingMode
)

var gStrsReqMethodSessionId = [...]string{
	"Header",
	"Json",
}

var gStrsReloadRankingMode = [...]string{
	"Disabled",
	"OnCondition",
	"Always",
}

func (this EReqMethodSessionId) String() string {
	if this < MaxReqMethodSessionId {
		return gStrsReqMethodSessionId[this]
	}

	return fmt.Sprintf("EReqMethodSessionId(%d)", this)
}

func (this EReloadRankingMode) String() string {
	if this < MaxReloadRankingMode {
		return gStrsReloadRankingMode[this]
	}

	return fmt.Sprintf("EReloadRankingMode(%d)", this)
}

func toReqMethodSessionId(str string) (EReqMethodSessionId, error) {
	for i, v := range gStrsReqMethodSessionId {
		if strings.EqualFold(v, str) {
			return EReqMethodSessionId(i), nil
		}
	}

	return 0, fmt.Errorf("no EReqMethodSessionId: %v", str)
}

func toReloadRankingMode(str string) (EReloadRankingMode, error) {
	for i, v := range gStrsReloadRankingMode {
		if strings.EqualFold(v, str) {
			return EReloadRankingMode(i), nil
		}
	}

	return 0, fmt.Errorf("no EReloadRankingMode: %v", str)
}
