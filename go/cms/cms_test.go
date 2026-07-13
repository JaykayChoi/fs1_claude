package cms_test

import (
	"fs1/cms"
	"fs1/common/app"
	"fs1/common/zapper"
	"os"
	"testing"
)

var gVeryVerbose bool
var gLocale string

func TestDefault(t *testing.T) {
	gLocale = "ko"
	if err := cms.Init("", gLocale); err == nil {
		zapper.Debug("Loading done")

		t.Run("MainQuest", testMainQuest)
		t.Run("TradeCms", testTradeCms)
		t.Run("ProductionExp", testProductionExp)
		t.Run("InitIdempotent", testInitIdempotent)

	} else {
		t.Fatalf("cms.Init() failed: %v", err)
	}
}

// testMainQuest — MainQuestArr 순번 불변식 (japchae testGuideQuest 포팅).
// `MainQuestArr[0]` 기본값(lazy 메모리 default)과 RefreshMainQuest 의 No+1 진행이
// "1부터 연속 오름차순" 불변식에 의존한다 — CSV 작성 실수를 여기서 잡는다.
func testMainQuest(t *testing.T) {
	if len(cms.MainQuestArr) == 0 {
		t.Fatal("MainQuestArr is empty — main quest requires at least one row")
	}

	for i := 0; i < len(cms.MainQuestArr); i++ {
		row := cms.MainQuestArr[i]

		expectedNo := int32(i + 1)
		actualNo := int32(row.No)
		if actualNo != expectedNo {
			t.Fatalf("MainQuestArr is expected to be in consecutive ascending order starting from 1, but element at index %d has No = %d (expected %d)", i, actualNo, expectedNo)
		}

		// 보상 (ItemNo, Amount) 배열 쌍 길이 일치
		if len(row.RewardItemNos) != len(row.RewardItemAmounts) {
			t.Fatalf("MainQuest %d reward arrays length mismatch: nos %d != amounts %d",
				row.No, len(row.RewardItemNos), len(row.RewardItemAmounts))
		}

		// auto-finish 퀘스트는 보상이 없어야 한다 — questcount 도달 시 보상 없이 바로 다음
		// 퀘스트로 전진(/track/mainquest/complete)하는 퀘스트이기 때문이다.
		if row.IsAutoFinishOnComplete && len(row.RewardItemNos) > 0 {
			t.Fatalf("MainQuest %d: IsAutoFinishOnComplete=true must NOT define a reward (RewardItemNos: %v)",
				row.No, row.RewardItemNos)
		}

		// auto-finish 퀘스트는 QuestCount >= 1 이어야 한다 — 비적립형 완료 판정이
		// GetNonAccumulatingValue(미구현 타입은 0) >= QuestCount 이므로, QuestCount==0 이면
		// 값 0 으로도 즉시 완료되는 오완료(false-completion)가 발생한다.
		if row.IsAutoFinishOnComplete && row.QuestCount < 1 {
			t.Fatalf("MainQuest %d: IsAutoFinishOnComplete=true must have QuestCount >= 1 (got %d)",
				row.No, row.QuestCount)
		}

		// auto-finish 퀘스트는 "완료 값이 구현된" tracking type 만 허용한다. 미구현(서버
		// GetNonAccumulatingValue 가 0 // TODO 인) Production/ArrivePort/HasCargo/HireCrew 를
		// auto-finish 로 표시하면 값 0 < QuestCount 라 영구 미완료(stuck)가 되어 플레이어가 막힌다.
		// 완료 가능 집합: GetItem(적립 카운트), HasItem/PlaceFacility(현재상태 구현),
		// EnterInn/EnterAuction(입장=완료, 서버 값 1). IMPORTANT: GetNonAccumulatingValue/적립 경로에
		// 완료 값을 구현해 새 타입을 auto-finish 가능하게 만들면 이 집합도 함께 갱신할 것.
		if row.IsAutoFinishOnComplete {
			switch row.TrackingType {
			case cms.TrackingTypeGetItem, cms.TrackingTypeHasItem,
				cms.TrackingTypePlaceFacility, cms.TrackingTypeEnterInn,
				cms.TrackingTypeEnterAuction:
				// ok — 완료 값이 구현된 타입
			default:
				t.Fatalf("MainQuest %d: IsAutoFinishOnComplete=true on tracking type %v has no implemented completion value (would be permanently stuck)",
					row.No, row.TrackingType)
			}
		}
	}
}

