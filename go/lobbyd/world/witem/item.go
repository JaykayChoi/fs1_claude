package witem

import (
	"errors"
	"fmt"
	"fs1/cms"
	"fs1/common/container"
	"fs1/common/sqflake"
	"fs1/common/zapper"
	"fs1/lobbyd/gconf"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/subsys/notifier"
	"fs1/lobbyd/world/wfacility"
	"fs1/proto/co"
	"fs1/serr"
	"slices"

	"github.com/gin-gonic/gin"
)

// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/World/LocalItemWorld.cs#LocalItemWorld — change both sides
// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/CargoCostBlend.cs#CargoCostBlend — change both sides

type IApplyListener interface {
	OnAction(action genv.IItemAction) error
	OnComplete() error
}
type fItemActionInc struct {
	action    genv.IItemAction
	isCreated bool
}

type FNewApplyListenerFn func(s genv.ISession, diff *genv.FItemDiff) IApplyListener

var gIdGen *sqflake.FGen
var gNewApplyListenerFn FNewApplyListenerFn
var gErrEmptyItemDiff = errors.New("empty item diff")

func Init(fn FNewApplyListenerFn) {
	gIdGen = sqflake.NewGen(gconf.SqflakeNodeId)
	gNewApplyListenerFn = fn
}

func GenId() cms.FItemId {
	return cms.FItemId(gIdGen.Next())
}

func DiffToProtoStatus(s *session.FSession, diff *genv.FItemDiff, myInven *genv.FInven) []co.FItem {
	var protoItemArr []co.FItem

	if genv.IsEmptyItemDiff(diff) {
		return protoItemArr
	}

	if diff.State != genv.ItemDiffStateApplied {
		genv.LogInvalidItemDiffState(diff, s.UserId())
		return protoItemArr
	}

	diff.State = genv.ItemDiffStatePacketized

	protoItemArr = make([]co.FItem, 0, len(diff.Actions))

	for _, action := range diff.Actions {
		if action.Err() != nil {
			continue
		}
		// Facility/crew actions are applied to Store().Facility / Store().Crew and carry
		// NO inven AppliedGroup, so they must NOT be emitted as co.FItem (they go out as
		// co.FFacility/co.FCrew via FacilitiesFromDiff/CrewsFromDiff). This `continue`
		// MUST precede the AppliedGroup().ToStackItem() deref below — AppliedGroup is nil
		// for a routed facility/crew action, so a late skip would nil-deref.
		if cms.IsFacilityType(action.Row().ItemType) || cms.IsCrewType(action.Row().ItemType) {
			continue
		}
		switch action.Type() {
		case genv.ItemActionTypeIncStack:
			fallthrough
		case genv.ItemActionTypeDecStack:
			fallthrough
		case genv.ItemActionTypeLvStack:
			item := action.AppliedGroup().ToStackItem()
			if containsProtoItem(protoItemArr, item.Id) {
				continue
			}
			protoItemArr = append(protoItemArr, ToProtoItem(item))
		case genv.ItemActionTypeIncUnique:
			ia := action.(*genv.FItemActionIncUnique)
			for _, entry := range ia.Entries {
				if containsProtoItem(protoItemArr, entry.Applied.Id) {
					continue
				}
				protoItemArr = append(protoItemArr, ToProtoItem(entry.Applied))
			}
		case genv.ItemActionTypeDecUnique:
			ia := action.(*genv.FItemActionDecUnique)
			for _, entry := range ia.Entries {
				if containsProtoItem(protoItemArr, entry.Applied.Id) {
					continue
				}
				item := ToProtoItem(entry.Applied)
				item.Amount = 0
				protoItemArr = append(protoItemArr, item)
			}
		case genv.ItemActionTypeLvUnique:
			ia := action.(*genv.FItemActionLvUnique)
			if containsProtoItem(protoItemArr, ia.Applied.Id) {
				continue
			}
			protoItemArr = append(protoItemArr, ToProtoItem(ia.Applied))
		case genv.ItemActionTypeOptUnique:
			ia := action.(*genv.FItemActionOptUnique)
			if containsProtoItem(protoItemArr, ia.Applied.Id) {
				continue
			}
			protoItemArr = append(protoItemArr, ToProtoItem(ia.Applied))
		}
	}

	return protoItemArr
}

func MapToProtoItems(src map[cms.FItemId]genv.IItem) []co.FItem {
	return container.MapToSliceFunc(src, ToProtoItem)
}

func ToProtoItem(v1 genv.IItem) co.FItem {
	return co.FItem{
		Id:     v1.GetId(),
		No:     v1.GetRow().No,
		Amount: cms.FI64Id(v1.GetAmount()),
		Lv:     int32(v1.GetLv()),
		Opt:    v1.GetOpt(),
	}
}

// increase, decrease(consume)
func ItemDiffToProtoItems(s *session.FSession, src *genv.FItemDiff) []co.FItem {
	var protoItemArr []co.FItem

	if genv.IsEmptyItemDiff(src) {
		return protoItemArr
	}

	if src.State != genv.ItemDiffStateApplied {
		genv.LogInvalidItemDiffState(src, s.UserId())
		return protoItemArr
	}

	src.State = genv.ItemDiffStatePacketized

	return DiffToProtoDiffWithoutState(src)
}

func DiffToProtoDiffWithoutState(src *genv.FItemDiff) []co.FItem {
	var protoItemArr []co.FItem

	if genv.IsEmptyItemDiff(src) {
		return protoItemArr
	}

	for _, action := range src.Actions {
		if action.Err() != nil {
			continue
		}
		// Facility/crew actions are not items — exclude from the item-proto path so a
		// cheat/mail facility/crew grant is not double-emitted as both co.FItem and
		// co.FFacility/co.FCrew. Placed before any type-switch deref (mirrors
		// DiffToProtoStatus; DecStack here reads AppliedGroup which is nil for them).
		if cms.IsFacilityType(action.Row().ItemType) || cms.IsCrewType(action.Row().ItemType) {
			continue
		}
		switch action.Type() {
		case genv.ItemActionTypeIncStack:
			ia := action.(*genv.FItemActionIncStack)
			protoItemArr = append(protoItemArr, co.FItem{
				Id:     ia.Id,
				No:     ia.No(),
				Amount: cms.FI64Id(ia.Amount),
				Lv:     int32(ia.Lv),
			})
		case genv.ItemActionTypeIncUnique:
			ia := action.(*genv.FItemActionIncUnique)
			for _, entry := range ia.Entries {
				protoItemArr = append(protoItemArr, co.FItem{
					Id:     entry.Id,
					No:     ia.No(),
					Amount: 1,
					Lv:     int32(entry.Lv),
					Opt:    entry.OptStr,
				})
			}
		case genv.ItemActionTypeDecStack:
			ia := action.(*genv.FItemActionDecStack)
			protoItemArr = append(protoItemArr, co.FItem{
				Id:     ia.Id,
				No:     ia.No(),
				Amount: -cms.FI64Id(ia.Amount),
				Lv:     int32(action.AppliedGroup().ToStackItem().Lv),
			})
		case genv.ItemActionTypeDecUnique:
			ia := action.(*genv.FItemActionDecUnique)
			for _, entry := range ia.Entries {
				protoItemArr = append(protoItemArr, co.FItem{
					Id:     entry.Id,
					No:     ia.No(),
					Amount: -1,
				})
			}
		}
	}

	return protoItemArr
}

// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/World/LocalItemWorld.cs#CheckCost — change both sides
func CheckCost(myInven *genv.FInven, itemNo cms.FItemNo, cost int) (genv.IItemGroup, error) {
	ig := myInven.MapByItemNo[itemNo]
	if ig == nil {
		err := fmt.Errorf("Empty inventory")
		return nil, err
	}

	if err := ig.CanDecAmount(cost); err != nil {
		return nil, err
	}

	return ig, nil
}

func ValidateDiff(c *gin.Context, s *session.FSession, diff *genv.FItemDiff) *serr.FError {
	if err := ValidateOptionalDiff(c, s, diff); err != nil {
		return err
	}

	if diff.OkCount == 0 {
		return serr.New(serr.CodeUnavailable, gErrEmptyItemDiff)
	}

	return nil
}

// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/World/LocalItemWorld.cs#ValidateOptionalDiff — change both sides
func ValidateOptionalDiff(c *gin.Context, s *session.FSession, diff *genv.FItemDiff) *serr.FError {
	if len(diff.MultiFailedItems) > 0 {
		rtutil.Log(c, zapper.String("MultiFailedItems", fmt.Sprintf("%v", diff.MultiFailedItems)))
		zapper.Error("MultiFailedItems", "AccountId", s.NumAccountId(), "UserId", s.NumUserId(),
			"ItemNo", diff.MultiFailedItems[0])
		return serr.New(serr.CodeInsufficientItem, nil)
	}

	if len(diff.InsufficientItems) > 0 {
		rtutil.Log(c, zapper.String("InsufficientItems", fmt.Sprintf("%v", diff.InsufficientItems)))
		return serr.New(serr.CodeInsufficientItem, nil)
	}

	if len(diff.OverflowItems) > 0 {
		rtutil.Log(c, zapper.String("OverflowItems", fmt.Sprintf("%v", diff.OverflowItems)))
		return serr.New(serr.CodeItemLimitExceeded, nil)
	}

	if len(diff.BadUniqueItems) > 0 {
		rtutil.Log(c, zapper.String("BadUniqueItems", fmt.Sprintf("%v", diff.BadUniqueItems)))
		return serr.New(serr.CodeUnavailable, gErrBadUniqueItemOpt)
	}

	// Storage capacity gate (Phase 3). Runs AFTER the per-item validity checks
	// above so an already-invalid diff fails with its specific code first.
	//
	// Loadedness guard: CheckStorageCapacity is pure and treats "no placed
	// storage" as capacity 0, which would wrongly block ANY net-positive Goods
	// grant on a path where the facility store is not loaded yet (e.g. account
	// creation in route/auth/defaults.go runs giveDefaultItems BEFORE
	// giveDefaultFacilities, so store.Facility is nil there). So we skip the
	// gate entirely when the store / inventory / facility cache is not loaded —
	// those paths are not user-driven capacity abuse and must not be blocked.
	// GoodsNetIncreaseOf<=0 diffs are already grandfathered inside the checker.
	store := s.Store()
	if store != nil && store.Inven != nil && store.Facility != nil {
		if err := CheckStorageCapacity(store.Inven, store, diff); err != nil {
			rtutil.Log(c, zapper.String("StorageCapacityExceeded",
				fmt.Sprintf("net=%d used=%d cap=%d",
					GoodsNetIncreaseOf(diff), UsedCapacity(store.Inven), StorageCapacity(store))))
			return err
		}
	}

	return nil
}

// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/World/LocalItemWorld.cs#ConsumeUniqueItemToDiff — change both sides
func ConsumeUniqueItemToDiff(item *genv.FUniqueItem, diff *genv.FItemDiff) {
	for _, action := range diff.Actions {
		if action.No() != item.GetRow().No {
			continue
		}
		if action.Type() != genv.ItemActionTypeDecUnique {
			continue
		}
		if action.Err() != nil {
			// already failed to consume this item
			diff.MultiFailedItems = container.AddUniqueToSlice(diff.MultiFailedItems, action.No())
			return
		}
		ia := action.(*genv.FItemActionDecUnique)
		if slices.ContainsFunc(ia.Entries, func(entry *genv.FDecUniqueItemEntry) bool {
			return entry.Id == item.Id
		}) {
			action.Raise(fmt.Errorf("unique item already consumed: %d", item.Id))
			diff.InsufficientItems = container.AddUniqueToSlice(diff.InsufficientItems, action.No())
			continue
		}
		ia.Entries = append(ia.Entries, &genv.FDecUniqueItemEntry{Id: item.Id})
		return
	}

	action := genv.NewItemActionDecUnique(item)
	diff.Actions = append(diff.Actions, action)
	diff.OkCount++
}

// consumeStackItemToDiff is the low-level DecStack primitive — the CAPSTONE of the single
// Goods-material consume door. It is UNEXPORTED on purpose: no route package can call it, so
// a new consume site is structurally forced onto a named door (ConsumeWithCargoFallback /
// ConsumeWithCargoFallbackBatch / SpendCurrency / MoveWarehouseToCargo) rather than silently
// skipping the 선창 cargo-fallback path. The in-package named ops above wrap it.
//
// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/World/LocalItemWorld.cs#ConsumeStackItemToDiff — change both sides
// (the C# twin keeps its exported name; the go primitive is unexported as the compiler wall — the
// anchor names the C# target, which is unchanged.)
func consumeStackItemToDiff(item *genv.FStackItem, amount int, diff *genv.FItemDiff) {
	itemNo := item.GetRow().No

	if amount < 0 {
		panic("negative amount to consume")
	}

	if amount == 0 {
		return
	}

	for _, action := range diff.Actions {
		if action.No() != itemNo {
			continue
		}
		if action.Type() != genv.ItemActionTypeDecStack {
			continue
		}
		if action.Err() != nil {
			// already failed to consume this item
			diff.MultiFailedItems = container.AddUniqueToSlice(diff.MultiFailedItems, action.No())
			return
		}

		ia := action.(*genv.FItemActionDecStack)
		ia.Raise(item.CanDecAmount(ia.Amount + amount))
		if ia.Err() != nil {
			diff.InsufficientItems = container.AddUniqueToSlice(diff.InsufficientItems, action.No())
			continue
		}

		ia.Amount += amount
		return
	}

	action := genv.NewItemActionDecStack(item, amount)
	diff.Actions = append(diff.Actions, action)

	action.Raise(item.CanDecAmount(amount))
	if action.Err() != nil {
		diff.InsufficientItems = container.AddUniqueToSlice(diff.InsufficientItems, action.No())
	} else {
		diff.OkCount++
	}
}

