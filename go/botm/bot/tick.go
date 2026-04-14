package bot

import (
	"fmt"
	"fs1/botm/gconf"
	"fs1/botm/genv"
	"fs1/botm/kaiju"
	"fs1/cms"
	"fs1/common/num"
	"fs1/common/random"
	"fs1/lobbyd/world/wunlock"
	"fs1/proto/c2l"
	"time"
)

type fAdvTick struct {
	after      time.Duration
	stageName  string
	bossWave   *cms.FAdvWaveRow
	shouldStay bool
}

func (this *FBot) initTick() {
	this.initPing()
	this.initAdv()
	this.initSummonBoss()
	this.initHunt()
	this.initTalent()
	this.initEquip()
	this.initSummonWas()
}

func (this *FBot) initPing() {
	maxVal := this.kj.CfgSessionTimeout() - gconf.PingSessionTimeOutMargin
	maxVal = num.Max(maxVal, time.Second)
	if gconf.PingInterval > 0 {
		this.pingInterval = num.Min(gconf.PingInterval, maxVal)
	} else {
		this.pingInterval = maxVal
	}

	// first ping
	this.pingAfter = this.pingInterval
	this.debug("Init ping", "Interval", this.pingInterval)
}

func (this *FBot) initAdv() {
	this.advTick = &fAdvTick{}
	this.advTick.reset()
}

func (this *FBot) initSummonBoss() {
	this.sbAfter = rngSummonBossInterval()
}

func (this *FBot) initHunt() {
	myHunt := this.kj.GetHunt()
	if myHunt.HuntState == cms.HuntStatePaused || myHunt.HuntState == cms.HuntStateStopped {
		this.isHunting = true
		this.huntAfter = 0
		return
	}

	this.isHunting = false
	this.huntAfter = rngHuntCreateInterval()
}

func (this *FBot) initTalent() {
	this.createTalentAfter = rngTalentCreateInterval()
}

func (this *FBot) initEquip() {
	this.equipAfter = rngEquipUpdateInterval()
}

func (this *FBot) initSummonWas() {
	this.summonWasAfter = rngSummonWasInterval()
}

func (this *FBot) tick(now time.Time) {
	delta := now.Sub(this.tickNow)
	this.tickNow = now

	if this.state == genv.StateError {
		return
	}

	if this.state != genv.StateEntered {
		return
	}

	this.tickPing(delta)
	this.tickAdv(delta)
	this.tickSummonBoss(delta)
	this.tickHunt(delta)
	this.tickTalent(delta)
	this.tickEquip(delta)
	this.tickSummonWas(delta)
}

func (this *FBot) tickPing(delta time.Duration) {
	this.pingAfter -= delta

	if this.pingAfter > 0 {
		return
	}

	this.pingAfter = this.pingInterval

	err := this.try(func() { this.kj.Ping() })
	if err != nil {
		this.error("Ping failed", "Error", err)
	}
}

func (this *FBot) tickAdv(delta time.Duration) {
	advTick := this.advTick

	advTick.after -= delta

	if advTick.after > 0 {
		return
	}

	this.advTick.reset()

	if this.actCreateAdv() {
		return
	}

	if this.isHunting {
		return
	}

	myAdv := this.kj.GetAdv()
	if myAdv.CurrentStageRow == nil {
		panic("no current stage")
	}
	advTick.stageName = myAdv.CurrentStageRow.Name
	advTick.bossWave = cms.GetAreaBossWaveOfStage(myAdv.CurrentStageRow)

	if this.actEncounterAreaBoss() {
		return
	}

	if this.actLoseAdvAreaBoss() {
		return
	}

	if this.actChallengeAreaBoss() {
		return
	}

	this.actWinAdv()
}

func (this *FBot) tickSummonBoss(delta time.Duration) {
	this.sbAfter -= delta

	if this.sbAfter > 0 {
		return
	}
	this.sbAfter = rngSummonBossInterval()

	myAdv := this.kj.GetAdv()
	if myAdv.Difficulty == 0 {
		return
	}

	if !wunlock.IsAreaBossUnlocked(this.kj.Store()) {
		return
	}

	if myAdv.SummonRepeatCount == 0 {
		if this.actStartSummonAreaBoss() {
			this.sbAfter = rngAdvStageInterval()
		}
		return
	}

	if this.actLoseSummonAreaBoss() {
		return
	}

	this.actWinSummonAreaBoss()
	if myAdv.SummonRepeatCount != 0 {
		this.sbAfter = rngAdvStageInterval()
	}
}

