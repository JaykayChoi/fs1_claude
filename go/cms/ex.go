package cms

import (
	"fmt"
	"sort"
)

// EnumTextByEnum maps enum string name → display texts slice.
// Built by postLoad(); use instead of iterating EnumTextArr.
var EnumTextByEnum map[string][]string

// ChatCategoryByType maps EChatCategoryType → *FChatCategoryRow.
// Built by postLoad(); use instead of iterating ChatCategoryArr.
// pushd hub.newChannel 가 이 맵으로 chat category row 를 lookup 한다.
var ChatCategoryByType map[EChatCategoryType]*FChatCategoryRow

// MaxChatTextLimit — 모든 ChatCategory 의 TextLimit 중 최대값 (cms 데이터 기반).
// 메시지 본문 길이 검증에서 절대 상한으로 사용 가능.
var MaxChatTextLimit int32

// allowedLineCntPerChatCategory[EChatCategoryType] = int(row.LoadChatAmount).
// pushd /chat/fetch 핸들러가 한 응답에 실을 수 있는 카테고리별 최대 라인 수 제한에 사용.
// 카테고리에 row 가 없으면 해당 인덱스는 0 — fetch 시 그 카테고리 모든 메시지가 drop 됨.
var allowedLineCntPerChatCategory [ChatCategoryTypeMax]int

// 신규 계정의 닉네임 자동 생성 정책 — auth.createNicknameAuto 에서 사용.
// AutoNicknamePrefix 는 모든 자동 닉네임의 고정 접두사이며 본 프로젝트의 게임 컨셉을
// 반영해 "Port" 로 정한다. 접미 부분은 random.GlobalNicknameAuto 로 생성된
// 숫자+영소문자/숫자 혼합 문자열(길이 AutoNicknamePostfixLen) 이 붙는다.
// AutoNicknameMaxTry 는 nicknames.nickname UNIQUE 제약 충돌 시 재시도 횟수 상한.
// (이전 프로젝트 japchae 의 KoPrefix/GlobalPrefix 이원화 정책은 FS1 에서 필요 없어
//  단일 접두사로 단순화.)
const AutoNicknamePrefix = "Port"
const AutoNicknamePostfixLen = 5
const AutoNicknameMaxTry = 20

// fUserLevelThreshold pairs one UserLevel row's cumulative Exp requirement with
// its level number. RequiredTotalExp is widened to int64 here so the lookup never
// truncates a total-Exp value that exceeds int32 range (a high-level account can
// accumulate more Exp than fits in int32).
type fUserLevelThreshold struct {
	requiredTotalExp int64
	level            int32
}

// gUserLevelThresholds holds every UserLevel row's (RequiredTotalExp, level)
// pair sorted ascending by requiredTotalExp. Precomputed once in postLoad so
// UserLevelFromExp can binary-search instead of scanning UserLevelArr per call
// (CmsEx rule — no O(n) raw-array scan at callsites).
var gUserLevelThresholds []fUserLevelThreshold

// fShipyardLevelThreshold mirrors fUserLevelThreshold for the shipyard's own
// (independent) level curve. The shipyard has its own exp/level, driven by the
// ShipyardLevel CMS table (RequiredTotalExp is cumulative, exactly like UserLevel).
type fShipyardLevelThreshold struct {
	requiredTotalExp int64
	level            int32
}

// gShipyardLevelThresholds is the sorted (RequiredTotalExp, level) index for the
// ShipyardLevel table, precomputed once in postLoad so ShipyardLevelFromExp
// binary-searches instead of scanning ShipyardLevelArr per call (CmsEx rule).
var gShipyardLevelThresholds []fShipyardLevelThreshold

// ExpItemNo is the ItemNo of the single Exp (experience) item — the vault item
// whose total amount equals the user's cumulative Exp. Resolved once in postLoad
// by ItemType, since the Exp item is identified by ItemType==Exp rather than a
// fixed CMS const. ItemNoInvalid (0) if no Exp item is defined.
var ExpItemNo FItemNo

// MarketByPortItem maps (PortNo → (ItemNo → *FMarketRow)) — the per-(port,item)
// market-membership index built once from MarketArr in postLoad. The trade seam
// and handlers use it for three things: (1) BUY membership (a goods is buyable at
// a port iff its ItemNo is in that port's inner map), (2) the BuyPricePercent
// modifier (Market.BuyPricePercent is per-ITEM, shared by all of an item's
// goods), and (3) the SELL home-port test (a docked port is the goods' "home" iff
// its ItemNo is in that port's inner map → buyback applies). Built from MarketArr
// (CmsEx rule — never scan MarketArr at a callsite).
var MarketByPortItem map[FPortNo]map[FItemNo]*FMarketRow