// AddStackItemToDiff CREDITS `amount` units of `item` (an already-resolved stack)
// into `diff` — the symmetric INVERSE of consumeStackItemToDiff above (which
// debits). It is the single sanctioned stack-credit entry point: trade-sell gold
// proceeds use it, and future refunds / reward grants of a KNOWN stack should reuse
// it rather than hand-building an IncStack action.
//
// Sign convention (shared with consumeStackItemToDiff): `amount` is a POSITIVE
// magnitude — never a negative "inverse debit". A credit carries no sufficiency
// check (unlike a debit), subject only to the storage-capacity gate that runs later
// inside ValidateDiff. amount == 0 is a no-op; a negative amount is a programmer
// error and panics, mirroring Consume.
//
// It delegates to IncItemGroupToDiff — the SAME finalize path every other grant
// (drops, production collect, facility buy, unloadCargo) runs through — so the
// produced IncStack action gets its item Id resolved, vault-vs-items routing, and
// average_cost blend handled identically to a normal acquisition. A gold credit is
// a vault stack with no acquisition cost, so IncomingCost is left 0 (no blend).
// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/World/LocalItemWorld.cs#AddStackItemToDiff — change both sides
func AddStackItemToDiff(s genv.ISession, item *genv.FStackItem, amount int, diff *genv.FItemDiff) {
	if amount < 0 {
		panic("negative amount to add")
	}
	if amount == 0 {
		return
	}

	IncItemGroupToDiff(s, &genv.FItem{
		Row:    item.GetRow(),
		Amount: amount,
		Lv:     item.GetLv(),
	}, diff)
}

func LvItemToDiff(item *genv.IItem, lv int, diff *genv.FItemDiff) {
	stackItem := (*item).ToStackItem()
	if stackItem != nil {
		LvStackItemToDiff(stackItem, lv, diff)
		return
	}

	uniqueItem := (*item).ToUniqueItem()
	if uniqueItem != nil {
		LvUniqueItemToDiff(uniqueItem, lv, diff)
	}
}

func LvStackItemToDiff(item *genv.FStackItem, lv int, diff *genv.FItemDiff) {
	if lv < 0 {
		panic("Lv is less than zero.")
	}

	itemNo := item.GetRow().No

	for _, action := range diff.Actions {
		if action.No() != itemNo {
			continue
		}
		if action.Type() != genv.ItemActionTypeLvStack {
			continue
		}

		ia := action.(*genv.FItemActionLvStack)
		ia.Lv = lv
		return
	}

	action := genv.NewItemActionLvStack(item, lv)
	diff.Actions = append(diff.Actions, action)
	diff.OkCount++
}

func LvUniqueItemToDiff(item *genv.FUniqueItem, lv int, diff *genv.FItemDiff) {
	if lv < 0 {
		panic("Lv is less than zero.")
	}

	itemNo := item.GetRow().No

	for _, action := range diff.Actions {
		if action.No() != itemNo {
			continue
		}
		if action.Type() != genv.ItemActionTypeLvUnique {
			continue
		}

		ia := action.(*genv.FItemActionLvUnique)
		if ia.Id == item.Id {
			diff.BadUniqueItems = container.AddUniqueToSlice(diff.BadUniqueItems, itemNo)
			return
		}
	}

	action := genv.NewItemActionLvUnique(item, lv)
	diff.Actions = append(diff.Actions, action)
	diff.OkCount++
}

func OptUniqueItemToDiff(item *genv.FUniqueItem, optObj any, diff *genv.FItemDiff) {
	itemNo := item.GetRow().No

	for _, action := range diff.Actions {
		if action.No() != itemNo {
			continue
		}
		if action.Type() != genv.ItemActionTypeOptUnique {
			continue
		}

		ia := action.(*genv.FItemActionOptUnique)
		if ia.Id == item.Id {
			diff.BadUniqueItems = container.AddUniqueToSlice(diff.BadUniqueItems, itemNo)
			return
		}
	}

	action := genv.NewItemActionOptUnique(item, optObj)
	action.OptStr = mustMarshalUniqueItemOpt(optObj)
	diff.Actions = append(diff.Actions, action)
	diff.OkCount++
}

func ApplyToInventory(s genv.ISession, diff *genv.FItemDiff) {
	if genv.IsEmptyItemDiff(diff) {
		return
	}

	if diff.State != genv.ItemDiffStateSaved {
		genv.LogInvalidItemDiffState(diff, s.UserId())
		return
	}

	diff.State = genv.ItemDiffStateApplied

	userId := s.UserId()

	listener := gNewApplyListenerFn(s, diff)

	broadcastItems := make(map[cms.FItemNo]int)

	for _, action := range diff.Actions {
		if action.Err() != nil {
			continue
		}

		switch action.Type() {
		case genv.ItemActionTypeIncStack:
			// Facility/crew are stack-typed but live in Store().Facility / Store().Crew,
			// NOT the inven. Route them to dedicated apply funcs; applyItemActionIncStack
			// stays inven-only (no facility/crew branch inside it). broadcastItems stays
			// under the default item path only.
			ia := action.(*genv.FItemActionIncStack)
			switch {
			case cms.IsFacilityType(action.Row().ItemType):
				applyFacilityInc(s, ia)
			case cms.IsCrewType(action.Row().ItemType):
				applyCrewInc(s, ia)
			default:
				applyItemActionIncStack(s, ia)
				if action.Row().Broadcasting {
					broadcastItems[action.Row().No] += ia.Amount
				}
			}
		case genv.ItemActionTypeIncUnique:
			applyItemActionIncUnique(s, action.(*genv.FItemActionIncUnique))
			if action.Row().Broadcasting {
				broadcastItems[action.Row().No] += 1
			}
		case genv.ItemActionTypeDecStack:
			// Facility/crew DecStack: route to dedicated remove funcs (inven-only mutator
			// stays unchanged). Stage 1 has NO live producer of a facility/crew DecStack
			// (cheat rejects facility/crew Dec), so these are correct-by-construction.
			ia := action.(*genv.FItemActionDecStack)
			switch {
			case cms.IsFacilityType(action.Row().ItemType):
				applyFacilityDec(s, ia)
			case cms.IsCrewType(action.Row().ItemType):
				applyCrewDec(s, ia)
			default:
				applyItemActionDecStack(s, ia)
			}
		case genv.ItemActionTypeDecUnique:
			applyItemActionDecUnique(s, action.(*genv.FItemActionDecUnique))
		case genv.ItemActionTypeLvStack:
			applyItemActionLvStack(s, action.(*genv.FItemActionLvStack))
		case genv.ItemActionTypeLvUnique:
			applyItemActionLvUnique(s, action.(*genv.FItemActionLvUnique))
		case genv.ItemActionTypeOptUnique:
			applyItemActionOptUnique(s, action.(*genv.FItemActionOptUnique))
		default:
			panic("invalid item action type")
		}

		if err := listener.OnAction(action); err != nil {
			// currently just log it
			zapper.Error("Failed to propagate item diff action",
				"AccountId", s.NumAccountId(), "UserId", s.NumUserId(),
				"ItemNo", action.No(), "Action", action.Type().String())
		}
	}

	if err := listener.OnComplete(); err != nil {
		zapper.Error("Failed to propagate tem diff",
			"AccountId", s.NumAccountId(), "UserId", int(userId))
	}

	for itemNo, amount := range broadcastItems {
		notifier.SendItemBroadcasting(s.Store().User.Name, itemNo, amount, s.ServerId())
	}

}