func (this *FBot) tickHunt(delta time.Duration) {
	this.huntAfter -= delta

	if this.huntAfter > 0 {
		return
	}
	this.huntAfter = rngHuntCreateInterval()

	myHunt := this.kj.GetHunt()
	switch myHunt.HuntState {
	case cms.HuntStateReady:
		packet := kaiju.PickHuntCreate(this.kj)
		if packet == nil {
			this.isHunting = false
			return
		}
		err := this.try(func() { this.kj.HuntCreate(packet) })
		if err != nil {
			this.raise("HuntCreate failed", newFatalError(err))
			return
		}
		this.debug("Create hunt")
		this.isHunting = true
		this.huntAfter = rngAdvStageInterval()
	case cms.HuntStatePlaying:
		stageName := myHunt.CurrentStageRow.Name
		packet := &c2l.FHuntWin{StageNo: myHunt.CurrentStageRow.No}
		err := this.try(func() { this.kj.HuntWin(packet) })
		if err != nil {
			this.raise("HuntWin failed", newFatalError(err))
			return
		}
		this.debug("Win hunt", "Stage", stageName)
		this.isHunting = true
		this.huntAfter = rngAdvStageInterval()
	case cms.HuntStatePaused:
		fallthrough
	case cms.HuntStateStopped:
		err := this.try(func() { this.kj.HuntResume(myHunt.CurrentStageRow.No) })
		if err != nil {
			this.raise("HuntResume failed", newFatalError(err))
			return
		}
		this.debug("Resume hunt")
		this.isHunting = true
		this.huntAfter = rngAdvStageInterval()
	case cms.HuntStateFinished:
		err := this.try(func() { this.kj.HuntStatus() })
		if err != nil {
			this.raise("HuntStatus failed", newFatalError(err))
			return
		}
		this.isHunting = false
	}
}

func (this *FBot) tickTalent(delta time.Duration) {
	this.createTalentAfter -= delta

	if this.createTalentAfter > 0 {
		return
	}
	this.createTalentAfter = rngTalentCreateInterval()

	if this.actDarkLvUp() {
		return
	}

	ok, cost := this.actCreateTalent()
	if !ok {
		return
	}

	candiStr := "None"
	if candi := this.kj.GetUser().TalentStatus.TalentCandi; candi != nil {
		candiStr = fmt.Sprintf("Grade(%s)/Lv(%d)/Slot(%d)",
			candi.Grade.String(), candi.Level, candi.Slot)
	}
	accept := kaiju.DecideConfirmTalent(this.kj)
	err := this.try(func() { this.kj.ConfirmTalent(accept, cms.HeroStanceGirl) })
	if err != nil {
		this.raise("HeroConfirmTalent failed", newFatalError(err))
		return
	}

	this.debug("Create talent", "Accept", accept.String(), "Candi", candiStr)

	count := this.kj.CountItem(cms.ItemNoDarkEnergy)
	if count >= cost {
		this.createTalentAfter = time.Since(this.tickNow) +
			time.Duration(cms.TalentCreateCooltimeSec)*time.Second
	}
}

// return true if action is taken
func (this *FBot) actCreateAdv() bool {
	myAdv := this.kj.GetAdv()
	if myAdv.Difficulty != 0 {
		return false
	}

	err := this.try(func() { this.kj.AdvCreate() })
	if err != nil {
		this.raise("AdvCreate failed", newFatalError(err))
		return true
	}

	this.debug("Create adv")
	return true
}

func (this *FBot) tickEquip(delta time.Duration) {
	this.equipAfter -= delta

	if this.equipAfter > 0 {
		return
	}
	this.equipAfter = rngEquipUpdateInterval()

	if this.actEquipRewards() {
		return
	}
	if this.actSetEquip() {
		return
	}
	_ = this.actEquipEnchant()
}

func (this *FBot) tickSummonWas(delta time.Duration) {
	this.summonWasAfter -= delta

	if this.summonWasAfter > 0 {
		return
	}
	this.summonWasAfter = rngSummonWasInterval()

	packet, costRow := kaiju.PickSummonWas(this.kj)
	if packet == nil {
		return
	}

	err := this.try(func() { this.kj.SummonWasGazua(packet) })
	if err != nil {
		this.raise("SummonWasGazua failed", newFatalError(err))
		return
	}

	this.summonWasAfter = time.Duration(costRow.SummonDuration*1000) * time.Millisecond

	this.debug("Summon was gazua", "PackNo", packet.No, "BtnNo", packet.BtnNo)
}

