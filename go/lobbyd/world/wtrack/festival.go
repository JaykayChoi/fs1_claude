package wtrack

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"fs1/cms"
	"fs1/common/zapper"
	"fs1/lobbyd/gconf"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/session"
	"fs1/lobbyd/social/ranking"
	"fs1/lobbyd/wdb"
	"time"
)

func accumulateToFestivalDiff(s genv.ISession, festivalType cms.EFestivalType, added int,
	trackDiff *genv.FTrackDiff) {

	track := s.Store().Track
	serverAge := s.Store().Hero.RegServer.ServerAge
	for _, row := range cms.FestivalScheduleByType {
		if row.FestivalPackNoRow.FestivalType != festivalType {
			continue
		}

		if cms.IsFestivalExpired(row, serverAge) {
			continue
		}

		oldDiff, ok := trackDiff.Festival.ScheduleMap[row.No]
		if ok {
			oldDiff.Score += added
		} else {
			myFestival, ok := track.FestivalScheduleMap[row.No]
			if ok {
				newDiff := &genv.FFestivalSchedule{
					Row:          row,
					ResetCounter: myFestival.ResetCounter,
					Score:        myFestival.Score + added,
					RewardedStep: myFestival.RewardedStep,
				}
				trackDiff.Festival.ScheduleMap[row.No] = newDiff
			} else {
				zapper.Error("Festival schedule not found in track",
					"UserId", s.NumUserId(), "AccountId", s.NumAccountId(),
					"ServerId", s.NumServerId(),
					"FestivalScheduleNo", row.No)
				continue
			}
		}
	}
}

func applyFestivalDiff(s *session.FSession, diff *genv.FFestivalDiff) {
	track := s.Store().Track
	for _, diff := range diff.ScheduleMap {
		track.FestivalScheduleMap[diff.Row.No] = diff
		RegisterFestivalRanking(s, diff.Row, uint64(diff.Score))
	}
}

func RegisterFestivalStageRankingIfNeeded(s *session.FSession) error {
	myHero := s.Store().Hero

	// 랭킹 등록이 안 된 상태라면 무시
	if !myHero.IsRegisteredRanking() {
		return nil
	}

	serverAge := s.Store().Hero.RegServer.ServerAge

	for _, row := range cms.FestivalScheduleByType {
		if row.FestivalPackNoRow.FestivalType != cms.FestivalTypeStage {
			continue
		}

		if cms.IsFestivalExpired(row, serverAge) {
			continue
		}

		ranking.SaveFestivalStage(s)
		wdb.InsertIgnoreRankingReward(s.UserId(), row.FestivalPackNoRow.RankingPackNo)

		break
	}

	return nil
}

func RegisterFestivalRanking(
	s *session.FSession, festivalScheduleRow *cms.FFestivalScheduleRow, score uint64) error {
	myHero := s.Store().Hero

	// 랭킹 등록이 안 된 상태라면 무시
	if !myHero.IsRegisteredRanking() {
		return nil
	}

	if festivalScheduleRow.FestivalPackNoRow.FestivalType != cms.FestivalTypeStage {
		if score > ranking.GMaxOriScoreForSoftTieBreak {
			zapper.Error("Festival score is too high", "AccountId", s.NumAccountId(),
				"UserId", s.NumUserId(), "ServerId", s.NumServerId(),
				"Score", score)
		}
	}

	userId := s.UserId()
	serverAge := s.Store().Hero.RegServer.ServerAge
	endDate := cms.GetFestivalEndDate(festivalScheduleRow, int32(serverAge), gconf.ResetCycleHour, time.Now())

	// 정산까지 몇 초나 남았는지 계산하여 시간 점수로 사용
	remainSeconds := uint64(time.Until(endDate).Seconds())

	// 레디스에 등록
	festivalType := festivalScheduleRow.FestivalPackNoRow.FestivalType
	resetContent, _ := cms.MapFestivalTypeToResetContent(festivalType)
	ranking.SaveFestival(s, resetContent, score, remainSeconds)

	// RDB ranking_rewards 에 insert
	wdb.InsertIgnoreRankingReward(userId, festivalScheduleRow.FestivalPackNoRow.RankingPackNo)

	return nil
}

func ApplyFestivalRewardedStep(
	s genv.ISession, festivalScheduleNo cms.FFestivalScheduleNo, rewardedStep int) *genv.FFestivalSchedule {
	track := s.Store().Track
	myFestival := track.FestivalScheduleMap[festivalScheduleNo]
	myFestival.RewardedStep = rewardedStep

	return myFestival
}

func RefreshFestival(s *session.FSession, myTrack *genv.FTrack) error {
	// remove expired festival
	serverAge := s.Store().Hero.RegServer.ServerAge
	for _, myFestival := range myTrack.FestivalScheduleMap {
		scheduleRow := myFestival.Row
		resetContent, _ := cms.MapFestivalTypeToResetContent(scheduleRow.FestivalPackNoRow.FestivalType)
		if cms.IsFestivalExpired(scheduleRow, serverAge) ||
			myFestival.ResetCounter != genv.GServerResetCounter(s.Store().Hero.RegServer.ServerId, resetContent) {

			delete(myTrack.FestivalScheduleMap, scheduleRow.No)
			err := wdb.DeleteFestival(s.UserId(), scheduleRow.No)
			if err != nil {
				return err
			}
		}
	}

	// add playable new festivals
	for _, scheduleRow := range cms.FestivalScheduleByType {
		if cms.IsFestivalExpired(scheduleRow, serverAge) {
			continue
		}

		if _, ok := myTrack.FestivalScheduleMap[scheduleRow.No]; !ok {
			myFestivalSchedule := genv.NewDefaultFestivalSchedule(
				scheduleRow, s.Store().Hero.RegServer.ServerId)
			myTrack.FestivalScheduleMap[scheduleRow.No] = myFestivalSchedule

			err := wdb.InsertFestival(s.UserId(), myFestivalSchedule.Row.No, myFestivalSchedule.ResetCounter)
			if err != nil {
				return err
			}
		}
	}

	return nil
}

func IsShopInFestivalPeriod(row *cms.FShopRow, s *session.FSession) bool {
	serverAge := s.Store().Hero.RegServer.ServerAge
	for _, myFestival := range s.Store().Track.FestivalScheduleMap {
		if cms.IsFestivalExpired(myFestival.Row, serverAge) {
			continue
		}

		if myFestival.Row.FestivalPackNoRow.MachiShopPackNo == row.ShopPackNo {
			return true
		}
	}
	return false
}
*/