// can be called on only stackable items
func CountByNo(inven *genv.FInven, itemNo cms.FItemNo) int {
	item, ok := inven.MapByItemNo[itemNo]
	if !ok {
		return 0
	}

	return item.GetAmount()
}

// call this function only when you are sure that the item is stackable
func GetStackable(inven *genv.FInven, itemNo cms.FItemNo) *genv.FStackItem {
	item, ok := inven.MapByItemNo[itemNo]
	if !ok {
		return nil
	}

	return item.ToStackItem()
}

// MeetsUserLevel reports whether the user's level meets `required`. User level derives
// from cumulative Exp = the Exp vault item's total amount (cms.ExpItemNo, resolved by
// ItemType==Exp at CMS load) through cms.UserLevelFromExp. When no Exp item is defined
// (ItemNoInvalid) there is no Exp to gate on and every requirement passes — the shared
// skip rule of the user-level gates (tile expansion UserLevelLimit, storage UnlockLevel).
func MeetsUserLevel(inven *genv.FInven, required int32) bool {
	if cms.ExpItemNo.IsInvalid() {
		return true
	}
	totalExp := int64(0)
	if expGroup, ok := inven.MapByItemNo[cms.ExpItemNo]; ok {
		totalExp = int64(expGroup.GetAmount())
	}
	return cms.UserLevelFromExp(totalExp) >= required
}

func FindItemByNo(items []co.FItem, no cms.FItemNo) *co.FItem {
	for i := 0; i < len(items); i++ {
		if items[i].No == no {
			return &items[i]
		}
	}
	return nil
}

func prepareItemActionInc(s genv.ISession, src *genv.FItem, diff *genv.FItemDiff) []fItemActionInc {
	// FS1: 랜덤 박스(UnboxRandomItem) 분기 미구현 — 단일 아이템 경로만 동작.
	conv := convertItemWhenPrepareItemActionInc(s, src)
	return []fItemActionInc{prepareItemActionIncSingle(conv, diff)}
}

func convertItemWhenPrepareItemActionInc(s genv.ISession, src *genv.FItem) *genv.FItem {
	// FS1: collection 변환 미구현 — 원본 그대로 반환.
	return src
}

func prepareItemActionIncSingle(src *genv.FItem, diff *genv.FItemDiff) fItemActionInc {
	isUnique := cms.IsUniqueType(src.Row.ItemType)

	if isUnique && src.Opt == nil {
		// AddUniqueToSlice returns a (possibly reallocated) slice — the return value
		// MUST be stored back, otherwise the No is dropped and a malformed unique
		// grant (Opt==nil) silently passes validation while the action is discarded
		// (an invisible partial reward).
		diff.BadUniqueItems = container.AddUniqueToSlice(diff.BadUniqueItems, src.Row.No)
		return fItemActionInc{nil, false}
	}

	for _, action := range diff.Actions {
		if action.No() != src.Row.No {
			continue
		}
		if action.Type() == genv.ItemActionTypeIncStack {
			ia := action.(*genv.FItemActionIncStack)
			ia.Amount += int(src.Amount)
			// Cap re-check on a fold into an already-FINALIZED action: finalize validated
			// the per-item MaxAmount against the PRE-fold amount, and its Id re-entrancy
			// guard skips a re-run — so a multi-source grant coalescing the same itemNo
			// (e.g. two facilities producing the same product in one getAllProducedItems
			// batch) could otherwise push past the cap with nothing recorded. Re-validate
			// the folded total exactly as finalize does; on overflow the action dies and
			// OverflowItems records it, so the caller's ValidateDiff / OverflowItems
			// backstop rejects the request instead of silently exceeding the cap.
			if ia.Id != cms.ItemIdInvalid && ia.Err() == nil {
				totalOwned := 0
				if ia.AppliedGroup() != nil {
					totalOwned = ia.AppliedGroup().GetAmount()
				}
				if err := cms.CanIncItemAmount(totalOwned, ia.GetAmount(), cms.GetItemMaxAmount(ia.Row())); err != nil {
					ia.Raise(err)
					diff.OverflowItems = container.AddUniqueToSlice(diff.OverflowItems, ia.No())
				}
			}
			return fItemActionInc{action, false}
		}
		if action.Type() == genv.ItemActionTypeIncUnique {
			ia := action.(*genv.FItemActionIncUnique)
			ia.Entries = append(ia.Entries, &genv.FIncUniqueItemEntry{
				Lv:     int(src.Lv),
				OptObj: src.Opt,
			})
			return fItemActionInc{action, false}
		}
	}

	var action genv.IItemAction
	if isUnique {
		action = genv.NewItemActionIncUnique(src.Row, src.Lv, src.Opt)
	} else {
		stackAction := genv.NewItemActionIncStack(src.Row, src.Lv, src.Amount)
		// Carry the grant's acquisition cost onto the action so the blend at
		// finalizeItemActionInc can read it. 0 for all normal grants; only unload
		// passes a nonzero cargo AverageCost. (Same-itemNo coalescing above keeps the
		// first action's IncomingCost — our unload flows never coalesce mixed costs:
		// unloadCargo is a single grant and unloadAllCargo grants one distinct itemNo
		// per cargo slot.)
		stackAction.IncomingCost = src.IncomingCost
		// Carry the CHOSEN facility no for a facility grant (facility/buy sets it from
		// the player's pick). 0 for mail/cheat (they fall back to row.FacilityNo[0]).
		// Same-itemNo coalescing above keeps the FIRST action's FacilityNo — acceptable
		// because the multi-facility chooser is only buy, which grants Amount=1.
		stackAction.FacilityNo = src.FacilityNo
		action = stackAction
	}
	diff.Actions = append(diff.Actions, action)
	return fItemActionInc{action, true}
}