func (this *FBot) actEncounterAreaBoss() bool {
	if this.kj.IsAreaBossEncountered() {
		return false
	}

	myAdv := this.kj.GetAdv()
	stageNo := myAdv.CurrentStageRow.No
	wave := this.advTick.bossWave
	if wave == nil {
		return false
	}

	err := this.try(func() { this.kj.AdvEncounterAreaBoss(stageNo, wave.No) })
	if err != nil {
		this.raise("AdvEncounterAreaBoss failed", newFatalError(err))
		return true
	}

	if !this.kj.IsAreaBossEncountered() {
		panic("area boss not encountered")
	}

	this.advTick.bossWave = wave

	this.debug("Encounter area boss", "Stage", this.advTick.stageName, "WaveNo", wave.No)
	return true
}

func (this *FBot) actLoseAdvAreaBoss() bool {
	if this.advTick.bossWave == nil {
		return false
	}

	if random.RollFloat64(gconf.AdvWinBossRate) {
		// win
		return false
	}

	myAdv := this.kj.GetAdv()
	stageNo := myAdv.CurrentStageRow.No

	err := this.try(func() { this.kj.AdvLose(stageNo, this.advTick.bossWave.No) })
	if err != nil {
		this.raise("AdvLose failed", newFatalError(err))
		return true
	}

	this.debug("Lose adv area boss", "Stage", this.advTick.stageName)
	return true
}

func (this *FBot) actChallengeAreaBoss() bool {
	if !this.kj.IsAreaBossEncountered() {
		return false
	}

	myAdv := this.kj.GetAdv()
	curStage := myAdv.CurrentStageRow
	if curStage.StageIndex != 0 {
		return false
	}

	if !random.RollFloat64(gconf.AdvChallengeBossRate) {
		// stay
		this.advTick.shouldStay = true
		return false
	}

	err := this.try(func() { this.kj.AdvChallengeAreaBoss(curStage.No, curStage.AdvWaveNo[0]) })
	if err != nil {
		this.raise("AdvChallengeAreaBoss failed", newFatalError(err))
		return true
	}

	this.debug("Challenge area boss", "Stage", this.advTick.stageName)

	return true
}

func (this *FBot) actWinAdv() {
	myAdv := this.kj.GetAdv()
	stageNo := myAdv.CurrentStageRow.No
	difficulty := myAdv.Difficulty

	err := this.try(func() { this.kj.AdvWin(stageNo, this.advTick.shouldStay) })
	if err != nil {
		this.raise("AdvWin failed", newFatalError(err))
		return
	}

	this.debug("Win adv", "Difficulty", difficulty, "Stage", this.advTick.stageName)
}

func (this *FBot) actStartSummonAreaBoss() bool {
	repeatCount := this.kj.CountItem(cms.ItemNoMonCore) / int(cms.BossSummonCost)

	if repeatCount == 0 {
		return false
	}

	repeatCount = num.Min(repeatCount, gconf.AdvSummonBossMaxTry)

	boss := kaiju.PickAreaBossToSummon(this.kj)
	if boss == nil {
		return false
	}

	err := this.try(func() { this.kj.AdvSummonAreaBoss(boss.Spawn.No, repeatCount) })
	if err != nil {
		this.raise("SummonAreaBoss failed", newFatalError(err))
		return false
	}

	name := boss.Spawn.MonNoRow.Name
	this.debug("Summon area boss", "MonNo", boss.Spawn.MonNo, "MonName", name,
		"RepeatCount", repeatCount)

	return true
}

func (this *FBot) actLoseSummonAreaBoss() bool {
	myAdv := this.kj.GetAdv()

	if random.RollFloat64(gconf.AdvSummonBossWinRate) {
		// win
		return false
	}

	stageName := myAdv.SummonStageRow.Name

	err := this.try(func() { this.kj.AdvLoseAreaBoss(myAdv.SummonStageRow.No) })
	if err != nil {
		this.raise("LoseAreaBoss failed", newFatalError(err))
		return true
	}

	this.debug("Lose area boss", "Stage", stageName)

	return true
}

func (this *FBot) actWinSummonAreaBoss() {
	myAdv := this.kj.GetAdv()

	shouldStay := myAdv.SummonRepeatCount > 1
	stageName := myAdv.SummonStageRow.Name

	err := this.try(func() { this.kj.AdvWinAreaBoss(myAdv.SummonStageRow.No, shouldStay) })
	if err != nil {
		this.raise("SummonAreaBoss failed", newFatalError(err))
		return
	}

	this.debug("Win area boss", "Stay", shouldStay, "Stage", stageName)
}

