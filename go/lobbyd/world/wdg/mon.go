package wdg

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"fmt"
	"fs1/cms"
	"fs1/common/num"
	"fs1/common/random"
	"fs1/lobbyd/gconf"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/world/witem"
	"fs1/lobbyd/world/wmon"
	"fs1/proto/co"
)

type FDgSpawnYard struct {
	// input
	stage          *cms.FDgStageRow
	difficulty     int
	way            cms.EWayToStage
	rng            *random.FGen
	foundMonMap    genv.FMonToFoundMap
	monItemMap     genv.FMonToFindItemMap
	hero           *genv.FUser
	stageStateType cms.EStageStateType // Is this stage is new one for item drop

	// intermediate
	forceUnique     bool // from gconf.CheatSpawnUnique
	forceRare       bool // from gconf.CheatSpawnRare, ignored by forceUnique
	area            *cms.FDgAreaRow
	wave            *cms.FDgWaveRow
	enemyCount      int
	spawnPack       *cms.FMonSpawnPackRow
	formationPack   *cms.FFormationPackRow
	formation       *cms.FFormationRow
	useFixPos       bool
	useUnique       bool
	useRareCommon   bool
	ignoreWaveSF    bool // ignore wave spawn pack and formation pack
	abandonedWaveSF bool // wave spawn pack and formation pack cannot be used, we abandoned them
	candi           []*wmon.FSpawnCandi

	// output
	SpawnWaves []co.FSpawnWave
	Err        error
}

// used when random spawning while checking found/unfound monster
type fDgSpawnWeightYard struct {
	pack   *cms.FMonSpawnPackRow
	array  []int32
	sum    int
	parent *FDgSpawnYard
}

func SpawnForStageByDg(curStageRow *cms.FDgStageRow, rng *random.FGen, myHero *genv.FUser, myInven *genv.FInven) *FDgSpawnYard {
	countWaves := len(curStageRow.DgWaveNoRows)
	yard := &FDgSpawnYard{
		stage:          curStageRow,
		difficulty:     1,
		rng:            rng,
		monItemMap:     myInven.MapByMonToFindNo,
		hero:           myHero,
		stageStateType: cms.StageStateTypeDungeon,
		way:            cms.WayToStageAdv,
		area:           curStageRow.DgAreaNoRow,
		SpawnWaves:     make([]co.FSpawnWave, 0, countWaves),
		forceUnique:    gconf.CheatSpawnUnique.Load(),
		forceRare:      gconf.CheatSpawnRare.Load(),
	}

	for _, wave := range yard.stage.DgWaveNoRows {
		yard.wave = wave

		// stage boss is treated as normal in the spawn
		if wave.WaveType == cms.WaveTypeAreaBoss {
			yard.Err = spawnForBossWave(yard)
		} else {
			yard.Err = spawnForNormalWave(yard)
		}
		if yard.Err != nil {
			break
		}

		confirmSpawnWaveFromCandi(yard)

		// reset for next wave
		yard.useFixPos = false
		yard.useUnique = false
		yard.useRareCommon = false
	}

	return yard
}

func spawnForBossWave(yard *FDgSpawnYard) error {
	// fix pos and spawn pack in the wave has highest priority
	if err := decideFixPosAndSpawnPack(yard); err != nil {
		return err
	}

	if yard.useFixPos {
		return spawnFixedForBossWave(yard)
	} else {
		return spawnRandomForBossWave(yard)
	}
}

func spawnForNormalWave(yard *FDgSpawnYard) error {
	if err := decideFixPosAndSpawnPack(yard); err != nil {
		return err
	}

	if yard.useFixPos {
		return spawnFixedForNormalWave(yard)
	} else {
		return spawnRandomForNormalWave(yard)
	}
}

func spawnFixedForBossWave(yard *FDgSpawnYard) error {
	return spawnFixedForWave(yard)
}

func spawnRandomForBossWave(yard *FDgSpawnYard) error {
	if err := decideBossSpawnPack(yard); err != nil {
		return err
	}

	if yard.way == cms.WayToStageAdv {
		return spawnRandomForBossWaveByConquest(yard)
	} else {
		return spawnRandomForBossWaveByFind(yard)
	}
}

func spawnFixedForNormalWave(yard *FDgSpawnYard) error {
	return spawnFixedForWave(yard)
}