// testTradeCms — 교역 CMS 정합성 (phase 1: per-port 시세).
//
// `Port.SellPricePercents` 는 (port, goods) 판매가 배수 매트릭스의 한 행으로, 인덱스 i 가
// `GoodsArr[i]` 에 **위치로 1:1 대응**한다. 따라서 비어있지 않다면 길이가 정확히 goods 수와
// 같아야 한다 — 어긋나면 i→goods 매핑이 밀려 엉뚱한 교역품에 엉뚱한 시세가 적용된다.
// 정착지처럼 교역소가 없는 항구는 빈 배열(길이 0)을 허용한다.
func testTradeCms(t *testing.T) {
	goodsCount := len(cms.GoodsArr)
	if goodsCount == 0 {
		t.Fatal("GoodsArr is empty — trade requires at least one goods row")
	}

	for _, port := range cms.PortArr {
		n := len(port.SellPricePercents)
		if n != 0 && n != goodsCount {
			t.Fatalf("Port %d (%s): SellPricePercents length %d != goods count %d — it is a per-(port,goods) matrix row, so index i maps to GoodsArr[i]; it must be empty (non-trade port) or exactly the goods count",
				port.No, port.Name, n, goodsCount)
		}
	}

	// Market 정합성 — 모든 Market.ItemNo 는 교역 가능(IsTradable) goods 로 해소되어야 하고,
	// 모든 Market.PortNo 는 존재하는 port 여야 한다. ItemNo 는 1:N 으로 goods 에 매핑되므로
	// (한 item → 여러 goods), 그 item 의 goods 중 적어도 하나가 IsTradable 이면 정합으로 본다 —
	// port_status 의 fan-out 이 그 tradable goods 들을 노출하기 때문이다. 어떤 goods 도 tradable
	// 이 아니면, 그 Market 행은 절대 어떤 시세도 만들지 못하는 죽은 행이므로 데이터 오류다.
	for _, m := range cms.MarketArr {
		if m == nil {
			continue
		}
		if _, ok := cms.Port[m.PortNo]; !ok {
			t.Fatalf("Market %d: PortNo %d does not resolve to an existing port", m.No, m.PortNo)
		}
		item, ok := cms.Item[m.ItemNo]
		if !ok {
			t.Fatalf("Market %d: ItemNo %d does not resolve to an existing item", m.No, m.ItemNo)
		}
		anyTradable := false
		for _, g := range item.GoodsNoRows {
			if g != nil && g.IsTradable {
				anyTradable = true
				break
			}
		}
		if !anyTradable {
			t.Fatalf("Market %d (port %d): ItemNo %d resolves to no IsTradable goods — a market row that can never produce a 시세",
				m.No, m.PortNo, m.ItemNo)
		}
	}
}

// testProductionExp — 시설 수확 exp 이중지급 가드. 수확 핸들러(get_produced_items /
// get_all_produced_items)는 레시피 product 들을 grant diff 에 넣은 뒤 exp fold 로
// cms.ExpItemNo 를 SAME diff 에 별도로 추가하고, product 루프만 GetItem 트래킹에 적립한다.
// 어떤 레시피가 ExpItemNo 를 product 로 직접 지정하면 (a) product 지급과 exp fold 가
// 같은 액션으로 coalesce 되어 exp 이중지급, (b) exp 가 GetItem 트래킹에 오적립된다
// (수확 exp 는 GetItem 적립 제외가 규칙 — AC-A5). exp 는 오직 exp fold 경로로만
// 지급되어야 한다 — CSV 작성 실수를 여기서 잡는다.
func testProductionExp(t *testing.T) {
	if cms.ExpItemNo.IsInvalid() {
		return // Exp 아이템이 정의되지 않은 데이터셋 — 가드 대상 없음.
	}
	for _, prod := range cms.ProductionArr {
		if prod == nil {
			continue
		}
		for _, row := range prod.ProductItemNosRows {
			if row != nil && row.No == cms.ExpItemNo {
				t.Fatalf("Production %d: ProductItemNos must not contain the Exp item (%d) — exp is granted only via the harvest exp fold (route/facility/get_produced_items.go); listing it as a product double-grants exp and mis-accumulates GetItem tracking",
					prod.No, cms.ExpItemNo)
			}
		}
	}
}

// testInitIdempotent — cms.Init 은 멱등해야 한다: 같은 프로세스에서의 두 번째 Init(멀티
// 시나리오 테스트 바이너리, 리로드)은 테이블을 REPLACE 해야 한다. loadCSV 의 slice 가
// 리셋 없이 append 되면 두 번째 Init 에서 길이가 2배가 되어 sanity 체크에 걸린다
// ("unexpected array length"). 두 번째 Init 성공 + 테이블/파생 컨테이너 크기 불변을 고정.
func testInitIdempotent(t *testing.T) {
	itemLen := len(cms.ItemArr)
	portLen := len(cms.PortArr)
	crewNosLen := len(cms.DefaultCrewNos)

	if err := cms.Init("", gLocale); err != nil {
		t.Fatalf("second cms.Init must succeed (idempotent), got: %v", err)
	}

	if len(cms.ItemArr) != itemLen || len(cms.PortArr) != portLen {
		t.Fatalf("second cms.Init changed table sizes: Item %d->%d, Port %d->%d",
			itemLen, len(cms.ItemArr), portLen, len(cms.PortArr))
	}
	if len(cms.DefaultCrewNos) != crewNosLen {
		t.Fatalf("second cms.Init changed derived DefaultCrewNos: %d->%d",
			crewNosLen, len(cms.DefaultCrewNos))
	}
}

func TestMain(m *testing.M) {
	app.Init(&app.FContext{
		Name:          "cmstest",
		ShortName:     "CT",
		RunEnv:        "development",
		ConfigFolders: []string{"../cmstool/config"},
	})

	ret := m.Run()
	app.Cleanup()

	os.Exit(ret)
}