func (this *FBot) actDarkLvUp() bool {
	darkLv := this.kj.GetUser().DarkLv
	if darkLv >= cms.MaxDarkLevel {
		return false
	}

	cost, _ := kaiju.DarkLvUpCost(darkLv)
	gold := this.kj.CountItem(cms.ItemNoGold)
	if gold < cost {
		return false
	}

	err := this.try(func() { this.kj.HeroDarkLevelUp() })
	if err != nil {
		this.raise("HeroDarkLevelUp failed", newFatalError(err))
		return false
	}

	darkLv = this.kj.GetUser().DarkLv
	installment := this.kj.GetUser().PaidInstallment
	this.debug("DarkLvUp", "Lv", darkLv, "Installment", installment, "Cost", cost)
	return true
}

func (this *FBot) actCreateTalent() (bool, int) {
	count := this.kj.CountItem(cms.ItemNoDarkEnergy)
	cost := 0
	if !wunlock.IsTalentAutoUnlocked(this.kj.Store()) {
		// manual
		if count == 0 {
			return false, 0
		}
		cost = 1
		err := this.try(func() { this.kj.CreateTalent() })
		if err != nil {
			this.raise("HeroCreateTalent failed", newFatalError(err))
			return false, 0
		}
	} else {
		// auto
		packet := kaiju.DecideCreateTalentAutoCfg(this.kj)
		if packet != nil {
			err := this.try(func() { this.kj.CreateTalentAutoSet(packet) })
			if err != nil {
				this.raise("HeroCreateTalentSet failed", newFatalError(err))
				return false, 0
			}
		}
		cost = int(this.kj.GetUser().TalentStatus.PresetInfo.AutoCfgs.Batch)
		if count < cost {
			return false, 0
		}
		err := this.try(func() { this.kj.CreateTalentAuto() })
		if err != nil {
			this.raise("HeroCreateTalentAuto failed", newFatalError(err))
			return false, 0
		}
	}

	return true, cost
}

func (this *FBot) actEquipRewards() bool {
	ids := make([]cms.FItemId, 0)
	for _, item := range this.kj.GetInven().MapByEquipNo {
		if item.GetLv() == 0 {
			ids = append(ids, item.Id)
		}
	}
	if len(ids) == 0 {
		return false
	}

	err := this.try(func() { this.kj.EquipRewards(ids) })
	if err != nil {
		this.raise("EquipRewards failed", newFatalError(err))
		return true
	}

	this.debug("First equip rewards", "Count", len(ids))
	return true
}

func (this *FBot) actSetEquip() bool {
	packet, equipRow := kaiju.PickEquipSet(this.kj)
	if packet == nil {
		return false
	}

	err := this.try(func() { this.kj.SetEquip(packet) })
	if err != nil {
		this.raise("SetEquip failed", newFatalError(err))
		return true
	}

	this.debug("Set equip", "Slot", packet.SlotType.String(), "Item", equipRow.ItemNoRow.Name)
	return true
}

func (this *FBot) actEquipEnchant() bool {
	ids := make([]cms.FItemId, 0)
	for _, item := range this.kj.GetInven().MapByEquipNo {
		if kaiju.CanMassiveEnchantEquip(item) {
			ids = append(ids, item.Id)
		}
	}
	if len(ids) == 0 {
		return false
	}

	err := this.try(func() { this.kj.EquipEnchant(ids, true) })
	if err != nil {
		this.raise("EquipEnchant failed", newFatalError(err))
		return true
	}

	this.debug("Equip enchant", "Count", len(ids))
	return true
}

func (this *fAdvTick) reset() {
	this.after = rngAdvStageInterval()
	this.bossWave = nil
	this.shouldStay = false
}

func rngAdvStageInterval() time.Duration {
	n := random.Range64Inc(int64(gconf.AdvStageIntervalMin), int64(gconf.AdvStageIntervalMax))
	return time.Duration(n)
}

func rngSummonBossInterval() time.Duration {
	n := random.Range64Inc(int64(gconf.AdvSummonBossIntervalMin),
		int64(gconf.AdvSummonBossIntervalMax))
	return time.Duration(n)
}

func rngHuntCreateInterval() time.Duration {
	n := random.Range64Inc(int64(gconf.HuntCreateIntervalMin), int64(gconf.HuntCreateIntervalMax))
	return time.Duration(n)
}

func rngTalentCreateInterval() time.Duration {
	n := random.Range64Inc(int64(gconf.TalentCreateIntervalMin), int64(gconf.TalentCreateIntervalMax))
	return time.Duration(n)
}

func rngEquipUpdateInterval() time.Duration {
	n := random.Range64Inc(int64(gconf.EquipUpdateIntervalMin), int64(gconf.EquipUpdateIntervalMax))
	return time.Duration(n)
}

func rngSummonWasInterval() time.Duration {
	n := random.Range64Inc(int64(gconf.SummonWasIntervalMin), int64(gconf.SummonWasIntervalMax))
	return time.Duration(n)
}