func spawnRandomForNormalWave(yard *FDgSpawnYard) error {
	if err := decideUniqueAndSpawnPack(yard); err != nil {
		return err
	}

	if yard.useUnique {
		return spawnRandomUniqueForNormalWave(yard)
	} else {
		return spawnRandomRareCommonForNormalWave(yard)
	}
}

func spawnRandomForBossWaveByConquest(yard *FDgSpawnYard) error {
	if err := decideSpawnFormation(yard); err != nil {
		return err
	}

	// ignore everything and spawn first one in the pack
	rarity := cms.MonRarityCommon
	if yard.spawnPack.MonSpawnNoRows[0].AreaBoss {
		rarity = cms.MonRarityBoss
	}

	candi := &wmon.FSpawnCandi{
		Row:    yard.spawnPack.MonSpawnNoRows[0].MonNoRow,
		Rarity: rarity,
	}
	yard.candi = []*wmon.FSpawnCandi{candi}
	return nil
}

func spawnRandomForBossWaveByFind(yard *FDgSpawnYard) error {
	if err := decideSpawnFormation(yard); err != nil {
		return err
	}
	if err := decideSpawnEnemyCount(yard); err != nil {
		return err
	}

	wYard := newCheckedSpawnWeightYard(yard.spawnPack, yard)

	// cannot spawn
	if wYard.sum == 0 {
		return abandonAndSpawnRandomForNormalWave(yard)
	}

	makeSpawnCandiByWeights(wYard)

	return nil
}

func spawnFixedForWave(yard *FDgSpawnYard) error {
	if err := decideSpawnFormation(yard); err != nil {
		return err
	}
	if err := decideSpawnEnemyCount(yard); err != nil {
		return err
	}

	yard.candi = make([]*wmon.FSpawnCandi, yard.enemyCount)

	if yard.enemyCount == 0 {
		panic(fmt.Sprintf("%d pack", yard.spawnPack.No))
	}

	posStart := 0
	posCount := 0
	for i, v := range yard.spawnPack.MonSpawnNoRows {
		pos := int(v.FixPosition)
		posCount++

		if i != len(yard.spawnPack.MonSpawnNoRows)-1 &&
			pos == int(yard.spawnPack.MonSpawnNoRows[i+1].FixPosition) {
			continue
		}

		spawn := v
		if posCount > 1 {
			dice := yard.rng.Index10K(yard.spawnPack.SpawnWeights[posStart : posStart+posCount])
			spawn = yard.spawnPack.MonSpawnNoRows[posStart+dice]
		}

		rarity := cms.MonRarityCommon
		if yard.spawnPack.MonSpawnNoRows[0].AreaBoss {
			rarity = cms.MonRarityBoss
		}

		yard.candi[pos-1] = &wmon.FSpawnCandi{
			Row:    spawn.MonNoRow,
			Rarity: rarity,
		}

		if pos == yard.enemyCount {
			break
		}

		posStart = i + 1
		posCount = 0
	}

	return possiblyAbandonSpawnFixedPos(yard)
}

func spawnRandomUniqueForNormalWave(yard *FDgSpawnYard) error {
	yard.ignoreWaveSF = true

	if err := decideSpawnFormation(yard); err != nil {
		return err
	}
	if err := decideSpawnEnemyCount(yard); err != nil {
		return err
	}

	wYard := newCheckedSpawnWeightYard(yard.spawnPack, yard)

	// cannot spawn
	if wYard.sum == 0 {
		// if we are here through abandoning fix pos or boss spawn, ignoreWaveSF should be kept on
		if !yard.abandonedWaveSF {
			yard.ignoreWaveSF = false
		}
		yard.useUnique = false
		return spawnRandomRareCommonForNormalWave(yard)
	}

	makeSpawnCandiByWeights(wYard)
	return nil
}

