package wmon

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"fmt"
	"fs1/cms"
	"fs1/common/num"
	"fs1/common/random"
	"fs1/common/timeop"
	"fs1/lobbyd/gconf"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/world/witem"
	"fs1/proto/co"
	"maps"
)

type IKillDelegate interface {
	Handle(spawn *co.FMonSpawn, monRow *cms.FMonRow)
	Finalize()
	ItemDiff() *genv.FItemDiff
	TrackDiff() *genv.FTrackDiff
}

type FSpawnYard struct {
	// input
	stage          *cms.FAdvStageRow
	difficulty     int
	way            cms.EWayToStage
	rng            *random.FGen
	foundMonMap    genv.FMonToFoundMap
	monItemMap     genv.FMonToFindItemMap
	hero           *genv.FUser
	stageStateType cms.EStageStateType // Is this stage is new one for item drop

	// input only for adv
	advType           cms.EAdvType
	highestDiff       int
	mateAdvDropCounts map[cms.FMateAdvDropDailyLimitPackNo]int

	// intermediate
	forceUnique     bool // from gconf.CheatSpawnUnique
	forceRare       bool // from gconf.CheatSpawnRare, ignored by forceUnique
	area            *cms.FAdvAreaRow
	wave            *cms.FAdvWaveRow
	enemyCount      int
	spawnPack       *cms.FMonSpawnPackRow
	formationPack   *cms.FFormationPackRow
	formation       *cms.FFormationRow
	useFixPos       bool
	useUnique       bool
	useRareCommon   bool
	ignoreWaveSF    bool // ignore wave spawn pack and formation pack
	abandonedWaveSF bool // wave spawn pack and formation pack cannot be used, we abandoned them
	candi           []*FSpawnCandi
	dropCount       int // used in Hunting, Summon(Find)Boss

	// output
	SpawnWaves []co.FSpawnWave
	Err        error
}

type FSpawnCandi struct {
	Row    *cms.FMonRow
	Rarity cms.EMonRarity
}

// used when random spawning while checking found/unfound monster
type fSpawnWeightYard struct {
	pack   *cms.FMonSpawnPackRow
	array  []int32
	sum    int
	parent *FSpawnYard
}

func ProcKillImpl(spawns []co.FSpawnWave, killDelegate IKillDelegate, killInfo *genv.FMonKillInfo, finalize bool) {
	now := timeop.UnixSecNow()

	for _, wave := range spawns {
		for i := range wave.Monsters {
			mon := &wave.Monsters[i]
			if mon.No == cms.MonNoInvalid { // the client told it lost the monster
				continue
			}

			var row *cms.FMonRow

			if entry, ok := killInfo.KilledMonsters[mon.No]; ok {
				entry.KillCount++
				row = entry.Row
			} else {
				row = cms.Mon[mon.No]
				entry := &genv.FFoundMon{
					Row:          row,
					Way:          cms.WayToStageAdv,
					FindTime:     now,
					FirstWinTime: now,
					LastWinTime:  now,
					KillCount:    1,
				}
				killInfo.KilledMonsters[mon.No] = entry
			}
			killDelegate.Handle(mon, row)
		}
	}

	if finalize {
		killDelegate.Finalize()
	}
}

// before db update, make killed monsters
func ProcKill(spawns []co.FSpawnWave, killDelegate IKillDelegate) *genv.FMonKillInfo {

	ret := &genv.FMonKillInfo{
		KilledMonsters: make(genv.FMonToFoundMap),
	}

	ProcKillImpl(spawns, killDelegate, ret, true)

	ret.ItemDiff = killDelegate.ItemDiff()
	ret.TrackDiff = killDelegate.TrackDiff()

	return ret
}