func finalizeItemActionInc(s genv.ISession, action genv.IItemAction, diff *genv.FItemDiff) bool {
	row := action.Row()

	// Facility/crew grants live in Store().Facility / Store().Crew, NOT the inven
	// MapByItemNo. Handle them SEPARATELY from the default/vault stack path: their
	// owned-count (the cap base) comes from the facility/crew store, they never bind
	// an inven AppliedGroup, and facility mints per-instance facility_ids here (the
	// SINGLE id source consumed identically by saveFacilitiesBatch + applyFacilityInc).
	if cms.IsFacilityType(row.ItemType) || cms.IsCrewType(row.ItemType) {
		return finalizeFacilityOrCrewActionInc(s, action.(*genv.FItemActionIncStack), diff)
	}

	inven := s.Store().Inven
	totalOwned := 0

	if action.AppliedGroup() == nil {
		action.SetApplied(inven.MapByItemNo[action.No()])
		if action.AppliedGroup() != nil {
			totalOwned = action.AppliedGroup().GetAmount()
		}
	} else {
		totalOwned = action.AppliedGroup().GetAmount()
	}

	switch action.Type() {
	case genv.ItemActionTypeIncStack:
		ia := action.(*genv.FItemActionIncStack)
		// in case of calling finailize multiple times
		if ia.Id != cms.ItemIdInvalid {
			break
		}

		// allow to create item of 0 amount
		if ia.AppliedGroup() != nil || ia.GetAmount() != 0 {
			err := cms.CanIncItemAmount(totalOwned, ia.GetAmount(), cms.GetItemMaxAmount(action.Row()))
			if err != nil {
				action.Raise(err)
				diff.OverflowItems = container.AddUniqueToSlice(diff.OverflowItems, action.No())
				return false
			}
		}

		if ia.AppliedGroup() != nil {
			ia.Id = ia.AppliedGroup().ToStackItem().Id
			ia.Lv = ia.AppliedGroup().ToStackItem().Lv
		} else {
			ia.Id = GenId()
			// FS1: StartLv 미구현, 기본값 0 사용
		}

		// average_cost weighted-average blend — the SINGLE compute site, run ONCE here.
		// The re-entrancy guard above (ia.Id != cms.ItemIdInvalid → break) ensures a
		// re-invoked finalize never recomputes; saveItemsBatch and applyItemActionIncStack
		// only COPY ia.BlendedAverageCost. oldAmount = totalOwned (pre-grant owned amount),
		// oldCost = existing stack AverageCost (0 for a brand-new stack), addAmount = grant
		// amount, incomingCost = 0 for every normal grant and the cargo slot cost for unload.
		{
			oldCost := int32(0)
			if ia.AppliedGroup() != nil {
				oldCost = ia.AppliedGroup().ToStackItem().AverageCost
			}
			addAmount := ia.GetAmount()
			incomingCost := ia.IncomingCost
			switch {
			case oldCost == 0 && incomingCost == 0:
				// cost-0 short-circuit: every normal game grant (incomingCost defaults 0)
				// onto an empty/cost-0 stack stays 0 — skip the arithmetic entirely.
				ia.BlendedAverageCost = 0
			case totalOwned+addAmount == 0:
				// div-by-zero guard (degenerate 0-amount grant onto an empty stack).
				ia.BlendedAverageCost = 0
			default:
				// int64 intermediates, truncating division — bit-identical to mergeCargo (buy.go:229).
				blended := (int64(totalOwned)*int64(oldCost) + int64(addAmount)*int64(incomingCost)) /
					int64(totalOwned+addAmount)
				ia.BlendedAverageCost = int32(blended)
			}
		}
	case genv.ItemActionTypeIncUnique:
		ia := action.(*genv.FItemActionIncUnique)
		err := cms.CanIncItemAmount(totalOwned, ia.GetAmount(), cms.GetItemMaxAmount(action.Row()))
		if err != nil {
			action.Raise(err)
			diff.OverflowItems = container.AddUniqueToSlice(diff.OverflowItems, action.No())
			return false
		}
		for _, entry := range ia.Entries {
			entry.Id = GenId()
			// FS1: StartLv 미구현, 기본값 0 사용
		}
		finalizeUniqueItemOpt(ia, diff.Rng)
	default:
		panic("invalid action type")
	}

	return true
}