func spawnRandomRareCommonForNormalWave(yard *FDgSpawnYard) error {
	if err := decideNormalSpawnPack(yard); err != nil {
		return err
	}
	if err := decideSpawnFormation(yard); err != nil {
		return err
	}
	if err := decideSpawnEnemyCount(yard); err != nil {
		return err
	}

	yard.useRareCommon = true // final decision

	wYard := newSpawnWeightYard(yard.spawnPack, yard)
	makeSpawnCandiByWeights(wYard)

	// process rare

	weightPack := yard.area.RareMonSpawnPackNoRow
	if weightPack == nil || yard.area.RareMonSpawnRatio == 0 {
		return nil
	}

	rareYard := newCheckedSpawnWeightYard(weightPack, yard)
	if rareYard.sum == 0 {
		return nil
	}

	rareMax := int(yard.formation.RareMonMaxSpawn)
	if rareMax == 0 {
		rareMax = int(yard.area.RareMonMaxSpawn)
	}

	rareCur := 0

	for i := 0; i < yard.enemyCount && rareCur < rareMax; i++ {
		if !yard.forceRare {
			if win := yard.rng.Roll10K(yard.area.RareMonSpawnRatio); !win {
				continue
			}
		}
		dice := yard.rng.IndexWithTotal(rareYard.sum, rareYard.array)
		v := yard.area.RareMonSpawnPackNoRow.MonSpawnNoRows[dice]
		yard.candi[i] = &wmon.FSpawnCandi{
			Row:    v.MonNoRow,
			Rarity: cms.MonRarityRare,
		}
		rareCur++
	}

	return nil
}

func abandonAndSpawnRandomForNormalWave(yard *FDgSpawnYard) error {
	yard.abandonedWaveSF = true
	yard.ignoreWaveSF = true
	return spawnRandomForNormalWave(yard)
}

// if there is any monster to find(not yet found),
// fixed pos is abandoned
func possiblyAbandonSpawnFixedPos(yard *FDgSpawnYard) error {
	for _, mon := range yard.candi {
		if isMonToFind(yard, mon.Row) {
			yard.useFixPos = false
			yard.candi = nil
			return abandonAndSpawnRandomForNormalWave(yard)
		}
	}

	return nil
}

func decideFixPosAndSpawnPack(yard *FDgSpawnYard) error {
	yard.useFixPos = yard.wave.UseFixPosition
	if !yard.useFixPos {
		return nil
	}

	yard.spawnPack = yard.wave.MonSpawnPackNoRow
	if yard.spawnPack == nil {
		return fmt.Errorf("fixed pos wave has no spawn pack: %d", yard.wave.No)
	}

	return nil
}

func decideUniqueAndSpawnPack(yard *FDgSpawnYard) error {
	if yard.area.UniqueMonSpawnPackNoRow == nil {
		yard.useUnique = false
		return nil
	}

	if yard.forceUnique {
		yard.useUnique = true
	} else {
		if yard.area.UniqueMonSpawnRatio == 0 {
			yard.useUnique = false
			return nil
		}

		yard.useUnique = yard.rng.Roll10K(yard.area.UniqueMonSpawnRatio)
		if !yard.useUnique {
			return nil
		}
	}

	yard.spawnPack = yard.area.UniqueMonSpawnPackNoRow

	return nil
}

func decideBossSpawnPack(yard *FDgSpawnYard) error {
	if yard.wave.MonSpawnPackNoRow != nil {
		yard.spawnPack = yard.wave.MonSpawnPackNoRow
	} else {
		yard.spawnPack = yard.area.AreaBossMonSpawnPackNoRow
	}

	return nil
}

func decideNormalSpawnPack(yard *FDgSpawnYard) error {
	if yard.ignoreWaveSF {
		yard.spawnPack = yard.area.CommonMonSpawnPackNoRow
	} else if yard.wave.MonSpawnPackNoRow != nil {
		yard.spawnPack = yard.wave.MonSpawnPackNoRow
	} else {
		yard.spawnPack = yard.area.CommonMonSpawnPackNoRow
	}

	return nil
}

func decideSpawnFormation(yard *FDgSpawnYard) error {
	if !yard.ignoreWaveSF && yard.wave.FormationPackNoRow != nil {
		yard.formationPack = yard.wave.FormationPackNoRow
	} else if yard.spawnPack.FormationPackNoRow != nil {
		yard.formationPack = yard.spawnPack.FormationPackNoRow
	} else {
		yard.formationPack = yard.area.FormationPackNoRow
	}

	for _, v := range yard.formationPack.FormationNoRows {
		if v.Difficulty > int32(yard.difficulty) {
			break
		}
		yard.formation = v
	}

	if yard.formation == nil {
		if len(yard.formationPack.FormationNo) == 0 {
			return fmt.Errorf("formation pack empty: %d", yard.formationPack.No)
		}
		yard.formation = yard.formationPack.FormationNoRows[0]
	}

	return nil
}

