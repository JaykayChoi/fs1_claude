package genv

// FS1: 이전 프로젝트의 퀘스트 시스템 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"encoding/binary"
	"fs1/cms"
	"fs1/proto/co"
)

type FJobQuestDiff struct {
	co.FJobQuest
	QuestPack  *FJobQuestPack
	QuestIndex int
}

type FQuestDiff struct {
	Jobs           []*FJobQuestDiff
	JobQuestStates [cms.MaxJobTreeWidth]uint64
	JobQuestCounts [cms.MaxJobTreeWidth][cms.MaxQuestsPerJob * 2]byte

	DgAntCounts map[int32]int32
}

func NewQuestDiff(session ISession) *FQuestDiff {
	myJob := session.Store().Job

	// Job quest
	diff := &FQuestDiff{
		Jobs:           make([]*FJobQuestDiff, 0),
		JobQuestStates: myJob.DbQuestStates,
	}
	for i := 0; i < int(cms.MaxJobTreeWidth); i++ {
		copy(diff.JobQuestCounts[i][:], myJob.DbQuestCounts[i])
	}

	// Dungeon quest
	diff.DgAntCounts = make(map[int32]int32)

	return diff
}

func NewQuestPackState(no cms.FJobQuestPackNo) uint64 {
	return uint64(no) << 59
}

func PutQuestStateCount(index int, srcState cms.EQuestState, srcCount uint16,
	dstState *uint64, dstCounts []byte) {

	mask := uint64(3) << (index * 2)
	*dstState &= ^mask
	*dstState |= uint64(srcState) << (index * 2)

	binary.LittleEndian.PutUint16(dstCounts[index*2:index*2+2], srcCount)
}

func PutQuestStateAll(dstStateAll *uint64, index int32, state cms.EJobQuestPackState) {
	mask := uint64(3) << (index * 2)
	*dstStateAll &= ^mask
	*dstStateAll |= uint64(state) << (index * 2)
}

func (this *FQuestDiff) FindJob(questNo cms.FJobQuestNo) *FJobQuestDiff {
	for i := range this.Jobs {
		if this.Jobs[i].No == questNo {
			return this.Jobs[i]
		}
	}
	return nil
}

func (this *FQuestDiff) Finalize() {
	for _, job := range this.Jobs {
		this.finalizeJob(job)
	}
}

func (this *FQuestDiff) finalizeJob(job *FJobQuestDiff) {
	state := &this.JobQuestStates[job.QuestPack.Index]
	count := &this.JobQuestCounts[job.QuestPack.Index]
	PutQuestStateCount(job.QuestIndex, job.State, job.Count, state, count[:])
}
*/
