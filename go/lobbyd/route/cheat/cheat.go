package cheat

import (
	"errors"
	"fmt"
	"fs1/cms"
	"fs1/common/zapper"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world/witem"
	"fs1/lobbyd/world/wtrack"
	"fs1/proto/c2l"
	"fs1/proto/co"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

var gErrNoItem = errors.New("no item")

func Route(secure *gin.RouterGroup) {
	secure.POST("/cheat/item", handleItem)
	secure.POST("/cheat/newUniqueItem", handleNewUniqueItem)
	secure.POST("/cheat/delUniqueItem", handleDelUniqueItem)
	secure.POST("/cheat/setBoolVar", handleSetBoolVar)

	// FS1: 나머지 cheat 핸들러는 의존 모듈 미구현으로 주석 유지
	// secure.POST("/cheat/newSeasonPass", handleNewSeasonPass)
	// secure.POST("/cheat/darkLvUp", handleDarkLvUp)
	// secure.POST("/cheat/advGoTo", handleAdvGoTo)
	// secure.POST("/cheat/clearHunt", handleClearHunt)
	// secure.POST("/cheat/finishHunt", handleFinishHunt)
	// secure.POST("/cheat/wasSetExp", handleWasSetExp)
	// secure.POST("/cheat/wasSetPity", handleWasSetPity)
	// secure.POST("/cheat/lumiSetExp", handleLumiSetExp)
	// secure.POST("/cheat/maCompleteCreate", handleMaCompleteCreate)
	// secure.POST("/cheat/maFinishCreate", handleMaFinishCreate)
	// secure.POST("/cheat/maEnchant", handleMaEnchant)
	// secure.POST("/cheat/resetContent", handleResetContent)
	// secure.POST("/cheat/refreshContent", handleRefreshContent)
	// secure.POST("/cheat/jobCompleteQuest", handleJobCompleteQuest)
	// secure.POST("/cheat/eventStepForward", handleEventStepForward)
	// secure.POST("/cheat/serverAge", handleServerAge)
	secure.POST("/cheat/mail", handleMail)
	secure.POST("/cheat/pendingMail", handlePendingMail)
	// secure.POST("/cheat/completePassQuest", handleCompletePassQuest)
	// secure.POST("/cheat/completeQuest", handleCompleteQuest)
	secure.POST("/cheat/mainQuestGoTo", handleMainQuestGoTo)
	secure.POST("/cheat/storageLevel", handleStorageLevel)
	// secure.POST("/cheat/dayMissionOpenAll", handleDayMissionOpenAll)
	// secure.POST("/cheat/mateAcademyLv", handleMateAcademyLv)
}

func handleItem(c *gin.Context) {
	packet := &c2l.FCheatItem{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := validateCheatInProgress(c)
	if s == nil {
		return
	}

	itemDiff := makeStackItemDiff(c, s, packet)
	if itemDiff == nil {
		return
	}

	userId := s.UserId()

	if err := wdb.SaveInventory(userId, itemDiff); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	witem.ApplyToInventory(s, itemDiff)

	// GetItem 적립 훅 (GO_RULE.md standing rule). japchae 의 SpendItem 분기(Amount<0)는
	// fs1 에 SpendItem 타입이 없어 제거 — 양수 지급만 적립한다
	if packet.Amount > 0 {
		grantedItem := &genv.FItem{Row: cms.Item[packet.No], Amount: int(packet.Amount)}
		if err := wtrack.AccumulateGetItems(s, []*genv.FItem{grantedItem}); err != nil {
			zapper.Error("Failed to accumulate get-item track on cheat item",
				"Error", err.Error(), "UserId", s.NumUserId())
		}
	}

	rtutil.Log(c, zapper.Int("ItemNo", int(packet.No)), zapper.Int("Amount", int(packet.Amount)),
		zapper.Int("Lv", int(int(packet.Lv))))

	out := &l2c.FCheatItem{
		ItemStatus: witem.DiffToProtoStatus(s, itemDiff, s.Store().Inven),
	}

	c.JSON(http.StatusOK, out)
}

func handleNewUniqueItem(c *gin.Context) {
	packet := &c2l.FCheatNewUniqueItem{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := validateCheatInProgress(c)
	if s == nil {
		return
	}

	itemRow := cms.Item[packet.No]
	if itemRow == nil {
		rtutil.JsonSerr(c, serr.CodeItemNotFound)
		return
	}

	rtutil.Log(c, zapper.Int("ItemNo", int(itemRow.No)), zapper.String("ItemType", itemRow.ItemType.String()))

	if !cms.IsUniqueType(itemRow.ItemType) {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParamIgnored, fmt.Errorf("not unique item"))
		return
	}
	if !cms.IsSimpleUniqueItemOpt(itemRow) {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParamIgnored,
			fmt.Errorf("use specific cheat for this"))
		return
	}

	itemDiff := genv.NewItemDiff()

	opt := witem.TryNewSimpleUniqueItemOpt(itemRow)
	witem.IncItemGroupToDiff(s, &genv.FItem{
		Row: itemRow,
		Opt: opt,
	}, itemDiff)

	if err := witem.ValidateDiff(c, s, itemDiff); err != nil {
		rtutil.JsonSerrFull(c, err)
		return
	}

	userId := s.UserId()

	if err := wdb.SaveInventory(userId, itemDiff); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	witem.ApplyToInventory(s, itemDiff)

	out := &l2c.FCheatNewUniqueItem{
		ItemStatus: witem.DiffToProtoStatus(s, itemDiff, s.Store().Inven),
	}

	c.JSON(http.StatusOK, out)
}

func handleDelUniqueItem(c *gin.Context) {
	packet := &c2l.FCheatDelUniqueItem{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := validateCheatInProgress(c)
	if s == nil {
		return
	}

	myInven := s.Store().Inven

	item := myInven.MapByItemId[packet.Id]
	if item == nil {
		rtutil.JsonSerr(c, serr.CodeItemNotFound)
		return
	}

	itemRow := item.GetRow()
	rtutil.Log(c, zapper.Int("ItemNo", int(itemRow.No)), zapper.String("ItemType", itemRow.ItemType.String()))

	uitem := item.ToUniqueItem()
	if uitem == nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParamIgnored, fmt.Errorf("not unique item"))
		return
	}

	itemDiff := genv.NewItemDiff()
	witem.ConsumeUniqueItemToDiff(uitem, itemDiff)

	if err := witem.ValidateDiff(c, s, itemDiff); err != nil {
		rtutil.JsonSerrFull(c, err)
		return
	}

	userId := s.UserId()

	if err := wdb.SaveInventory(userId, itemDiff); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	witem.ApplyToInventory(s, itemDiff)

	out := &l2c.FCheatDelUniqueItem{
		ItemStatus: witem.DiffToProtoStatus(s, itemDiff, s.Store().Inven),
	}

	c.JSON(http.StatusOK, out)
}