func decideSpawnEnemyCount(yard *FDgSpawnYard) error {
	if len(yard.spawnPack.MonSpawnNo) == 0 {
		// already warned while cms loading
		yard.enemyCount = 0
		return nil
	}

	if yard.formation.EnemyCount > 0 {
		yard.enemyCount = int(yard.formation.EnemyCount)
	} else {
		if yard.wave.EnemyCount < 0 {
			return fmt.Errorf("abnormal wave enemy count: %d", yard.wave.EnemyCount)
		}
		yard.enemyCount = int(yard.wave.EnemyCount)
	}

	if yard.useFixPos && yard.spawnPack.MaxPos != 0 {
		yard.enemyCount = num.Min(yard.enemyCount, int(yard.spawnPack.MaxPos))
	}

	if yard.formation.EditorEnemyCount != 0 {
		yard.enemyCount = num.Min(yard.enemyCount, int(yard.formation.EditorEnemyCount))
	}

	return nil
}

func confirmSpawnWaveFromCandi(yard *FDgSpawnYard) {
	var combat cms.EWaveCombat
	if yard.useRareCommon {
		combat = cms.WaveCombatNormal
	} else if yard.useUnique {
		combat = cms.WaveCombatTimeAttackUnique
	} else if yard.wave.WaveType == cms.WaveTypeAreaBoss {
		combat = cms.WaveCombatTimeAttackBoss
	} else {
		combat = cms.WaveCombatNormal
	}

	spawnWave := co.FSpawnWave{
		FormationNo: yard.formation.No,
		Combat:      combat,
	}

	monsters := make([]co.FMonSpawn, len(yard.candi))

	for i, mon := range yard.candi {
		contentType := yard.area.ContentTypeNo
		dropCnt := 1
		dropItems := witem.Drop(yard.stageStateType, contentType, mon.Row, yard.hero, yard.rng,
			dropCnt, yard.difficulty)
		monsters[i] = co.FMonSpawn{
			No:     mon.Row.No,
			Pos:    int32(i + 1),
			Rarity: mon.Rarity,
			Drop:   *dropItems,
		}
	}

	spawnWave.Monsters = monsters
	yard.SpawnWaves = append(yard.SpawnWaves, spawnWave)
}

// the monster should be registered to the cms.MonToFind and not be found(killed) by the player
func isMonToFind(yard *FDgSpawnYard, mon *cms.FMonRow) bool {
	entry := mon.MonToFindNoRow
	if entry == nil {
		return false
	}

	return !wmon.IsFoundMonToFind(mon, yard.foundMonMap, yard.monItemMap)
}

// checking found/unfound monster
func newCheckedSpawnWeightYard(pack *cms.FMonSpawnPackRow, parent *FDgSpawnYard) *fDgSpawnWeightYard {
	weights := make([]int32, len(pack.SpawnWeights))
	sum := int32(0)

	// for cheat
	if parent.useUnique && parent.forceUnique {
		for i := range pack.MonSpawnNoRows {
			weights[i] = 100
			sum += 100
		}
	} else {
		for i, v := range pack.MonSpawnNoRows {
			if isMonToFind(parent, v.MonNoRow) {
				weights[i] = 0
			} else {
				weights[i] = pack.SpawnWeights[i]
				sum += pack.SpawnWeights[i]
			}
		}
	}

	return &fDgSpawnWeightYard{
		pack:   pack,
		array:  weights,
		sum:    int(sum),
		parent: parent,
	}
}

func newSpawnWeightYard(pack *cms.FMonSpawnPackRow, parent *FDgSpawnYard) *fDgSpawnWeightYard {
	return &fDgSpawnWeightYard{
		pack:   pack,
		array:  pack.SpawnWeights,
		sum:    10000,
		parent: parent,
	}
}

func makeSpawnCandiByWeights(yard *fDgSpawnWeightYard) {
	count := yard.parent.enemyCount
	candi := make([]*wmon.FSpawnCandi, count)
	rng := yard.parent.rng

	for i := 0; i < count; i++ {
		dice := rng.IndexWithTotal(yard.sum, yard.array)
		v := yard.pack.MonSpawnNoRows[dice]
		candi[i] = &wmon.FSpawnCandi{
			Row: v.MonNoRow,
		}
		if yard.parent.useUnique {
			candi[i].Rarity = cms.MonRarityUnique
		} else {
			if v.AreaBoss {
				candi[i].Rarity = cms.MonRarityBoss
			} else {
				candi[i].Rarity = cms.MonRarityCommon
			}
		}
	}

	yard.parent.candi = candi
}
*/