// finalizeFacilityOrCrewActionInc finalizes an ItemType=Facility / ItemType=Crew
// IncStack action. Facility/crew are stack-typed items (outside the unique range)
// that prepareItemActionIncSingle builds as IncStack, but they do NOT live in the
// inven MapByItemNo — they live in Store().Facility / Store().Crew. So unlike the
// default-stack path they bind NO inven AppliedGroup, read their owned-count (the
// cap base) from the facility/crew store, and compute no average_cost blend (they
// never hit the items table). Facility mints its per-instance facility_ids HERE —
// the single id source consumed identically by saveFacilitiesBatch (DB) and
// applyFacilityInc (memory) so DB row / memory store / response all agree.
func finalizeFacilityOrCrewActionInc(s genv.ISession, ia *genv.FItemActionIncStack, diff *genv.FItemDiff) bool {
	row := ia.Row()
	store := s.Store()

	// owned-count for the cap. nil-guard the store: finalizeItemActionInc is a SHARED
	// primitive also reachable from paths where Facility/Crew is not loaded yet (e.g.
	// account creation runs giveDefaultItems BEFORE giveDefaultFacilities — see the
	// storage-loadedness guard at ValidateOptionalDiff). nil store ⇒ owned 0.
	owned := 0
	if cms.IsFacilityType(row.ItemType) {
		if store.Facility != nil {
			// facility owned-count is keyed by the CHOSEN facility no (the cap is
			// per-facility-no, e.g. a MaxAmount=1 storage can be owned once).
			facilityNo := ia.FacilityNo
			if facilityNo == 0 {
				// Empty FacilityNo slice ⇒ leave owned 0; the warn-and-skip on the
				// missing mapping happens downstream (saveFacilitiesBatch). G-12.
				if len(row.FacilityNo) > 0 {
					facilityNo = row.FacilityNo[0]
				}
			}
			owned = len(store.Facility.MapByFacilityNo[facilityNo])
		}
	} else { // crew
		if store.Crew != nil {
			if len(row.CrewNo) > 0 && store.Crew.Map[row.CrewNo[0]] != nil {
				owned = 1
			}
		}
	}

	// Cap check, mirroring the IncStack overflow path. Skip for a degenerate 0-amount
	// grant (G-9): mint 0 ids, no overflow, no panic — a no-op, NOT an error.
	if ia.Amount != 0 {
		if err := cms.CanIncItemAmount(owned, ia.Amount, cms.GetItemMaxAmount(row)); err != nil {
			ia.Raise(err)
			diff.OverflowItems = container.AddUniqueToSlice(diff.OverflowItems, ia.No())
			return false
		}
	}

	// Crew has no per-instance id (keyed by crew_no); nothing to mint. Facility mints
	// one facility_id per unit.
	if cms.IsCrewType(row.ItemType) {
		return true
	}

	// Re-entrancy guard, DISTINCT from the default-stack item-Id guard (facility actions
	// never mint ia.Id). A re-invoked finalize must not mint a second batch of ids.
	if len(ia.FacilityIds) == ia.Amount {
		return true
	}

	// Resolve the chosen facility no once and record it on the action so
	// saveFacilitiesBatch/applyFacilityInc do not re-derive it.
	if ia.FacilityNo == 0 && len(row.FacilityNo) > 0 {
		ia.FacilityNo = row.FacilityNo[0]
	}

	// Mint one facility_id per unit — but ONLY when the facility no resolved. Two
	// no-mint cases, both deliberately leaving FacilityIds empty:
	//   - Amount==0 (G-9): a degenerate 0-amount grant — a no-op, not an error.
	//   - FacilityNo==0 (G-12): the item has an empty row.FacilityNo mapping (CMS data
	//     error). Gating the loop here avoids minting placeholder ids that nothing would
	//     ever consume (applyFacilityInc / saveFacilitiesBatch both warn-and-skip an
	//     unresolved no), so a misconfigured item wastes no facility_ids.
	if ia.FacilityNo != 0 {
		for i := 0; i < ia.Amount; i++ {
			ia.FacilityIds = append(ia.FacilityIds, wfacility.GenId())
		}
	}

	return true
}

func applyItemActionIncUnique(s genv.ISession, action *genv.FItemActionIncUnique) {
	inven := s.Store().Inven

	var ug *genv.FUniqueItemGroup

	if action.AppliedGroup() == nil {
		ug = &genv.FUniqueItemGroup{
			Row:   action.Row(),
			Items: make(map[cms.FItemId]*genv.FUniqueItem),
		}

		action.SetApplied(ug)
		inven.MapByItemNo[ug.Row.No] = ug
	} else {
		ug = action.AppliedGroup().ToUniqueGroup()
	}

	createUniqueItemByAction(s, inven, action, ug)
}

func applyItemActionDecUnique(s genv.ISession, action *genv.FItemActionDecUnique) {
	if action.AppliedGroup() == nil {
		panic(fmt.Sprintf("account id %d: applied group is nil to decrease unique item", s.AccountId()))
	}

	inven := s.Store().Inven

	ug := action.AppliedGroup().ToUniqueGroup()
	for _, entry := range action.Entries {
		entry.Applied = ug.Items[entry.Id]

		prevAmount := ug.GetAmount()

		var prevOpt string
		var prevLv int
		if oldItem := ug.Items[entry.Id]; oldItem != nil {
			prevOpt = oldItem.Opt
			prevLv = oldItem.Lv
		}

		delete(ug.Items, entry.Id)
		delete(inven.MapByItemId, entry.Id)

		if s.CanLogItemDiff() {
			zapper.Info(
				"ItemDiff",
				"Path", s.UrlPath(),
				"AccountId", s.NumAccountId(),
				"UserId", s.NumUserId(),
				"Action", action.Type().String(),
				"ItemNo", int(action.Row().No),
				"ItemId", entry.Id,
				"PrevAmount", prevAmount,
				"NewAmount", ug.GetAmount(),
				"Amount", 1,
				"PrevLv", prevLv,
				"PrevOpt", prevOpt,
			)
		}
	}
}

func createUniqueItemByAction(s genv.ISession, inven *genv.FInven,
	action *genv.FItemActionIncUnique, ug *genv.FUniqueItemGroup) {

	for _, entry := range action.Entries {
		entry.Applied = &genv.FUniqueItem{
			Id:     entry.Id,
			Lv:     entry.Lv,
			Opt:    entry.OptStr,
			OptObj: entry.OptObj,
			Group:  ug,
		}
		prevAmount := ug.GetAmount()
		ug.Items[entry.Id] = entry.Applied
		inven.MapByItemId[entry.Id] = entry.Applied

		if s.CanLogItemDiff() {
			zapper.Info(
				"ItemDiff",
				"Path", s.UrlPath(),
				"AccountId", s.NumAccountId(),
				"UserId", s.NumUserId(),
				"Action", action.Type().String(),
				"ItemNo", int(action.Row().No),
				"ItemId", entry.Id,
				"PrevAmount", prevAmount,
				"NewAmount", ug.GetAmount(),
				"Amount", 1,
				"NewLv", entry.Lv,
				"NewOpt", entry.OptStr,
			)
		}
	}
}

func applyItemActionIncStack(s genv.ISession, action *genv.FItemActionIncStack) {
	var sg *genv.FStackItem
	var prevAmount int

	if action.AppliedGroup() == nil {
		inven := s.Store().Inven

		sg = &genv.FStackItem{
			Id:     action.Id,
			Row:    action.Row(),
			Amount: action.Amount,
			Lv:     action.Lv,
			// Copy the blend computed in finalizeItemActionInc (no recompute).
			AverageCost: action.BlendedAverageCost,
		}

		prevAmount = 0

		action.SetApplied(sg)
		inven.MapByItemNo[sg.Row.No] = sg
		inven.MapByItemId[sg.Id] = sg

		// FS1: 장비/스킬/동료 타입 보조 맵 할당 미구현.
	} else {
		sg = action.AppliedGroup().ToStackItem()
		prevAmount = sg.GetAmount()
		sg.ApplyInc(action.Amount)
		// Copy the blend computed in finalizeItemActionInc (no recompute).
		sg.AverageCost = action.BlendedAverageCost
	}

	if s.CanLogItemDiff() {
		zapper.Info(
			"ItemDiff",
			"Path", s.UrlPath(),
			"AccountId", s.NumAccountId(),
			"UserId", s.NumUserId(),
			"Action", action.Type().String(),
			"ItemNo", int(action.Row().No),
			"ItemId", sg.GetId(),
			"PrevAmount", prevAmount,
			"NewAmount", sg.GetAmount(),
			"Amount", action.Amount,
		)
	}
}

