package ranking

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"fmt"
	"fs1/cms"
	"fs1/lobbyd/gconf"
	"fs1/lobbyd/hack"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/wredis"
)

func SaveDgMain(s *session.FSession, dbMain *wdb.FDbDgMainScore) error {
	myHero := s.Store().Hero
	rankingPackRow := dbMain.MainCatRow.RankingPackNoRow
	if rankingPackRow == nil {
		return nil
	}

	userId := dbMain.UserId
	serverId := myHero.RegServer.ServerId
	resetCounter := int(dbMain.Score.ResetCounter)
	score := dbMain.Score.HighestScore

	switch rankingPackRow.RankingType {
	case cms.RankingTypeDgMain1:
		hack.DetectRanking(s, cms.RankingTypeDgMain1, score)
	case cms.RankingTypeDgMain2:
		hack.DetectRanking(s, cms.RankingTypeDgMain2, score)
	default:
		return fmt.Errorf("cannot save dg main ranking for invalid ranking type: %v",
			rankingPackRow.RankingType)
	}

	if s.IsSavingRankingBlocked() {
		score = GDamageMinScore
	}

	return wredis.SaveDgMain(userId, serverId, rankingPackRow.RankingType, resetCounter, score,
		dbMain.FinishedTime)
}

func GetMyDgMainRank(userId cms.FUserId, serverId cms.FServerId,
	rankPackRow *cms.FRankingPackRow, resetCounter int) (int, error) {
	if rankPackRow == nil {
		return 0, nil
	}
	return wredis.GetMyDgMainRank(userId, serverId, rankPackRow.RankingType, resetCounter)
}

func GetDgMainRank(userId cms.FUserId, serverId cms.FServerId,
	rankPackRow *cms.FRankingPackRow, resetCounter int) (*wdb.FPlayerRank, error) {
	if rankPackRow == nil {
		return nil, nil
	}
	return wredis.GetDgMainRank(userId, serverId, rankPackRow.RankingType, resetCounter)
}

func initDgMain() error {
	if err := removeOldRedisWithCounter(
		gconf.DgMainRanking.ThresholdToRemoveOld,
		cms.ResetContentDgWeekly,
		wredis.GDgMainRankingKeyPattern); err != nil {
		return err
	}

	for _, catRow := range cms.DgMainCategoryArr {
		if catRow.RankingPackNoRow == nil {
			continue
		}
		rankingType := catRow.RankingPackNoRow.RankingType
		switch rankingType {
		case cms.RankingTypeDgMain1:
			if err := initDgMainImpl(rankingType, wredis.GCommonRankerHeroFields); err != nil {
				return err
			}
		case cms.RankingTypeDgMain2:
			if err := initDgMainImpl(rankingType, wredis.GCommonRankerHeroFields); err != nil {
				return err
			}
		}
	}

	return nil
}

func initDgMainImpl(rankingType cms.ERankingType, heroFields []string) error {
	man := &FManager[*wdb.FPlayerRank]{}
	gManagers[rankingType] = man

	newPlayerFn := func(base *wdb.FBasePlayerRank) *wdb.FPlayerRank {
		player := &wdb.FPlayerRank{}
		player.Init(base)
		return player
	}

	if err := man.init(&fInitManParam[*wdb.FPlayerRank]{
		name:           wredis.MakeDgMainRankingName(rankingType),
		conf:           &gconf.DgMainRanking,
		rankingType:    rankingType,
		resetContent:   cms.ResetContentDgWeekly,
		keyScorePolicy: eKeyScorePolicyIgnoreTieResetRank,
		heroFields:     heroFields,
		newPlayerFn:    newPlayerFn,
		cmpPlayerFn:    cmpPlayerRank,
	}); err != nil {
		return err
	}

	gManagers[rankingType] = man

	return nil
}
*/