// GoodsIndexByNo maps a goods No → its POSITIONAL index in GoodsArr. Phase-1 sell
// pricing reads Port.SellPricePercents[GoodsIndexByNo[goodsNo]] — that slice is a
// dense per-goods matrix row where slot i corresponds to GoodsArr[i]. The
// positional contract (index i ↔ GoodsArr[i]) is asserted by cms_test.testTradeCms
// (SellPricePercents length == goods count or empty). Built once in postLoad.
var GoodsIndexByNo map[FGoodsNo]int

func postLoad() error {
	if err := loadEnumText(); err != nil {
		return err
	}
	if err := loadChatCategoryEx(); err != nil {
		return err
	}
	if err := loadUserLevelThresholds(); err != nil {
		return err
	}
	if err := loadShipyardLevelThresholds(); err != nil {
		return err
	}
	if err := loadExpItemNo(); err != nil {
		return err
	}
	if err := loadDefaultCrewNos(); err != nil {
		return err
	}
	if err := loadTradeEx(); err != nil {
		return err
	}
	return nil
}

// loadTradeEx builds the trade-pricing ex-maps (MarketByPortItem, GoodsIndexByNo)
// once from MarketArr / GoodsArr. Both are derived containers per the CmsEx rule
// (one-time loadXxx over the array; per-call array scans are forbidden).
func loadTradeEx() error {
	MarketByPortItem = make(map[FPortNo]map[FItemNo]*FMarketRow, len(PortArr))
	for _, row := range MarketArr {
		if row == nil {
			continue
		}
		byItem := MarketByPortItem[row.PortNo]
		if byItem == nil {
			byItem = make(map[FItemNo]*FMarketRow)
			MarketByPortItem[row.PortNo] = byItem
		}
		byItem[row.ItemNo] = row
	}

	// Positional index: GoodsArr[i] ↔ slot i in Port.SellPricePercents. We key by
	// goods No (No-1 equals the index only if the data is dense+ordered, which is
	// NOT assumed here — we record the actual array position instead so a sparse or
	// reordered GoodsArr still maps correctly).
	GoodsIndexByNo = make(map[FGoodsNo]int, len(GoodsArr))
	for i, row := range GoodsArr {
		if row == nil {
			continue
		}
		GoodsIndexByNo[row.No] = i
	}
	return nil
}

// DefaultCrewNos lists the DISTINCT crew_nos a fresh account is seeded with — the crew_nos
// across all crew-type default items (giveDefaults routes a crew-type default item into the
// crews table). len(DefaultCrewNos) is therefore the starting owned-crew count, used as the inn
// TUTORIAL gate (owned count == len) instead of a hardcoded literal, so the gate auto-tracks the
// default crew set. Built once at CMS load.
var DefaultCrewNos []FCrewNo

func loadDefaultCrewNos() error {
	seen := map[FCrewNo]bool{}
	DefaultCrewNos = DefaultCrewNos[:0]
	for _, d := range DefaultItemArr {
		if d.ItemNoRow == nil || !IsCrewType(d.ItemNoRow.ItemType) {
			continue
		}
		for _, cn := range d.ItemNoRow.CrewNo {
			if cn == 0 || seen[cn] {
				continue
			}
			seen[cn] = true
			DefaultCrewNos = append(DefaultCrewNos, cn)
		}
	}
	return nil
}

func loadEnumText() error {
	EnumTextByEnum = make(map[string][]string, len(EnumTextArr))
	for _, row := range EnumTextArr {
		EnumTextByEnum[row.Enum] = row.Texts
	}
	return nil
}

func loadChatCategoryEx() error {
	ChatCategoryByType = make(map[EChatCategoryType]*FChatCategoryRow, len(ChatCategoryArr))
	for _, row := range ChatCategoryArr {
		ChatCategoryByType[row.ChatCategoryType] = row
		if row.TextLimit > MaxChatTextLimit {
			MaxChatTextLimit = row.TextLimit
		}
	}

	// allowedLineCntPerChatCategory 채우기. EChatCategoryType enum 인덱스를 그대로 사용 —
	// CmsEx 룰에 따라 O(1) lookup 목적의 배열로 유지.
	for i := 0; i < int(ChatCategoryTypeMax); i++ {
		ct := EChatCategoryType(i)
		if row, ok := ChatCategoryByType[ct]; ok {
			allowedLineCntPerChatCategory[i] = int(row.LoadChatAmount)
		}
	}
	return nil
}

// GetChatCategoryRow returns the FChatCategoryRow for the given category type,
// or nil if no row exists for that type. ChatCategoryByType 맵을 그대로 lookup.
func GetChatCategoryRow(chatCategoryType EChatCategoryType) *FChatCategoryRow {
	return ChatCategoryByType[chatCategoryType]
}

// GetAllowedLineCntPerChatCategory returns the per-category line count limit
// applied by pushd /chat/fetch. EChatCategoryType 값으로 인덱싱.
// Caller 가 원본을 변경해도 안전하도록 배열 복사본 반환 (Go 배열은 값 타입).
func GetAllowedLineCntPerChatCategory() [ChatCategoryTypeMax]int {
	return allowedLineCntPerChatCategory
}