// FS1: handleNewSeasonPass 등 나머지 핸들러는 의존 모듈 미구현으로 주석 유지
/*
func handleNewSeasonPass(c *gin.Context) {
	packet := &c2l.FCheatNewSeasonPass{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := validateCheatInProgress(c)
	if s == nil {
		return
	}

	groupRow := cms.PassGroup[packet.PassGroupNo]
	if groupRow == nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam,
			fmt.Errorf("no pass group: %d", packet.PassGroupNo))
		return
	}
	if groupRow.PassItemNo.IsInvalid() {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam,
			fmt.Errorf("no pass item in pass group: %d", packet.PassGroupNo))
		return
	}

	myInven := s.Store().Inven

	if cms.IsPassExpired(groupRow.PassPackNoRow) {
		rtutil.JsonSerr(c, serr.CodePassExpired)
		return
	}

	if witem.HasSeasonPass(myInven, groupRow.PassPackNoRow, groupRow.PassItemNo) {
		rtutil.JsonSerr(c, serr.CodeUniqueItemExists)
		return
	}

	itemDiff := genv.NewItemDiff()
	opt := witem.TryNewSeasonPassUniqueItemOpt(groupRow.PassItemNoRow, groupRow.PassPackNoRow)

	witem.IncItemGroupToDiff(s, &genv.FItem{
		Row: groupRow.PassItemNoRow,
		Opt: opt,
	}, itemDiff)

	if err := witem.ValidateDiff(c, s, itemDiff); err != nil {
		rtutil.JsonSerrFull(c, err)
		return
	}

	if err := wdb.SaveInventory(s.UserId(), itemDiff); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	witem.ApplyToInventory(s, itemDiff)

	rtutil.Log(c, zapper.Int("PassGroupNo", int(packet.PassGroupNo)),
		zapper.Int("ItemNo", int(groupRow.PassItemNo)))

	out := &l2c.FCheatNewSeasonPass{
		PassGroupNo: packet.PassGroupNo,
		ItemStatus:  witem.DiffToProtoStatus(s, itemDiff, myInven),
	}

	c.JSON(http.StatusOK, out)
}

func handleDarkLvUp(c *gin.Context) {
	packet := &c2l.FCheatDarkLvUp{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := validateCheatInProgress(c)
	if s == nil {
		return
	}

	myHero := s.Store().Hero
	if myHero.TalentStatus == nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidState, fmt.Errorf("no talent status"))
		return
	}

	if myHero.DarkLv >= int(packet.Lv) {
		c.JSON(http.StatusOK, &l2c.FCheatDarkLvUp{
			Lv: int32(myHero.DarkLv),
		})
		return
	}

	wdb.UpdateHeroDarkLv(s.UserId(), packet.Lv, 0)

	myHero.DarkLv = int(packet.Lv)
	myHero.PaidInstallment = 0

	c.JSON(http.StatusOK, &l2c.FCheatDarkLvUp{
		Lv: packet.Lv,
	})
}

func handleAdvGoTo(c *gin.Context) {
	packet := &c2l.FCheatAdvGoTo{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := validateCheatInProgress(c)
	if s == nil {
		return
	}

	// validate the stage is reachable
	advType := packet.AdvType
	myAdv := world.GetCommonByAdvType(advType, s.Store())

	if myAdv == nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidState, fmt.Errorf("no adv"))
		return
	}
	if myAdv.CurrentStageRow == nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidState, fmt.Errorf("adv not created"))
		return
	}
	if advType == cms.AdvTypeHero && s.Store().Adv.SummonStageRow != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidState, fmt.Errorf("adv is in summon"))
		return
	}

	stageName := cms.ToStageName(int(packet.AreaSeq), int(packet.StageSeq))
	stageRow := cms.FindStageByName(stageName)
	if stageRow == nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, fmt.Errorf("no stage: %s", stageName))
		return
	}

	difficulty := num.Min(int32(packet.Difficulty), cms.AdvDifficultyMax)
	if myAdv.Difficulty == int(difficulty) && myAdv.CurrentStageRow.No == stageRow.No {
		c.JSON(http.StatusOK, l2c.FCheatSet{
			Msg: "Already in the stage",
		})
		return
	}

	areaRow := stageRow.AdvAreaNoRow
	if areaRow.OpenDifficulty > difficulty {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, fmt.Errorf("area difficulty is high: %d",
			areaRow.OpenDifficulty))
		return
	}

	reservedGoTo := &genv.FCheatAdvGoTo{
		StageRow:   stageRow,
		Difficulty: int(difficulty),
	}
	reservedGoTo.IsForward = shouldAdvGoForward(myAdv, reservedGoTo)
	myAdv.ReservedGoTo = reservedGoTo

	rtutil.Log(c,
		zapper.Int("StageNo", int(stageRow.No)),
		zapper.Bool("IsForward", reservedGoTo.IsForward),
	)

	c.JSON(http.StatusOK, &l2c.FCheatSet{
		Msg: fmt.Sprintf("Reserved to go to the stage for %s", advType.String()),
	})
}

func handleClearHunt(c *gin.Context) {
	packet := &c2l.FCheatClearHunt{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := validateCheatInProgress(c)
	if s == nil {
		return
	}

	whunt.ClearHunt(s.UserId())
	s.Store().HuntContent.Hunt = nil

	out := &l2c.FCheatSet{
		Msg: fmt.Sprintf("Hunt state: %v", cms.HuntStateReady),
	}
	c.JSON(http.StatusOK, out)
}

func handleFinishHunt(c *gin.Context) {
	packet := &c2l.FCheatFinishHunt{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := validateCheatInProgress(c)
	if s == nil {
		return
	}

	s.Store().HuntContent.Hunt.RemainTimeInSec = 0
	out := &l2c.FCheatSet{
		Msg: "Hunt finish reserved",
	}
	c.JSON(http.StatusOK, out)
}

func handleResetContent(c *gin.Context) {
	packet := &c2l.FCheatResetContent{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := validateCheatInProgress(c)
	if s == nil {
		return
	}

	if !cms.IsValidResetContent(int32(packet.Content)) {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}

	if err := world.IncResetCounter(packet.Content); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	var resetCounter int
	if cms.IsServerResetContent(packet.Content) {
		resetCounter = world.ServerResetCounter(s.Store().Hero.RegServer.ServerId, packet.Content)
	} else {
		resetCounter = world.ResetCounter(packet.Content)
	}

	out := &l2c.FCheatSet{
		Msg: fmt.Sprintf("Reset %v: counter %d", packet.Content, resetCounter),
	}
	c.JSON(http.StatusOK, out)
}

func handleRefreshContent(c *gin.Context) {
	packet := &c2l.FCheatRefreshContent{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := validateCheatInProgress(c)
	if s == nil {
		return
	}

	if !cms.IsValidResetContent(int32(packet.Content)) {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}

	switch packet.Content {
	case cms.ResetContentGuildRaid:
		if err := guild.RefreshGuildRaidForDev(); err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		}
	default:
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}

	out := &l2c.FCheatSet{
		Msg: "Refreshed",
	}
	c.JSON(http.StatusOK, out)
}

func handleEventStepForward(c *gin.Context) {
	packet := &c2l.FCheatEventStepForward{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := validateCheatInProgress(c)
	if s == nil {
		return
	}

	// default error response
	out := &l2c.FCheatEventStepForward{
		PackNo:   packet.PackNo,
		ToStep:   packet.ToStep,
		DelaySec: packet.DelaySec,
	}

	packRow := cms.EventTemplatePack[packet.PackNo]
	if packRow == nil {
		out.Error = "no pack"
		c.JSON(http.StatusOK, out)
		return
	}

	curStep := cms.AssessEventStep(packRow)
	if curStep == cms.EventStepMax {
		out.Error = "already in final step"
		c.JSON(http.StatusOK, out)
		return
	}

	if curStep+1 != packet.ToStep {
		out.Error = "request step is not next"
		c.JSON(http.StatusOK, out)
		return
	}

	if packet.DelaySec > 0 {
		time.AfterFunc(time.Duration(packet.DelaySec)*time.Second, func() {
			cms.EventStepForward(packRow, curStep)
			wtrack.RefreshEvent(s.UserId(), s.Store())
		})
	} else {
		cms.EventStepForward(packRow, curStep)
		if err := wtrack.RefreshEvent(s.UserId(), s.Store()); err != nil {
			out.Error = fmt.Sprintf("failed to refresh event: %v", err)
			c.JSON(http.StatusOK, out)
			return
		}
	}

	if packet.ToStep == cms.EventStepPlayExpired {
		resetContent := packRow.ResetContent
		if err := world.IncResetCounter(resetContent); err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
			return
		}
	}

	out.Ok = true
	out.Events = genv.ToProtoEvents(s.Store().Track.EventMap)

	c.JSON(http.StatusOK, out)
}

func handleServerAge(c *gin.Context) {
	packet := &c2l.FCheatServerAge{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := validateCheatInProgress(c)
	if s == nil {
		return
	}

	now := time.Now()
	oldAge := server.GetAge(packet.ServerId, now)
	server.SetServerAgeForCheat(packet.ServerId, int(packet.Age))
	newAge := server.GetAge(packet.ServerId, now)

	if packet.DelaySec > 0 {
		time.AfterFunc(time.Duration(packet.DelaySec)*time.Second, func() {
			world.ApplyCheatServerAge(packet.ServerId, newAge-oldAge)
		})
	} else {
		if err := world.ApplyCheatServerAge(packet.ServerId, newAge-oldAge); err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
			return
		}
	}

	out := &l2c.FCheatServerAge{
		ServerId: packet.ServerId,
		Age:      int32(server.GetAge(packet.ServerId, now)),
	}

	c.JSON(http.StatusOK, out)
}

func handleCompletePassQuest(c *gin.Context) {
	packet := &c2l.FCheatCompletePassQuest{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := validateCheatInProgress(c)
	if s == nil {
		return
	}

	// validate
	questRow := cms.Quest[packet.QuestNo]
	if questRow == nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, fmt.Errorf("no quest: %d", packet.QuestNo))
		return
	}
	if !cms.IsAccumulatingQuestType(questRow.QuestType) {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam,
			fmt.Errorf("quest type is not accumulative: %d", questRow.QuestType))
		return
	}

	myPass := s.Store().Track.PassMap[packet.PassPackNo]
	if myPass == nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, fmt.Errorf("no pass: %d", packet.PassPackNo))
		return
	}
	if myPass.Row.QuestPackNoRow == nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam,
			fmt.Errorf("quest pack is not defined: %d", myPass.Row.No))
		return
	}

	// build changes
	newPassAccum := genv.NewPassAccum(&myPass.Accum)
	if len(newPassAccum.Quests) == 0 {
		genv.ResetQuestsForPass(newPassAccum)
	}
	bExists := false
	for _, quest := range newPassAccum.Quests {
		if quest.QuestNo == packet.QuestNo {
			quest.State = cms.QuestStateComplete
			newPassAccum.QuestUpdatedTime = time.Now()
			bExists = true
			break
		}
	}
	if !bExists {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam,
			fmt.Errorf("quest not found in pass: %d", packet.QuestNo))
		return
	}

	// update db
	if err := wdb.SaveCompletePassQuest(s.UserId(), packet.PassPackNo,
		newPassAccum.Quests, newPassAccum.QuestUpdatedTime); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
	}

	// update memory
	wtrack.ApplyPassAccum(s, packet.PassPackNo, newPassAccum)

	// response
	out := &l2c.FCheatCompletePassQuest{
		PassPackNo: packet.PassPackNo,
		QuestNo:    packet.QuestNo,
	}

	c.JSON(http.StatusOK, out)
}

func handleCompleteQuest(c *gin.Context) {
	packet := &c2l.FCheatCompleteQuest{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := validateCheatInProgress(c)
	if s == nil {
		return
	}

	// validate
	questRow := cms.Quest[packet.QuestNo]
	if questRow == nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, fmt.Errorf("no quest: %d", packet.QuestNo))
		return
	}
	if !cms.IsAccumulatingQuestType(questRow.QuestType) {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam,
			fmt.Errorf("quest type is not accumulative: %d", questRow.QuestType))
		return
	}

	questGroup := s.Store().Track.QuestGroupMap[packet.QuestPackNo]
	if questGroup == nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam,
			fmt.Errorf("no quest group: %d", packet.QuestPackNo))
		return
	}

	// build changes
	newQuestGroup := genv.NewQuestGroup(questGroup)
	bExists := false
	for _, quest := range newQuestGroup.Quests {
		if quest.QuestNo == packet.QuestNo {
			quest.State = cms.QuestStateComplete
			newQuestGroup.QuestUpdatedTime = time.Now()
			bExists = true
			break
		}
	}
	if !bExists {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam,
			fmt.Errorf("quest not found in quest group: %d", packet.QuestNo))
		return
	}

	// update db
	if err := wdb.SaveCompleteQuest(s.UserId(), newQuestGroup); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
	}

	// update memory
	wtrack.ApplyQuestGroup(s, newQuestGroup)

	// response
	out := &l2c.FCheatCompleteQuest{
		QuestPackNo: packet.QuestPackNo,
		QuestNo:     packet.QuestNo,
	}

	c.JSON(http.StatusOK, out)
}
*/

