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
	"fs1/proto/co"
	"fs1/serr"
	"slices"

	"github.com/gin-gonic/gin"
)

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

func ConsumeStackItemToDiff(item *genv.FStackItem, amount int, diff *genv.FItemDiff) {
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
// into `diff` — the symmetric INVERSE of ConsumeStackItemToDiff above (which
// debits). It is the single sanctioned stack-credit entry point: trade-sell gold
// proceeds use it, and future refunds / reward grants of a KNOWN stack should reuse
// it rather than hand-building an IncStack action.
//
// Sign convention (shared with ConsumeStackItemToDiff): `amount` is a POSITIVE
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
			applyItemActionIncStack(s, action.(*genv.FItemActionIncStack))
			if action.Row().Broadcasting {
				amount := action.(*genv.FItemActionIncStack).Amount
				broadcastItems[action.Row().No] += amount
			}
		case genv.ItemActionTypeIncUnique:
			applyItemActionIncUnique(s, action.(*genv.FItemActionIncUnique))
			if action.Row().Broadcasting {
				broadcastItems[action.Row().No] += 1
			}
		case genv.ItemActionTypeDecStack:
			applyItemActionDecStack(s, action.(*genv.FItemActionDecStack))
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
		action = stackAction
	}
	diff.Actions = append(diff.Actions, action)
	return fItemActionInc{action, true}
}

func finalizeItemActionInc(s genv.ISession, action genv.IItemAction, diff *genv.FItemDiff) bool {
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