// loadUserLevelThresholds builds gUserLevelThresholds from UserLevelArr, sorted
// ascending by RequiredTotalExp (widened to int64). No assumption is made that a
// row's level No equals its array index — the level is carried alongside each
// threshold so UserLevelFromExp returns the correct level even if the data is
// unsorted or non-contiguous.
func loadUserLevelThresholds() error {
	gUserLevelThresholds = make([]fUserLevelThreshold, 0, len(UserLevelArr))
	for _, row := range UserLevelArr {
		gUserLevelThresholds = append(gUserLevelThresholds, fUserLevelThreshold{
			requiredTotalExp: int64(row.RequiredTotalExp),
			level:            int32(row.No),
		})
	}
	sort.Slice(gUserLevelThresholds, func(i, j int) bool {
		return gUserLevelThresholds[i].requiredTotalExp < gUserLevelThresholds[j].requiredTotalExp
	})
	return nil
}

// loadShipyardLevelThresholds builds gShipyardLevelThresholds from ShipyardLevelArr,
// sorted ascending by RequiredTotalExp — the shipyard-level twin of
// loadUserLevelThresholds. The level No is carried alongside each threshold so the
// lookup is correct even if the data is unsorted or non-contiguous.
func loadShipyardLevelThresholds() error {
	gShipyardLevelThresholds = make([]fShipyardLevelThreshold, 0, len(ShipyardLevelArr))
	for _, row := range ShipyardLevelArr {
		gShipyardLevelThresholds = append(gShipyardLevelThresholds, fShipyardLevelThreshold{
			requiredTotalExp: int64(row.RequiredTotalExp),
			level:            int32(row.No),
		})
	}
	sort.Slice(gShipyardLevelThresholds, func(i, j int) bool {
		return gShipyardLevelThresholds[i].requiredTotalExp < gShipyardLevelThresholds[j].requiredTotalExp
	})
	return nil
}

// loadExpItemNo resolves ExpItemNo by scanning ItemArr once for the item whose
// ItemType is Exp. The Exp item is expected to be unique (a single experience
// currency); finding more than one is a CMS data-integrity error and fails Init
// loudly rather than silently picking an arbitrary one. Finding none leaves
// ExpItemNo at ItemNoInvalid (0) — callers must treat that as "no Exp tracking".
//
// This load-time scan is sanctioned by the CmsEx rule (one-time loadXxx() over
// XxxArr to build a derived value); only per-call array scans are forbidden.
func loadExpItemNo() error {
	ExpItemNo = ItemNoInvalid
	found := false
	for _, row := range ItemArr {
		if row.ItemType != ItemTypeExp {
			continue
		}
		if found {
			return fmt.Errorf("multiple Exp-type items defined (already have %d, also found %d): the Exp item must be unique",
				ExpItemNo, row.No)
		}
		ExpItemNo = row.No
		found = true
	}
	return nil
}

// UserLevelFromExp resolves a user's level from their cumulative total Exp.
// Returns the level of the highest UserLevel row whose RequiredTotalExp does not
// exceed totalExp. Below the first threshold → the first (lowest) level; beyond
// the top threshold → the max (last) level. Returns 0 only when no UserLevel
// rows exist. totalExp is int64 so values above int32 range are not truncated.
//
// O(log n) binary search over the precomputed gUserLevelThresholds — never an
// O(n) scan of UserLevelArr (CmsEx rule).
func UserLevelFromExp(totalExp int64) int32 {
	if len(gUserLevelThresholds) == 0 {
		return 0
	}
	// Find the first threshold strictly greater than totalExp; the level just
	// before it is the user's level. If even the first threshold is greater,
	// the user is below the first level boundary → clamp to the lowest level.
	idx := sort.Search(len(gUserLevelThresholds), func(i int) bool {
		return gUserLevelThresholds[i].requiredTotalExp > totalExp
	})
	if idx == 0 {
		return gUserLevelThresholds[0].level
	}
	return gUserLevelThresholds[idx-1].level
}

// ShipyardLevelFromExp resolves a shipyard's level from its cumulative total exp,
// the shipyard-level twin of UserLevelFromExp. Returns the level of the highest
// ShipyardLevel row whose RequiredTotalExp does not exceed totalExp; below the
// first threshold → the first level; beyond the top → the max level; 0 only when
// no ShipyardLevel rows exist. O(log n) binary search (CmsEx rule).
func ShipyardLevelFromExp(totalExp int64) int32 {
	if len(gShipyardLevelThresholds) == 0 {
		return 0
	}
	idx := sort.Search(len(gShipyardLevelThresholds), func(i int) bool {
		return gShipyardLevelThresholds[i].requiredTotalExp > totalExp
	})
	if idx == 0 {
		return gShipyardLevelThresholds[0].level
	}
	return gShipyardLevelThresholds[idx-1].level
}