// after db upate, update found map in the memory
// all the updated monsters are gathered
func ProcFind(foundMap, killedMap genv.FMonToFoundMap) []*genv.FFoundMon {
	updatedArr := make([]*genv.FFoundMon, 0, len(killedMap))

	for no, mon := range killedMap {
		if entry, ok := foundMap[no]; ok {
			entry.LastWinTime = mon.LastWinTime
			entry.KillCount += mon.KillCount
			updatedArr = append(updatedArr, entry)
		} else {
			foundMap[no] = mon
			updatedArr = append(updatedArr, mon)
		}
	}

	return updatedArr
}

func IsFound(row *cms.FMonRow, founds genv.FMonToFoundMap, items genv.FMonToFindItemMap) bool {
	if _, ok := founds[row.No]; ok {
		return true
	}

	if row.MonToFindNoRow == nil {
		return false
	}
	if _, ok := items[row.MonToFindNo]; ok {
		return true
	}

	return false
}

// row should have MonToFindNoRow, otherwise it crashes
func IsFoundMonToFind(row *cms.FMonRow, founds genv.FMonToFoundMap, items genv.FMonToFindItemMap) bool {
	if founds != nil {
		if _, ok := founds[row.No]; ok {
			return true
		}
	}

	if items != nil {
		if _, ok := items[row.MonToFindNo]; ok {
			return true
		}
	}

	return false
}

func SpawnForStageByAdv(store *genv.FStore, advType cms.EAdvType) *FSpawnYard {
	var myAdvCommon *genv.FAdvCommon
	var mateAdvDropCounts map[cms.FMateAdvDropDailyLimitPackNo]int
	if advType == cms.AdvTypeHero {
		myAdvCommon = &store.Adv.FAdvCommon
	} else {
		myAdvCommon = &store.MateReg.Adv.FAdvCommon
		limit := refreshMateAdvDropDailyLimit(store)
		mateAdvDropCounts = maps.Clone(limit.DropCounts)
	}

	yard := newSpawnYardForAdv(myAdvCommon, store.Adv.FoundMonMap, store.User, store.Inven)
	yard.advType = advType
	yard.mateAdvDropCounts = mateAdvDropCounts
	spawnForStage(yard)
	return yard
}

// for testing
func TestSpawnForStageByAdv(myAdv *genv.FAdv,
	myHero *genv.FUser, myInven *genv.FInven) *FSpawnYard {

	yard := newSpawnYardForAdv(&myAdv.FAdvCommon, myAdv.FoundMonMap, myHero, myInven)
	yard.advType = cms.AdvTypeHero
	spawnForStage(yard)
	return yard
}

func SpawnForStageBySummon(myAdv *genv.FAdv, myHero *genv.FUser, myInven *genv.FInven) *FSpawnYard {
	yard := newSpawnYardForSummon(myAdv, myHero, myInven)
	spawnForStage(yard)
	return yard
}

func SpawnForStageByHunt(myHunt *genv.FHunt, myHero *genv.FUser, myInven *genv.FInven) *FSpawnYard {
	yard := newSpawnYardForHunt(myHunt, myHero, myInven)
	spawnForStage(yard)
	return yard
}

func newSpawnYardForAdv(myAdv *genv.FAdvCommon, foundMonMap genv.FMonToFoundMap,
	myHero *genv.FUser, myInven *genv.FInven) *FSpawnYard {

	stage := myAdv.CurrentStageRow
	countWaves := len(stage.AdvWaveNoRows)

	yard := &FSpawnYard{
		stage:       stage,
		difficulty:  myAdv.Difficulty,
		highestDiff: myAdv.HighestStageDiff,
		rng:         myAdv.CurrentStageRng,
		foundMonMap: foundMonMap,
		monItemMap:  myInven.MapByMonToFindNo,
		hero:        myHero,
		way:         cms.WayToStageAdv,
		area:        stage.AdvAreaNoRow,
		dropCount:   1,
		SpawnWaves:  make([]co.FSpawnWave, 0, countWaves),
	}

	if myAdv.IsNewStage {
		yard.stageStateType = cms.StageStateTypeAdvUncharted
	} else {
		yard.stageStateType = cms.StageStateTypeAdvExplored
	}

	return yard
}

