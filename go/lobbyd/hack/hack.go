package hack

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"fmt"
	"fs1/cms"
	"fs1/common/num"
	"fs1/common/zapper"
	"fs1/lobbyd/gconf"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"
)

const ColorValToIgnoreRanking = -1

func DetectRanking(s *session.FSession, rtype cms.ERankingType, colorVal float64) {
	if !gconf.AntiHack.DetectEnabled {
		return
	}

	if s.IsDevAccount() && gconf.AntiHack.DevAccountExcluded {
		return
	}

	if colorVal == ColorValToIgnoreRanking {
		return
	}

	cfg := &gconf.AntiHack.Ranking[rtype]
	if !cfg.IsSet {
		return
	}

	if cfg.IsAscending {
		if colorVal < cfg.GrayVal {
			return
		}
		if colorVal >= cfg.BlackVal {
			reportRanking(s, rtype, cms.HackColorBlack, colorVal)
		} else {
			reportRanking(s, rtype, cms.HackColorGray, colorVal)
		}
	} else {
		if colorVal > cfg.GrayVal {
			return
		}
		if colorVal <= cfg.BlackVal {
			reportRanking(s, rtype, cms.HackColorBlack, colorVal)
		} else {
			reportRanking(s, rtype, cms.HackColorGray, colorVal)
		}
	}
}

func reportRanking(s *session.FSession, rtype cms.ERankingType, color cms.EHackColor, val float64) {
	logRanking(s, rtype, color, val)

	if s.Hack().Color >= color {
		return
	}

	reason := rankingTypeToHackReason(rtype)

	myHack := s.Hack()
	myHack.Color = color
	myHack.Reason = reason

	if err := wdb.DetectHack(&wdb.FDetectedHack{
		AccountId: s.AccountId(),
		UserId:    s.UserId(),
		ServerId:  s.RegServer().ServerId,
		Color:     color,
		Reason:    reason,
		Comment:   makeRankingComment(rtype, val),
	}); err != nil {
		zapper.Error("Failed to register hack detection", "Error", err)
		return
	}
}

func rankingTypeToHackReason(rtype cms.ERankingType) cms.EHackReason {
	switch rtype {
	case cms.RankingTypeStage:
		return cms.HackReasonStageTime
	case cms.RankingTypeAntMagic:
		return cms.HackReasonDgScore
	case cms.RankingTypeAntPhysical:
		return cms.HackReasonDgScore
	case cms.RankingTypeFestivalStage:
		return cms.HackReasonStageTime
	case cms.RankingTypeEventDg1:
		return cms.HackReasonDgScore
	case cms.RankingTypeEventDg2:
		return cms.HackReasonDgScore
	case cms.RankingTypeDgMain1:
		return cms.HackReasonDgScore
	case cms.RankingTypeDgMain2:
		return cms.HackReasonDgScore
	default:
		return cms.HackReasonNone
	}
}

func makeRankingComment(rtype cms.ERankingType, colorVal float64) string {
	return fmt.Sprintf("ranking %s with value %s", rtype.String(),
		num.FormatLargeFloat64(colorVal))
}

func logRanking(s *session.FSession, rtype cms.ERankingType, color cms.EHackColor, val float64) {
	zapper.Info(
		"Hack detected",
		"AccountId", s.NumAccountId(),
		"UserId", s.NumUserId(),
		"ServerId", s.NumServerId(),
		"Color", color.String(),
		"Value", val,
		"RankingType", rtype.String(),
	)
}
*/
