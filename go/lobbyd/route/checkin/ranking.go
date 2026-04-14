package checkin

/*
import (
	"fs1/cms"
	"fs1/lobbyd/gconf"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world"
	"fs1/lobbyd/world/wmail"
	"fs1/lobbyd/world/wpvp"
)

func refreshRanking(s *session.FSession) (bool, error) {
	store := s.Store()
	userId := s.UserId()
	serverId := store.User.RegServer.ServerId
	myCheckIn := store.CheckIn

	myCheckIn.Ranking.AdvRankCandi = genv.FRankCandi{}
	myCheckIn.Ranking.MateAdvRankCandi = genv.FRankCandi{}
	myCheckIn.Ranking.RewardMap = make(map[cms.FRankingPackNo]*genv.FRankingReward)

	if !store.User.IsRegisteredRanking() {
		return false, nil
	}

	if err := wdb.GetRankingCheckIn(serverId, userId, myCheckIn); err != nil {
		return false, err
	}

	// pvp
	wpvp.OnCheckIn(s)

	// adv
	stageRankingPackNo := cms.RankingPackRowsByType[cms.RankingTypeStage].No
	if dbCandi := prepareAdvRankCandi(store, &myCheckIn.Ranking.AdvRankCandi); dbCandi != nil {
		if err := wdb.RegisterRankCandi(userId, stageRankingPackNo, dbCandi); err != nil {
			return false, err
		}
		applyAdvRankCandi(store, &myCheckIn.Ranking.AdvRankCandi, dbCandi)
	}

	// mate adv
	if store.MateReg.Adv.CurrentStageRow != nil {
		mateStageRankingPackNo := cms.RankingPackRowsByType[cms.RankingTypeMateStage].No
		if dbCandi := prepareAdvRankCandi(store, &myCheckIn.Ranking.MateAdvRankCandi); dbCandi != nil {
			if gconf.GameRule.MateAdvRankingInCluster {
				dbCandi.ServerId = cms.FServerId(store.User.RegServer.ClusterId)
			}
			if err := wdb.RegisterRankCandi(userId, mateStageRankingPackNo, dbCandi); err != nil {
				return false, err
			}
			applyAdvRankCandi(store, &myCheckIn.Ranking.MateAdvRankCandi, dbCandi)
		}
	}

	hasRewardMail := false

	for _, reward := range myCheckIn.Ranking.RewardMap {
		if reward.RewardRow == nil {
			continue
		}
		if reward.IsMailed {
			continue
		}

		dbMail := wmail.PrepareRankingMail(userId, store.Mailbox, reward)
		if err := wdb.MailRankingReward(userId, reward, dbMail); err != nil {
			return hasRewardMail, err
		}

		wmail.ApplyToMailbox(store.Mailbox, dbMail)
		reward.IsMailed = true
		hasRewardMail = true
	}

	return hasRewardMail, nil
}

func prepareAdvRankCandi(store *genv.FStore, myCandi *genv.FRankCandi) *wdb.FRankCandi {
	resetCounter := world.ResetCounter(cms.ResetContentAdvWeekly)

	if myCandi.RecentRc == resetCounter {
		return nil
	}

	return &wdb.FRankCandi{
		ServerId: store.User.RegServer.ServerId,
		RecentRc: resetCounter,
	}
}

func applyAdvRankCandi(_ *genv.FStore, myCandi *genv.FRankCandi, dbCandi *wdb.FRankCandi) {
	myCandi.PrevRc = myCandi.RecentRc
	myCandi.RecentRc = dbCandi.RecentRc
}
*/