func newSpawnYardForSummon(myAdv *genv.FAdv, myHero *genv.FUser, myInven *genv.FInven) *FSpawnYard {
	stage := myAdv.SummonStageRow
	countWaves := len(stage.AdvWaveNoRows)

	var difficulty int
	if stage.No <= myAdv.HighestStageNo {
		difficulty = myAdv.HighestStageDiff
	} else {
		difficulty = myAdv.HighestStageDiff - 1
	}

	yard := &FSpawnYard{
		stage:       stage,
		difficulty:  difficulty,
		rng:         myAdv.SummonStageRng,
		foundMonMap: myAdv.FoundMonMap,
		monItemMap:  myInven.MapByMonToFindNo,
		hero:        myHero,
		way:         cms.WayToStageFind,
		area:        stage.AdvAreaNoRow,
		dropCount:   myAdv.SummonDropMult,
		SpawnWaves:  make([]co.FSpawnWave, 0, countWaves),
	}

	yard.stageStateType = cms.StageStateTypeBoss

	return yard
}

func newSpawnYardForHunt(myHunt *genv.FHunt, myHero *genv.FUser, myInven *genv.FInven) *FSpawnYard {

	stage := myHunt.CurrentStageRow
	countWaves := len(stage.AdvWaveNoRows)
	yard := &FSpawnYard{
		stage:      stage,
		difficulty: myHunt.Difficulty,
		rng:        myHunt.CurrentStageRng,
		monItemMap: myInven.MapByMonToFindNo,
		hero:       myHero,
		way:        cms.WayToStageAdv,
		area:       stage.AdvAreaNoRow,
		dropCount:  int(myHunt.HuntConditionRow.DropCount),
		SpawnWaves: make([]co.FSpawnWave, 0, countWaves),
	}

	// 클라이언트에서는 UI에서 3개중 하나를 골르나 서버에 해당 정보가 없다.
	// 드롭 판정에는 사냥터인가 아닌가만 영향을 주므로 하나를 임의로 선택하여 적용하고 있다.
	yard.stageStateType = cms.StageStateTypeHuntNovice

	return yard
}