// applyFacilityInc adds the facility instances minted in finalizeItemActionInc into
// Store().Facility (NEVER Store().Inven). The facility_ids are the SAME ids
// saveFacilitiesBatch persisted (single id source — DB row, memory store, response
// all agree). Each row starts State=Inventory with its CMS InitialOpt routed through
// SetOpt so the storageLevel cache is populated (a storage facility starts level 1).
// The created items are recorded on the action for FacilitiesFromDiff.
func applyFacilityInc(s genv.ISession, action *genv.FItemActionIncStack) {
	// Chosen facility no; fall back to row.FacilityNo[0] (mail/cheat leave it unset).
	// G-12: an empty FacilityNo slice leaves facilityNo 0 and FacilityIds empty (the
	// finalize warn-and-skip already produced no ids), so the loop below is a no-op.
	facilityNo := action.FacilityNo
	if facilityNo == 0 {
		if len(action.Row().FacilityNo) == 0 {
			return
		}
		facilityNo = action.Row().FacilityNo[0]
	}

	facilityRow := cms.Facility[facilityNo]

	// Nil-guard (G2/G3): Store().Facility is nil during new-user giveDefaultItems
	// (the status sweep that lazy-loads it has not run yet at signup). Lazy-init so a
	// default/cheat/mail/buy facility grant lands in the store rather than nil-derefing
	// — mirrors the lazy-init the apply path already relies on for Inven.
	if s.Store().Facility == nil {
		s.Store().Facility = genv.NewFacility()
	}

	for _, id := range action.FacilityIds {
		// Placement the grant is born with: Inventory/origin for every grant site EXCEPT
		// facility/buy with State=Placed, which sets PlaceState/PlacePosX/PlacePosY/
		// PlaceDirection on the action so the row is created already Placed at (x,y,dir) in
		// the same buy tx (B2 — no separate facility/move). The zero value = Inventory/0/0/0
		// keeps every other grant unchanged.
		f := &genv.FFacilityItem{
			Id:        id,
			No:        facilityNo,
			State:     action.PlaceState,
			PosX:      action.PlacePosX,
			PosY:      action.PlacePosY,
			Direction: action.PlaceDirection,
		}
		// SetOpt (not direct field assignment) so the derived storageLevel cache is
		// populated — a storage facility granted via cheat/mail/buy must start usable
		// (capacity > 0), not at level 0.
		f.SetOpt(wfacility.InitialOpt(facilityRow))
		s.Store().Facility.Add(f)
		action.AppliedFacilities = append(action.AppliedFacilities, f)

		if s.CanLogItemDiff() {
			zapper.Info(
				"ItemDiff",
				"Path", s.UrlPath(),
				"AccountId", s.NumAccountId(),
				"UserId", s.NumUserId(),
				"Action", action.Type().String(),
				"ItemNo", int(action.Row().No),
				"FacilityId", int64(id),
				"FacilityNo", int(facilityNo),
			)
		}
	}
}

// applyCrewInc adds the granted crew into Store().Crew (NEVER Store().Inven), keyed
// by crew_no (crew has no per-instance id). The created item is recorded on the action
// for CrewsFromDiff. An empty CrewNo slice is a warn-and-skip (no panic, G-12 analogue).
func applyCrewInc(s genv.ISession, action *genv.FItemActionIncStack) {
	if len(action.Row().CrewNo) == 0 {
		zapper.Warn("Crew item has no CrewNo mapping",
			"AccountId", s.NumAccountId(), "UserId", s.NumUserId(), "ItemNo", action.Row().No)
		return
	}
	crewNo := action.Row().CrewNo[0]

	// Nil-guard (G2/G3): Store().Crew is nil during new-user giveDefaultItems (the crew
	// status sweep has not run yet at signup). Lazy-init so a default/cheat/mail crew
	// grant lands in the store rather than nil-derefing — mirrors applyFacilityInc.
	if s.Store().Crew == nil {
		s.Store().Crew = genv.NewCrew()
	}

	c := &genv.FCrewItem{No: crewNo}
	s.Store().Crew.Add(c)
	action.AppliedCrews = append(action.AppliedCrews, c)

	if s.CanLogItemDiff() {
		zapper.Info(
			"ItemDiff",
			"Path", s.UrlPath(),
			"AccountId", s.NumAccountId(),
			"UserId", s.NumUserId(),
			"Action", action.Type().String(),
			"ItemNo", int(action.Row().No),
			"CrewNo", int(crewNo),
		)
	}
}

// applyFacilityDec / applyCrewDec are the facility/crew removal apply funcs.
//
// IMPORTANT: NO Stage-1 caller produces a facility/crew DecStack action — the cheat
// handler rejects facility/crew Dec, and no other path builds one. They are implemented
// correct-by-construction (remove the resolvable instance from the store) so the apply
// switch is total, but they are NOT exercised by any live Stage-1 flow. They must never
// panic. A facility_id-keyed / crew_no-keyed Dec pipeline is a deliberate follow-up.
func applyFacilityDec(s genv.ISession, action *genv.FItemActionDecStack) {
	if s.Store().Facility == nil {
		return
	}
	// action.Id is the facility_id to remove (set by NewItemActionDecStack from the
	// resolved stack item's id when such a producer exists).
	s.Store().Facility.Remove(cms.FFacilityId(action.Id))
}

func applyCrewDec(s genv.ISession, action *genv.FItemActionDecStack) {
	if s.Store().Crew == nil {
		return
	}
	if len(action.Row().CrewNo) == 0 {
		return
	}
	s.Store().Crew.Remove(action.Row().CrewNo[0])
}

func applyItemActionDecStack(s genv.ISession, action *genv.FItemActionDecStack) {
	if action.AppliedGroup() == nil {
		panic(fmt.Sprintf("account id %d: applied group is nil to decrease stack item", s.AccountId()))
	}

	sg := action.AppliedGroup().ToStackItem()
	prevAmount := sg.GetAmount()
	sg.ApplyDec(action.Amount)

	if s.CanLogItemDiff() {
		zapper.Info(
			"ItemDiff",
			"Path", s.UrlPath(),
			"AccountId", s.NumAccountId(),
			"UserId", s.NumUserId(),
			"Action", action.Type().String(),
			"ItemNo", int(action.Row().No),
			"ItemId", sg.GetId(),
			"PrevAmount", prevAmount,
			"NewAmount", sg.GetAmount(),
			"Amount", action.Amount,
		)
	}
}

