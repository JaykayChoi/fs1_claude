package wdg

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"fs1/cms"
	"fs1/lobbyd/genv"
	"fs1/proto/co"
)

func IncQuestCountToDiff(myDungeon *genv.FDungeon, qd cms.EQuestDomain, qt cms.EQuestType,
	count, cond int, diff *genv.FQuestDiff) {
	if myDungeon == nil {
		return
	}

	switch qd {
	case cms.QuestDomainDgAnt:
		if qt == cms.QuestTypeKillMonType && cond > 0 {
			// 개미굴03의 보상 퀘스트가 몹타입 처치 퀘이다.
			incDgAnt03RewardQuest(myDungeon, int32(count), cms.FMonTypePackNo(cond), diff)
		}
	}
}

func ApplyToQuest(myDungeon *genv.FDungeon, qd cms.EQuestDomain, diff *genv.FQuestDiff) {
	if myDungeon == nil {
		return
	}

	switch qd {
	case cms.QuestDomainDgAnt:
		applyDgAnt03RewardQuest(myDungeon, diff)
	}
}

// 개미굴03의 보상 퀘스트에 해당하는 몬스터 타입이면 카운트 증가
func incDgAnt03RewardQuest(myDungeon *genv.FDungeon, count int32, monTypePackNo cms.FMonTypePackNo, diff *genv.FQuestDiff) {
	// 개미굴03 던전 생성이 안되었으면 아래의 루프를 돌지않고 빠져 나간다.
	ant := myDungeon.Ants[cms.FDgAntPackNo(3)]
	if ant == nil {
		return
	}

	// 개미굴03 보상 테이블의 수록된 모든 몬스터 타입에 대해 루프를 돈다.
	for _, packRow := range cms.DgAnt03RewardPackArr {
		if monTypePackNo == packRow.MonTypePackNo {
			diff.DgAntCounts[int32(monTypePackNo)] += count
			break
		}
	}
}

func applyDgAnt03RewardQuest(myDungeon *genv.FDungeon, diff *genv.FQuestDiff) {
	ant := myDungeon.Ants[cms.FDgAntPackNo(3)]
	if ant == nil {
		return
	}
	for monTypePackNo, count := range diff.DgAntCounts {
		qEntry := ant.GetQuestEntry(monTypePackNo)
		if qEntry == nil {
			ant.SetQuestEntry(monTypePackNo, &co.FDgQuestEntry{
				// State는 지급받은 단계를 나타낸다. 0부터 시작해야 step 1의 보상이 지급된다.
				State: monTypePackNo,
				Step:  0,
				Count: count,
			})
		} else {
			qEntry.Count += count
		}
	}
	diff.DgAntCounts = make(map[int32]int32)
}
*/
