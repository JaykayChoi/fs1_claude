package genv

// FS1: 이전 프로젝트의 사냥 시스템 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"encoding/json"
	"fs1/cms"
	"fs1/common/random"
	"fs1/proto/co"
	"time"
)

type FHuntTrainings map[cms.FHuntTrainingPackNo]*FHuntTrainingEx

type FHunt struct {
	// Hunt register info
	Area1No          cms.FAdvAreaNo
	Area2No          cms.FAdvAreaNo
	Area3No          cms.FAdvAreaNo
	HuntConditionRow *cms.FHuntCondRow
	// Hunt stage setup info
	Difficulty         int
	CurrentStageRow    *cms.FAdvStageRow
	CurrentStageTime   time.Time
	CurrentStageRng    *random.FGen
	CurrentStageSpawns []co.FSpawnWave
	// Hunt play info
	ResetCounter    int
	RemainTimeInSec int32
	TotalStageCount int
	// HuntStateReady: 사냥 생성 가능
	// HuntStatePlaying: 사냥 플레이 중
	// HuntStatePaused: 시스템에 의한 중단, 재로그인시 사냥 상태로 시작되어야 함
	// HuntStateStopped: 유저에 의한 중단, 재로그인시 모험 상태로 시작되어야 함
	// HuntStateFinished: 사냥 완료
	HuntState cms.EHuntState
	// Accumulated hunt rewards
	AccRewards *FHuntRewards
}

type FHuntTrainingEx struct {
	Step int32
	Row  *cms.FHuntTrainingPackRow
}

type FHuntTrainingInfo struct {
	Grade     int32
	Lv        int32
	Trainings FHuntTrainings
}

type FHuntContent struct {
	Hunt         *FHunt
	TrainingInfo *FHuntTrainingInfo
}

func NewHuntContent() *FHuntContent {
	return &FHuntContent{
		TrainingInfo: NewHuntTrainingInfo(),
	}
}

func NewHunt() *FHunt {
	return &FHunt{}
}

func NewHuntTrainingInfo() *FHuntTrainingInfo {
	return &FHuntTrainingInfo{
		Grade: 1,
		Lv:    1,
	}
}

func NewHuntTrainingEx(packNo cms.FHuntTrainingPackNo) *FHuntTrainingEx {
	return &FHuntTrainingEx{
		Row:  cms.HuntTrainingPack[packNo],
		Step: 0,
	}
}

func (this *FHuntTrainingInfo) SetTraining(training *FHuntTrainingEx) {
	// 플레이중 언락되는 경우 Trainings가 없다.
	if this.Trainings == nil {
		this.Trainings = make(FHuntTrainings)
	}
	this.Trainings[training.Row.No] = training
}

func (this *FHuntTrainingInfo) ResetStep(upType cms.EHuntTrainingUpType) {
	if upType == cms.HuntTrainingUpTypeGrade || upType == cms.HuntTrainingUpTypeLv {
		for _, elem := range this.Trainings {
			elem.Step = 0
		}
	}
}

func (this *FHuntTrainingInfo) ToProto() co.FHuntTrainingStatus {
	ret := co.FHuntTrainingStatus{
		Grade:     this.Grade,
		Lv:        this.Lv,
		Trainings: make([]co.FHuntTraining, 0),
	}

	// 훈련이 언락 안되었으면 nil이다.
	if this.Trainings != nil {
		for _, tr := range this.Trainings {
			ret.Trainings = append(ret.Trainings, tr.ToProto())
		}
	}

	return ret
}

func (this *FHuntTrainingInfo) FromProto(src *co.FHuntTrainingStatus) {
	this.Grade = src.Grade
	this.Lv = src.Lv

	for _, tr := range src.Trainings {
		if cand := ToHuntTrainingEx(&tr); cand != nil {
			this.SetTraining(cand)
		}
	}
}

func (this *FHuntTrainingInfo) String() string {
	jsonData, err := json.Marshal(*this)
	if err != nil {
		return ""
	}
	return string(jsonData)
}

func (this *FHuntTrainingEx) ToProto() co.FHuntTraining {
	return co.FHuntTraining{
		PackNo: this.Row.No,
		Step:   this.Step,
	}
}

func (this *FHuntTrainingEx) Copy() *FHuntTrainingEx {
	return &FHuntTrainingEx{
		Step: this.Step,
		Row:  this.Row,
	}
}

func ToHuntTrainingEx(src *co.FHuntTraining) *FHuntTrainingEx {
	row, ok := cms.HuntTrainingPack[src.PackNo]
	if !ok {
		return nil
	}

	return &FHuntTrainingEx{
		Row:  row,
		Step: src.Step,
	}
}
*/