func applyItemActionLvStack(s genv.ISession, action *genv.FItemActionLvStack) {
	if action.AppliedGroup() == nil {
		panic(fmt.Sprintf("account id %d: applied group is nil to set level to stack item", s.AccountId()))
	}

	sg := action.AppliedGroup().ToStackItem()
	prevLv := sg.GetLv()
	sg.SetLv(action.Lv)

	if s.CanLogItemDiff() {
		zapper.Info(
			"ItemDiff",
			"Path", s.UrlPath(),
			"AccountId", s.NumAccountId(),
			"UserId", s.NumUserId(),
			"Action", action.Type().String(),
			"ItemNo", int(action.Row().No),
			"ItemId", sg.GetId(),
			"CurAmount", sg.GetAmount(),
			"PrevLv", prevLv,
			"NewLv", sg.GetLv(),
		)
	}
}

func applyItemActionLvUnique(s genv.ISession, action *genv.FItemActionLvUnique) {
	if action.AppliedGroup() == nil {
		panic(fmt.Sprintf("account id %d: applied group is nil to set level to unique item", s.AccountId()))
	}

	ug := action.AppliedGroup().ToUniqueGroup()
	action.Applied = ug.Items[action.Id]
	prevLv := action.Applied.GetLv()
	action.Applied.SetLv(action.Lv)

	if s.CanLogItemDiff() {
		zapper.Info(
			"ItemDiff",
			"Path", s.UrlPath(),
			"AccountId", s.NumAccountId(),
			"UserId", s.NumUserId(),
			"Action", action.Type().String(),
			"ItemNo", int(action.Row().No),
			"ItemId", action.Applied.GetId(),
			"CurAmount", ug.GetAmount(),
			"PrevLv", prevLv,
			"NewLv", action.Applied.GetLv(),
		)
	}
}

func applyItemActionOptUnique(s genv.ISession, action *genv.FItemActionOptUnique) {
	if action.AppliedGroup() == nil {
		panic(fmt.Sprintf("account id %d: applied group is nil to set level to unique item", s.AccountId()))
	}

	ug := action.AppliedGroup().ToUniqueGroup()
	action.Applied = ug.Items[action.Id]
	prevOpt := action.Applied.GetOpt()
	action.Applied.Opt = action.OptStr
	action.Applied.OptObj = action.OptObj

	if s.CanLogItemDiff() {
		zapper.Info(
			"ItemDiff",
			"Path", s.UrlPath(),
			"AccountId", s.NumAccountId(),
			"UserId", s.NumUserId(),
			"Action", action.Type().String(),
			"ItemNo", int(action.Row().No),
			"ItemId", action.Applied.GetId(),
			"CurAmount", ug.GetAmount(),
			"PrevOpt", prevOpt,
			"NewOpt", action.Applied.Opt,
		)
	}
}

func containsProtoItem(items []co.FItem, id cms.FItemId) bool {
	for i := range items {
		if items[i].Id == id {
			return true
		}
	}
	return false
}

// FacilitiesFromDiff collects the facility instances created by facility-type IncStack
// actions in the diff (the AppliedFacilities recorded by applyFacilityInc). It is the
// response-side extractor: cheat/mail/buy build their co.FFacility response from this,
// so DB row, memory store, and response all reference the SAME minted facility_ids.
// Returns nil when the diff granted no facility. Errored actions are skipped.
func FacilitiesFromDiff(diff *genv.FItemDiff) []*genv.FFacilityItem {
	if genv.IsEmptyItemDiff(diff) {
		return nil
	}
	var result []*genv.FFacilityItem
	for _, action := range diff.Actions {
		if action.Err() != nil {
			continue
		}
		if action.Type() != genv.ItemActionTypeIncStack {
			continue
		}
		if !cms.IsFacilityType(action.Row().ItemType) {
			continue
		}
		ia := action.(*genv.FItemActionIncStack)
		result = append(result, ia.AppliedFacilities...)
	}
	return result
}

// SetFacilityPlacement stamps the placement a facility-grant action is BORN with onto the
// facility-type IncStack action in the diff, so the shared grant pipeline (saveFacilitiesBatch
// DB row + applyFacilityInc memory store) creates the row already Placed at (x,y,dir) instead
// of the default Inventory/origin. Used ONLY by facility/buy when State==Placed (B2: buy
// INSERTs a Placed row in the buy tx — no separate facility/move). Must be called AFTER
// IncItemGroupToDiff (which creates the action) and BEFORE the DB save + apply read it. A
// State=Inventory buy never calls this, so the action keeps its zero placement and the row is
// born in the inventory exactly as before. Placement validity is NOT checked here (posture 3a
// — client-side pre-check); the caller validates only the State/Direction RANGE.
//
// PRECONDITION: the diff must contain EXACTLY ONE facility IncStack action (facility/buy grants a
// single facility with Amount=1). The loop below stamps the SAME placement onto every facility
// IncStack action it finds, so folding two different facilities into one diff and calling this
// once would collapse them all to the same (x,y,dir). Do not reuse this for a multi-facility diff.
func SetFacilityPlacement(
	diff *genv.FItemDiff, state cms.EFacilityState, posX, posY, direction int32) {
	if genv.IsEmptyItemDiff(diff) {
		return
	}
	for _, action := range diff.Actions {
		if action.Err() != nil {
			continue
		}
		if action.Type() != genv.ItemActionTypeIncStack {
			continue
		}
		if !cms.IsFacilityType(action.Row().ItemType) {
			continue
		}
		ia := action.(*genv.FItemActionIncStack)
		ia.PlaceState = state
		ia.PlacePosX = posX
		ia.PlacePosY = posY
		ia.PlaceDirection = direction
	}
}

// CrewsFromDiff collects the crew instances created by crew-type IncStack actions in the
// diff (the AppliedCrews recorded by applyCrewInc). Analogous to FacilitiesFromDiff.
// Returns nil when the diff granted no crew. Errored actions are skipped.
func CrewsFromDiff(diff *genv.FItemDiff) []*genv.FCrewItem {
	if genv.IsEmptyItemDiff(diff) {
		return nil
	}
	var result []*genv.FCrewItem
	for _, action := range diff.Actions {
		if action.Err() != nil {
			continue
		}
		if action.Type() != genv.ItemActionTypeIncStack {
			continue
		}
		if !cms.IsCrewType(action.Row().ItemType) {
			continue
		}
		ia := action.(*genv.FItemActionIncStack)
		result = append(result, ia.AppliedCrews...)
	}
	return result
}
