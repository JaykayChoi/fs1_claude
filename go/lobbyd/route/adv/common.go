package adv

/*
import (
	"fs1/cms"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/session"
	"fs1/lobbyd/world/wmon"
	"fs1/serr"
)

func postProcessCommonOnStatus(s *session.FSession,
	myAdvCommon *genv.FAdvCommon, advType cms.EAdvType) *serr.FError {

	if myAdvCommon.CurrentStageRow == nil {
		// not started yet
		return nil
	}

	if len(myAdvCommon.CurrentStageSpawns) != 0 {
		// already spawned before
		return nil
	}

	myAdvCommon.IsNewStage = genv.IsCommonHighestStageRenewal(myAdvCommon)
	yard := wmon.SpawnForStageByAdv(s.Store(), advType)

	if yard.Err != nil {
		return serr.New(serr.CodeGeneral, yard.Err)
	}

	myAdvCommon.CurrentStageSpawns = yard.SpawnWaves
	return nil
}
*/