func spawnForStage(yard *FSpawnYard) {
	yard.forceUnique = gconf.CheatSpawnUnique.Load()
	yard.forceRare = gconf.CheatSpawnRare.Load()

	for _, wave := range yard.stage.AdvWaveNoRows {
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
}

func spawnForBossWave(yard *FSpawnYard) error {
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

func spawnForNormalWave(yard *FSpawnYard) error {
	if err := decideFixPosAndSpawnPack(yard); err != nil {
		return err
	}

	if yard.useFixPos {
		return spawnFixedForNormalWave(yard)
	} else {
		return spawnRandomForNormalWave(yard)
	}
}

func spawnFixedForBossWave(yard *FSpawnYard) error {
	return spawnFixedForWave(yard)
}

func spawnRandomForBossWave(yard *FSpawnYard) error {
	if err := decideBossSpawnPack(yard); err != nil {
		return err
	}

	if yard.way == cms.WayToStageAdv {
		return spawnRandomForBossWaveByAdv(yard)
	} else {
		return spawnRandomForBossWaveByFind(yard)
	}
}

func spawnFixedForNormalWave(yard *FSpawnYard) error {
	return spawnFixedForWave(yard)
}

func spawnRandomForNormalWave(yard *FSpawnYard) error {
	if err := decideUniqueAndSpawnPack(yard); err != nil {
		return err
	}

	if yard.useUnique {
		return spawnRandomUniqueForNormalWave(yard)
	} else {
		return spawnRandomRareCommonForNormalWave(yard)
	}
}

func spawnRandomForBossWaveByAdv(yard *FSpawnYard) error {
	if err := decideSpawnFormation(yard); err != nil {
		return err
	}

	// if difficulty is 1, spawn the first monster
	// otherwise, spawn the first monster with non-zero ratio
	spawnIndex := 0
	if yard.difficulty != 1 {
		for i, v := range yard.spawnPack.MonSpawnNoRows {
			if v.MonSpawnRatio != 0 {
				spawnIndex = i
				break
			}
		}
	}

	rarity := cms.MonRarityCommon
	if yard.spawnPack.MonSpawnNoRows[spawnIndex].AreaBoss {
		rarity = cms.MonRarityBoss
	}

	candi := &FSpawnCandi{
		Row:    yard.spawnPack.MonSpawnNoRows[spawnIndex].MonNoRow,
		Rarity: rarity,
	}
	yard.candi = []*FSpawnCandi{candi}
	return nil
}

func spawnRandomForBossWaveByFind(yard *FSpawnYard) error {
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

func spawnFixedForWave(yard *FSpawnYard) error {
	if err := decideSpawnFormation(yard); err != nil {
		return err
	}
	if err := decideSpawnEnemyCount(yard); err != nil {
		return err
	}

	yard.candi = make([]*FSpawnCandi, yard.enemyCount)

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

		yard.candi[pos-1] = &FSpawnCandi{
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

func spawnRandomUniqueForNormalWave(yard *FSpawnYard) error {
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

func spawnRandomRareCommonForNormalWave(yard *FSpawnYard) error {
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
		yard.candi[i] = &FSpawnCandi{
			Row:    v.MonNoRow,
			Rarity: cms.MonRarityRare,
		}
		rareCur++
	}

	return nil
}

func abandonAndSpawnRandomForNormalWave(yard *FSpawnYard) error {
	yard.abandonedWaveSF = true
	yard.ignoreWaveSF = true
	return spawnRandomForNormalWave(yard)
}

// if there is any monster to find(not yet found),
// fixed pos is abandoned
func possiblyAbandonSpawnFixedPos(yard *FSpawnYard) error {
	for _, mon := range yard.candi {
		if isMonToFind(yard, mon.Row) {
			yard.useFixPos = false
			yard.candi = nil
			return abandonAndSpawnRandomForNormalWave(yard)
		}
	}

	return nil
}

func decideFixPosAndSpawnPack(yard *FSpawnYard) error {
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

func decideUniqueAndSpawnPack(yard *FSpawnYard) error {
	if yard.area.UniqueMonSpawnPackNoRow == nil {
		yard.useUnique = false
		return nil
	}

	if yard.forceUnique {
		yard.useUnique = true
	} else {
		if yard.stageStateType == cms.StageStateTypeAdvExplored {
			yard.useUnique = false
			return nil
		}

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

func decideBossSpawnPack(yard *FSpawnYard) error {
	if yard.wave.MonSpawnPackNoRow != nil {
		yard.spawnPack = yard.wave.MonSpawnPackNoRow
	} else {
		yard.spawnPack = yard.area.AreaBossMonSpawnPackNoRow
	}

	return nil
}

func decideNormalSpawnPack(yard *FSpawnYard) error {
	if yard.ignoreWaveSF {
		yard.spawnPack = yard.area.CommonMonSpawnPackNoRow
	} else if yard.wave.MonSpawnPackNoRow != nil {
		yard.spawnPack = yard.wave.MonSpawnPackNoRow
	} else {
		yard.spawnPack = yard.area.CommonMonSpawnPackNoRow
	}

	return nil
}

func decideSpawnFormation(yard *FSpawnYard) error {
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

func decideSpawnEnemyCount(yard *FSpawnYard) error {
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

func decideContentType(yard *FSpawnYard) cms.FContentTypeNo {
	if yard.stageStateType == cms.StageStateTypeAdvExplored ||
		yard.stageStateType == cms.StageStateTypeAdvUncharted ||
		yard.stageStateType == cms.StageStateTypeBoss {
		return yard.area.ContentTypeNo
	} else {
		return yard.area.ContentTypeNoHunt
	}
}

func confirmSpawnWaveFromCandi(yard *FSpawnYard) {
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
		var dropItems *co.FMonDropInfo
		if yard.advType == cms.AdvTypeMate {
			dropItems = dropMateAdvMon(yard, mon)
		} else {
			contentType := decideContentType(yard)
			dropItems = witem.Drop(yard.stageStateType, contentType, mon.Row,
				yard.hero, yard.rng, yard.dropCount, yard.difficulty)
		}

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

func dropMateAdvMon(yard *FSpawnYard, mon *FSpawnCandi) *co.FMonDropInfo {
	confItems := witem.DropMateAdv(yard.stageStateType, yard.difficulty, mon.Row, mon.Rarity,
		yard.rng)
	dropItems := &co.FMonDropInfo{Items: make([]co.FItem, 0, len(confItems))}

	for _, src := range confItems {
		amount := dropAmountLimitedByMateAdvDaily(yard, src)
		if amount > 0 {
			dropItems.Items = append(dropItems.Items, co.FItem{
				No:     src.Row.No,
				Amount: cms.FI64Id(amount),
			})
		}
	}

	return dropItems
}

func dropAmountLimitedByMateAdvDaily(yard *FSpawnYard, item *gconf.FItem) int {
	limitPackRow := item.Row.MateAdvDropDailyLimitPackNoRow
	if limitPackRow == nil {
		return item.Amount
	}

	limitRow := cms.GetMateAdvDropDailyLimitByDifficulty(limitPackRow, yard.highestDiff)
	oldCount := yard.mateAdvDropCounts[limitPackRow.No]
	newCount := num.Min(oldCount+item.Amount, int(limitRow.LimitAmount))
	yard.mateAdvDropCounts[limitPackRow.No] = newCount
	return newCount - oldCount
}

// the monster should be registered to the cms.MonToFind and not be found(killed) by the player
func isMonToFind(yard *FSpawnYard, mon *cms.FMonRow) bool {
	entry := mon.MonToFindNoRow
	if entry == nil {
		return false
	}

	return !IsFoundMonToFind(mon, yard.foundMonMap, yard.monItemMap)
}

// checking found/unfound monster
func newCheckedSpawnWeightYard(pack *cms.FMonSpawnPackRow, parent *FSpawnYard) *fSpawnWeightYard {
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

	return &fSpawnWeightYard{
		pack:   pack,
		array:  weights,
		sum:    int(sum),
		parent: parent,
	}
}

func newSpawnWeightYard(pack *cms.FMonSpawnPackRow, parent *FSpawnYard) *fSpawnWeightYard {
	return &fSpawnWeightYard{
		pack:   pack,
		array:  pack.SpawnWeights,
		sum:    10000,
		parent: parent,
	}
}

func makeSpawnCandiByWeights(yard *fSpawnWeightYard) {
	count := yard.parent.enemyCount
	candi := make([]*FSpawnCandi, count)
	rng := yard.parent.rng

	for i := 0; i < count; i++ {
		dice := rng.IndexWithTotal(yard.sum, yard.array)
		v := yard.pack.MonSpawnNoRows[dice]
		candi[i] = &FSpawnCandi{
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

func refreshMateAdvDropDailyLimit(store *genv.FStore) *genv.FMateAdvDropDailyLimit {
	limit := store.MateReg.Adv.DropDailyLimit
	resetCounter := genv.GResetCounter(cms.ResetContentAdvDaily)

	if limit.ResetCounter != genv.GResetCounter(cms.ResetContentAdvDaily) {
		limit = genv.NewMateAdvDropDailyLimitWithResetCounter(resetCounter)
		store.MateReg.Adv.DropDailyLimit = limit
	}

	return limit
}
*/
