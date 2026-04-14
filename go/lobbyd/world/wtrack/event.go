package wtrack

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"database/sql"
	"errors"
	"fs1/cms"
	"fs1/lobbyd/gconf"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/session"
	"fs1/lobbyd/social/ranking"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world/wunlock"
)

func getEvents(userId cms.FUserId, myTrack *genv.FTrack) error {
	if err := wdb.GetSummonEvents(userId, myTrack); err != nil {
		return err
	}

	for _, evt := range myTrack.EventMap {
		if err := getDgEvents(userId, evt.Row, evt); err != nil {
			return err
		}
	}

	return nil
}

func RefreshEvent(userId cms.FUserId, store *genv.FStore) error {
	// remove expired events
	myTrack := store.Track
	for _, myEvent := range myTrack.EventMap {
		if cms.IsEventUiExpired(myEvent.Row) {
			delete(myTrack.EventMap, myEvent.Row.No)

			if myEvent.Row.AchvQuestPackNoRow != nil {
				delete(myTrack.AchievementMap, myEvent.Row.AchvQuestPackNoRow.No)
			}

			// TODO: 기간 만료된 row 를 db에서 제거하고 있지 않은데 어떻게 할지 결정 필요
		}
	}

	// add playable new events
	for _, packRow := range cms.EventTemplatePack {
		if !cms.IsValidRegion(packRow.Regions, gconf.Locale) {
			continue
		}

		if cms.IsEventPlayExpired(packRow) {
			continue
		}

		if packRow.UnlockNoRow.UseDisable && !wunlock.IsEventUnlocked(packRow, store) {
			continue
		}

		if _, ok := myTrack.EventMap[packRow.No]; ok {
			continue
		}

		myEvent := genv.NewDefaultEvent(packRow)

		for _, board := range myEvent.Summon.Boards {
			if err := wdb.InsertSummonEvent(userId, board); err != nil {
				return err
			}
		}

		if err := getDgEvents(userId, packRow, myEvent); err != nil {
			return err
		}

		myTrack.EventMap[packRow.No] = myEvent

		if packRow.AchvQuestPackNoRow != nil {
			if _, ok := myTrack.AchievementMap[packRow.AchvQuestPackNoRow.No]; !ok {
				ach := genv.NewDefaultAchievement(packRow.AchvQuestPackNoRow)
				if err := wdb.InsertAchievement(userId, ach); err != nil {
					return err
				}
				myTrack.AchievementMap[packRow.AchvQuestPackNoRow.No] = ach
			}
		}
	}

	return nil
}

func IsShopInEventPeriod(row *cms.FShopRow, myTrack *genv.FTrack) bool {
	// 임시로 항상 true 반환
	// for _, myEvent := range myTrack.EventMap {
	// 	if cms.IsEventUiExpired(myEvent.Row) {
	// 		continue
	// 	}

	// 	for _, subRow := range myEvent.Row.EventTemplateNoRows {
	// 		if subRow.ShopPackNo != row.ShopPackNo {
	// 			continue
	// 		}
	// 		return !cms.IsSubEventExpired(subRow)
	// 	}
	// }
	// return false
	return true
}

func RegisterDgEventRanking(s *session.FSession, eventTemplatePackRow *cms.FEventTemplatePackRow,
	score float64, resetCount int) error {

	myHero := s.Store().User

	// 랭킹 등록이 안 된 상태라면 무시
	if !myHero.IsRegisteredRanking() {
		return nil
	}

	if eventTemplatePackRow.DgRankingPackNoRow == nil {
		return nil
	}

	userId := s.UserId()

	// 레디스에 등록
	ranking.SaveDgEvent(s, eventTemplatePackRow.DgRankingPackNoRow.RankingType, score, resetCount)

	// RDB ranking_rewards 에 insert
	wdb.InsertIgnoreRankingReward(userId, eventTemplatePackRow.DgRankingPackNo)

	return nil
}

func getDgEvents(userId cms.FUserId, evtTemplPackRow *cms.FEventTemplatePackRow, myEvent *genv.FEvent) error {
	evts, err := wdb.LoadDgEvents(userId, evtTemplPackRow)
	if err != nil && !errors.Is(err, sql.ErrNoRows) {
		return err
	}
	myEvent.Dungeon = evts

	return nil
}
*/