// japchae handleGuideQuestGoTo 포팅 (guide quest → main quest).
// 지정한 메인 퀘스트의 미보상 상태로 점프시키는 치트 — 보상 통합 테스트의 enabler (R9).
func handleMainQuestGoTo(c *gin.Context) {
	packet := &c2l.FCheatMainQuestGoTo{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := validateCheatInProgress(c)
	if s == nil {
		return
	}

	// japchae 는 Track 미로드 상태에서 그대로 역참조해 패닉했다(cheat.go:754) —
	// fs1 은 명시적으로 거부한다 (클라이언트는 track/status 를 먼저 호출)
	if s.Store().Track == nil {
		rtutil.JsonSerr(c, serr.CodeInvalidState)
		return
	}

	mainQuest := s.Store().Track.MainQuest
	if mainQuest.Row != nil && mainQuest.Row.No == packet.MainQuestNo {
		rtutil.JsonSerrWithError(c,
			serr.CodeInvalidParamIgnored, errors.New("already in the same main quest"))
		return
	}

	newQuestRow := cms.MainQuest[packet.MainQuestNo]
	if newQuestRow == nil {
		rtutil.JsonSerrWithError(c,
			serr.CodeInvalidParamIgnored, fmt.Errorf("no main quest: %d", packet.MainQuestNo))
		return
	}

	// state 는 일반 부여와 동일한 규칙으로 파생 (PrevStartDialogueNo==0 → in_progress)
	newState := genv.DeriveMainQuestState(newQuestRow)
	if err := wdb.SaveMainQuestReward(s.UserId(), nil, newQuestRow.No, 0,
		newState, false); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	rtutil.Log(c, zapper.Int("MainQuestNo", int(newQuestRow.No)))

	wtrack.RewardMainQuest(s, newQuestRow.No, false)
	// 전체 완료(rewarded=true) 상태에서 goto 하는 경우 DB 는 rewarded=0 으로 덮였으나
	// RewardMainQuest(rewarded=false)는 메모리 Rewarded 를 건드리지 않는다 — 명시적으로 동기화
	s.Store().Track.MainQuest.Rewarded = false

	out := &l2c.FCheatMainQuestGoTo{
		NewMainQuestNo: newQuestRow.No,
	}

	c.JSON(http.StatusOK, out)
}

// handleStorageLevel directly sets a user's storage facility to the requested
// level — a dev cheat with no material cost and no unlock-level gating. It finds
// the user's storage-typed facility (any state), rewrites its opt blob, persists
// the opt update, then syncs memory.
//
// INVARIANT: every failure path returns BEFORE any DB write or memory mutation.
func handleStorageLevel(c *gin.Context) {
	packet := &c2l.FCheatStorageLevel{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := validateCheatInProgress(c)
	if s == nil {
		return
	}

	// The requested level must correspond to an existing StorageLevel row.
	if _, ok := cms.StorageLevel[cms.FStorageLevelNo(packet.Level)]; !ok {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}

	facility := s.Store().Facility
	if facility == nil {
		rtutil.JsonSerr(c, serr.CodeInvalidState)
		return
	}

	// Find the user's storage-typed facility (any state). Scanning the player's
	// own in-memory collection is fine — the CmsEx no-scan rule targets CMS
	// arrays, not per-user runtime collections.
	var storage *genv.FFacilityItem
	for _, f := range facility.MapByFacilityId {
		row, ok := cms.Facility[f.No]
		if ok && row.FacilityType == cms.FacilityTypeStorage {
			storage = f
			break
		}
	}
	if storage == nil {
		rtutil.JsonSerr(c, serr.CodeInvalidState)
		return
	}

	newOpt := fmt.Sprintf(`{"level":%d}`, packet.Level)

	if err := wdb.SaveFacilityOpt(s.UserId(), storage.Id, newOpt); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	// Memory apply only after tx success — keep the parsed storageLevel cache in
	// sync via SetOpt.
	storage.SetOpt(newOpt)

	rtutil.Log(c, zapper.Int("FacilityId", int(storage.Id)), zapper.Int("Level", int(packet.Level)))

	c.JSON(http.StatusOK, &l2c.FCheatStorageLevel{
		Facility: cheatToProtoFacility(storage),
	})
}

// cheatToProtoFacility maps a facility item to its co.FFacility wire form. It
// duplicates route/facility.toProtoFacility (which is unexported in that
// package) for this dev-only cheat; the mapping is a trivial struct copy plus
// the producing-start time→Unix conversion.
func cheatToProtoFacility(f *genv.FFacilityItem) co.FFacility {
	producingStartUs := cms.FI64Id(0)
	if !f.ProducingStartTime.IsZero() {
		producingStartUs = cms.FI64Id(f.ProducingStartTime.Unix())
	}
	return co.FFacility{
		Id:               f.Id,
		No:               f.No,
		State:            f.State,
		PosX:             f.PosX,
		PosY:             f.PosY,
		Direction:        f.Direction,
		ProducingItemNo:  f.ProducingItemNo,
		ProducedCount:    f.ProducedCount,
		ProducingStartUs: producingStartUs,
		AssignedCrewNo:   f.AssignedCrewNo,
		Opt:              f.Opt,
	}
}

// FS1: 이하 미복원 (day mission / mate academy)
/*
func handleDayMissionOpenAll(c *gin.Context) {
	packet := &c2l.FCheatDayMissionOpenAll{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := validateCheatInProgress(c)
	if s == nil {
		return
	}
	trackStore := s.Store().Track

	packRow := cms.DayMissionPack[packet.No]
	now := time.Now()

	dayMission, ok := trackStore.DayMissionMap[packRow.No]
	if !ok {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam,
			fmt.Errorf("day mission not found: %d", packRow.No))
		return
	}

	if cms.IsDayMissionExpiredAt(packRow, now, dayMission.CreatedDt) {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam,
			fmt.Errorf("day mission expired: %d", packet.No))
		return
	}

	// unlock
	if !wunlock.IsDayMissionUnlocked(packRow, s.Store()) {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam,
			fmt.Errorf("day mission locked: %d", packet.No))
		return
	}

	for i := dayMission.Day + 1; i <= len(packRow.DayMissionNoRows); i++ {
		dbDayMission := &genv.FDayMission{
			Row:           packRow,
			Day:           i,
			DayAddedTime:  now,
			ClearRewarded: dayMission.ClearRewarded,
			CreatedDt:     dayMission.CreatedDt,
		}
		questPackRowToAdd := packRow.DayMissionNoRows[i-1].QuestPackNoRow

		newQuest := genv.NewDefaultQuestGroup(questPackRowToAdd)
		if err := wdb.InsertDayMissionQuest(s.UserId(), newQuest, dbDayMission); err != nil {
			rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
			return
		}
		trackStore.DayMissionMap[packRow.No] = dbDayMission
		trackStore.QuestGroupMap[questPackRowToAdd.No] = newQuest
	}

	out := &l2c.FCheatDayMissionOpenAll{
		No:          packet.No,
		DayMissions: genv.ToProtoDayMissions(trackStore.DayMissionMap),
		QuestGroups: genv.ToProtoQuestGroups(trackStore.QuestGroupMap),
	}

	c.JSON(http.StatusOK, out)
}

func handleMateAcademyLv(c *gin.Context) {
	packet := &c2l.FCheatMateAcademyLv{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := session.Default(c)
	if s == nil {
		return
	}

	myInven := s.Store().Inven
	myMateReg := s.Store().MateReg

	costItem := witem.GetStackable(myInven, cms.ItemNoMateExp)
	if costItem == nil {
		rtutil.JsonSerrWithError(c, serr.CodeInsufficientExp, gErrNoItem)
		return
	}

	newLvRow, _ := cms.GetMateLv(int(packet.Lv))

	itemDiff := genv.NewItemDiff()
	costAmount := 0
	witem.ConsumeStackItemToDiff(costItem, costAmount, itemDiff)

	if err := wdb.SaveMateCommon(s.UserId(), int(newLvRow.Lv),
		myMateReg.DuelLv, itemDiff, nil); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	myMateReg.LvRow = newLvRow

	out := &l2c.FCheatMateAcademyLv{
		Lv: newLvRow.Lv,
	}

	c.JSON(http.StatusOK, out)
}
*/

func validateCheatInProgress(c *gin.Context) *session.FSession {
	s := session.Default(c)
	if !s.IsDevAccount() {
		rtutil.JsonSerr(c, serr.CodeCheatForbidden)
		return nil
	}

	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return nil
	}

	return s
}

func makeStackItemDiff(c *gin.Context, s *session.FSession,
	packet *c2l.FCheatItem) *genv.FItemDiff {

	if packet.Amount == 0 {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, fmt.Errorf("amount is 0"))
		return nil
	}

	itemRow := cms.Item[packet.No]
	if itemRow == nil {
		rtutil.JsonSerr(c, serr.CodeItemNotFound)
		return nil
	}
	if cms.IsUniqueType(itemRow.ItemType) {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParamIgnored,
			fmt.Errorf("not stackable item: %v", itemRow.ItemType))
		return nil
	}

	lv := int(packet.Lv)
	amount := int(packet.Amount)

	if lv < 0 {
		// currently negative lv is not used
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, fmt.Errorf("negative lv is not allowed"))
		return nil
	}
	// FS1: cms.CanItemHaveLv 미구현으로 주석 유지
	/*
		} else if lv > 0 && !cms.CanItemHaveLv(itemRow, int32(lv)) {
			rtutil.JsonSerrWithError(c, serr.CodeInvalidParamIgnored, fmt.Errorf("lv is not valid for %d",
				itemRow.No))
			return nil
		}
	*/

	myInven := s.Store().Inven
	itemDiff := genv.NewItemDiff()

	if amount > 0 {
		witem.IncItemGroupToDiff(s, &genv.FItem{
			Row:    itemRow,
			Amount: amount,
			Lv:     lv,
		}, itemDiff)
		if err := witem.ValidateDiff(c, s, itemDiff); err != nil {
			rtutil.JsonSerrFull(c, err)
			return nil
		}
	} else {
		amount := -amount
		ig := myInven.MapByItemNo[itemRow.No]
		if ig == nil {
			rtutil.JsonSerr(c, serr.CodeInsufficientItem)
			return nil
		}

		if err := ig.CanDecAmount(amount); err != nil {
			rtutil.JsonSerr(c, serr.CodeInsufficientItem)
			return nil
		}

		witem.ConsumeStackItemToDiff(ig.ToStackItem(), amount, itemDiff)
	}

	if err := witem.ValidateDiff(c, s, itemDiff); err != nil {
		rtutil.JsonSerrFull(c, err)
		return nil
	}

	return itemDiff
}

/*
func shouldAdvGoForward(adv *genv.FAdvCommon, cheat *genv.FCheatAdvGoTo) bool {
	if adv.Difficulty < cheat.Difficulty {
		return true
	}

	if adv.Difficulty > cheat.Difficulty {
		return false
	}

	return adv.CurrentStageRow.No < cheat.StageRow.No
}
*/
