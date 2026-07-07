package cheat

import (
	"errors"
	"fmt"
	"fs1/cms"
	"fs1/common/timeop"
	"fs1/common/zapper"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world/wcrew"
	"fs1/lobbyd/world/wfacility"
	"fs1/lobbyd/world/witem"
	"fs1/lobbyd/world/wtrack"
	"fs1/proto/c2l"
	"fs1/proto/co"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"
	"time"

	"github.com/gin-gonic/gin"
)

// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/LocalCheatBackend.cs#LocalCheatBackend — change both sides
// SERVER-PARITY (INTENTIONAL DIVERGENCE): cheat/setBoolVar (handleSetBoolVar — a transient genv dev
// flag) and cheat/delUniqueItem (handleDelUniqueItem) have no localbackend twin asserted; the
// localbackend mirrors handleItem / handleNewUniqueItem / handleMail only (storageLevel,
// facilityProducingStart, mainQuestGoTo are delegated to the Facility / Track authorities).

var gErrNoItem = errors.New("no item")

func Route(secure *gin.RouterGroup) {
	secure.POST("/cheat/item", handleItem)
	secure.POST("/cheat/newUniqueItem", handleNewUniqueItem)
	secure.POST("/cheat/delUniqueItem", handleDelUniqueItem)
	secure.POST("/cheat/setBoolVar", handleSetBoolVar)
	secure.POST("/cheat/mail", handleMail)
	secure.POST("/cheat/pendingMail", handlePendingMail)
	secure.POST("/cheat/mainQuestGoTo", handleMainQuestGoTo)
	secure.POST("/cheat/storageLevel", handleStorageLevel)
	secure.POST("/cheat/facilityProducingStart", handleFacilityProducingStart)
}

// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/LocalCheatBackend.cs#CheatItemAsync — change both sides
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

	// GetItem 적립 (GO_RULE.md standing rule). 단일 트랜잭션 규칙 — japchae 의 SpendItem
	// 분기(Amount<0)는 fs1 에 SpendItem 타입이 없어 제거: 양수 지급만 적립한다. trackDiff 를
	// 미리 만들어 SaveInventory 의 동일 tx 에 동봉하고(예전 별도 tx 의 AccumulateGetItems 제거),
	// tx 성공 후 메모리에 반영한다. 적립이 없으면(Amount<=0) trackDiff 는 nil — 비획득 경로.
	var trackDiff *genv.FTrackDiff
	if packet.Amount > 0 {
		trackDiff = genv.NewTrackDiff()
		grantedItem := &genv.FItem{Row: cms.Item[packet.No], Amount: int(packet.Amount)}
		wtrack.AccumulateToDiff(s, cms.TrackingTypeGetItem, grantedItem.Amount,
			int(grantedItem.Row.No), 0, trackDiff)
	}

	// Part D (users.level shadow) — a cheat Exp grant crossing a level threshold updates
	// users.level in the same tx. Detect BEFORE ApplyToInventory (reads the OLD Exp total).
	var userLevel *int32
	if lv, changed := witem.UserLevelDeltaFromDiff(s.Store().Inven, itemDiff); changed {
		userLevel = &lv
	}

	if err := wdb.SaveInventory(userId, itemDiff, trackDiff, userLevel); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInventorySaveFailed, err)
		return
	}

	witem.ApplyToInventory(s, itemDiff)
	if trackDiff != nil {
		wtrack.ApplyTrackDiff(s, trackDiff)
	}

	rtutil.Log(c, zapper.Int("ItemNo", int(packet.No)), zapper.Int("Amount", int(packet.Amount)),
		zapper.Int("Lv", int(int(packet.Lv))))

	out := &l2c.FCheatItem{
		ItemStatus: witem.DiffToProtoStatus(s, itemDiff, s.Store().Inven),
	}
	// 변경분이 있을 때만 동봉 — 변경 없으면 비워 두어 클라가 스킵한다.
	if trackDiff.HasChange() {
		out.TrackDiff = genv.ToProtoTrackDiff(trackDiff)
	}

	// D3: a facility/crew cheat grant also returns its facility/crew status so the
	// client's FacilityStore/CrewStore update in-session (the item-proto path excludes
	// facility/crew, so ItemStatus carries none of them). Omit-when-empty, mirroring the
	// trackDiff convention above — a plain stack-item cheat leaves both arrays nil.
	if facs := witem.FacilitiesFromDiff(itemDiff); len(facs) > 0 {
		out.Facility = make([]co.FFacility, 0, len(facs))
		for _, f := range facs {
			out.Facility = append(out.Facility, wfacility.ToProtoFacility(f))
		}
	}
	if crews := witem.CrewsFromDiff(itemDiff); len(crews) > 0 {
		out.Crew = make([]co.FCrew, 0, len(crews))
		for _, cr := range crews {
			out.Crew = append(out.Crew, wcrew.ToProtoCrew(cr))
		}
	}

	c.JSON(http.StatusOK, out)
}

// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/LocalCheatBackend.cs#CheatNewUniqueItemAsync — change both sides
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

	// newUniqueItem is NOT a GetItem-hook acquisition site (it is not in the maintained
	// hooked-paths list) — no track accumulation rides this save, so trackDiff is nil.
	if err := wdb.SaveInventory(userId, itemDiff, nil, nil); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInventorySaveFailed, err)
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

	// delUniqueItem is an item REMOVAL, not a GetItem acquisition — no track
	// accumulation rides this save, so trackDiff is nil.
	if err := wdb.SaveInventory(userId, itemDiff, nil, nil); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInventorySaveFailed, err)
		return
	}

	witem.ApplyToInventory(s, itemDiff)

	out := &l2c.FCheatDelUniqueItem{
		ItemStatus: witem.DiffToProtoStatus(s, itemDiff, s.Store().Inven),
	}

	c.JSON(http.StatusOK, out)
}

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
		rtutil.JsonSerrWithError(c, serr.CodeTrackSaveFailed, err)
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
		rtutil.JsonSerr(c, serr.CodeFacilityNotPlaced)
		return
	}

	newOpt := fmt.Sprintf(`{"level":%d}`, packet.Level)

	if err := wdb.SaveFacilityOpt(s.UserId(), storage.Id, newOpt); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeFacilitySaveFailed, err)
		return
	}

	// Memory apply only after tx success — keep the parsed storageLevel cache in
	// sync via SetOpt.
	storage.SetOpt(newOpt)

	rtutil.Log(c, zapper.Int("FacilityId", int(storage.Id)), zapper.Int("Level", int(packet.Level)))

	c.JSON(http.StatusOK, &l2c.FCheatStorageLevel{
		Facility: wfacility.ToProtoFacility(storage),
	})
}

// handleFacilityProducingStart is a DEV-ONLY cheat that BACKDATES a producing
// facility's producing_start_dt by `elapsed_sec` seconds, simulating that much
// elapsed production time WITHOUT having to wait in real time. It is the test/QA
// enabler for the whole production-settlement flow (changeProduction →
// addProducedCount → getProducedItems): a recipe's DurationSec can be hours, so
// without backdating there is no way to exercise "≥1 cycle elapsed" in a test.
//
// Semantics of elapsed_sec: the new producing_start_dt becomes (now - elapsed_sec).
// Since the settlement math is floor((now - producing_start_dt) / duration_sec),
// backdating by elapsed_sec makes the facility behave as if it had been producing
// for elapsed_sec seconds. Pass elapsed_sec = k * recipe.DurationSec to accrue
// exactly k collectable cycles.
//
// It mutates ONLY producing_start_dt; production_no, produced_count, the crew and
// the recipe are left exactly as they are — this cheat does not start production,
// it only fast-forwards an ALREADY-producing facility's clock.
//
// Preconditions (mirrors handleStorageLevel's nil/exists guards): the facility
// must exist, AND it must currently be producing — production_no != 0 AND a
// non-NULL producing_start_dt (a crew is/was assigned and a recipe is set). A
// crewless/idle facility (NULL clock) is rejected with CodeFacilityNoRecipe because
// there is no recipe/running clock to advance.
//
// INVARIANT: every failure path returns BEFORE any DB write or memory mutation.
func handleFacilityProducingStart(c *gin.Context) {
	packet := &c2l.FCheatFacilityProducingStart{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := validateCheatInProgress(c)
	if s == nil {
		return
	}

	facility := s.Store().Facility

	f, ok := facility.MapByFacilityId[packet.FacilityId]
	if !ok {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}

	// Must be actively producing: a recipe set (production_no != 0) AND a running
	// clock (producing_start_dt not NULL). Otherwise there is nothing to advance —
	// the facility has no recipe/clock to fast-forward.
	if f.ProductionNo == 0 || f.ProducingStartTime.IsZero() {
		rtutil.JsonSerr(c, serr.CodeFacilityNoRecipe)
		return
	}

	// Backdate the clock by elapsed_sec seconds. UnixSecNow truncates to whole
	// seconds (DATETIME(0) precision), matching how the production settlement reads
	// `now` — so the resulting cycle count is exact.
	backdated := time.Unix(timeop.UnixSecNow().Unix()-int64(packet.ElapsedSec), 0)

	// Persist via the existing changeProduction primitive: production_no AND
	// produced_production_no UNCHANGED (pass their current values), only
	// producing_start_dt = backdated. Single-table facilities UPDATE.
	if err := wdb.SaveFacilityChangeProduction(s.UserId(), f.Id, f.ProductionNo, f.ProducedProductionNo, backdated); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeFacilitySaveFailed, err)
		return
	}

	// Memory mirror (GO_RULE.md §API Coding Flow step 5) — the next API in this
	// session settles against the in-memory clock, so it must reflect the DB write.
	f.ProducingStartTime = backdated

	rtutil.Log(c, zapper.Int("FacilityId", int(f.Id)), zapper.Int("ElapsedSec", int(packet.ElapsedSec)))

	c.JSON(http.StatusOK, &l2c.FCheatFacilityProducingStart{
		Facility: wfacility.ToProtoFacility(f),
	})
}

// FS1: day mission / mate academy 미구현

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

		// DD3: this is a grant-only pipeline — facility/crew REMOVAL is out of scope
		// (facilities are removed via facility_id-keyed keep/demolish ops; crew has no
		// removal feature). Reject a negative-amount facility/crew cheat with a distinct,
		// honest code BEFORE the inven MapByItemNo lookup below — facility/crew items
		// never live in inven, so that lookup would always miss and return the misleading
		// CodeInsufficientItem ("you don't have it") instead of "this op is unsupported".
		if cms.IsFacilityType(itemRow.ItemType) || cms.IsCrewType(itemRow.ItemType) {
			rtutil.JsonSerr(c, serr.CodeFacilityCrewDecUnsupported)
			return nil
		}

		ig := myInven.MapByItemNo[itemRow.No]
		if ig == nil {
			rtutil.JsonSerr(c, serr.CodeInsufficientItem)
			return nil
		}

		if err := ig.CanDecAmount(amount); err != nil {
			rtutil.JsonSerr(c, serr.CodeInsufficientItem)
			return nil
		}

		// Dev-only: build the DecStack action INLINE rather than through a witem consume
		// export. The general Goods-material consume door is witem.ConsumeWithCargoFallback
		// (cargo-aware) and the low-level primitive is UNEXPORTED, so no route package can
		// warehouse-only a Goods material; this dev cheat is the ONE local exception and stays
		// inline so it opens no general escape hatch. CanDecAmount was validated just above, so
		// the action is guaranteed decrementable — append it and count it as the single ok action.
		stackItem := ig.ToStackItem()
		action := genv.NewItemActionDecStack(stackItem, amount)
		itemDiff.Actions = append(itemDiff.Actions, action)
		itemDiff.OkCount++
	}

	if err := witem.ValidateDiff(c, s, itemDiff); err != nil {
		rtutil.JsonSerrFull(c, err)
		return nil
	}

	return itemDiff
}
