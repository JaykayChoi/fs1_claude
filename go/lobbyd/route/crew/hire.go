package crew

import (
	"net/http"

	"fs1/cms"
	"fs1/common/timeop"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world/wcrew"
	"fs1/lobbyd/world/witem"
	"fs1/lobbyd/world/wtrack"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
	"fs1/serr"

	"github.com/gin-gonic/gin"
)

// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/LocalPortBackend.cs#LocalPortBackend — change both sides
// (method twin: LocalPortBackend.ReqCrewHireAsync.)
// handleCrewHire hires a crew from a port's inn. Modeled on facility/buy: it
// consumes the hire cost (HireItemNo × HireItemAmount) and grants the crew
// through the SAME item pipeline (the crew-type ItemNo lands in the crews table),
// all in one transaction via wdb.SaveCrewHire.
//
// Validation uses the PURE FPort.PeekInnCrews (never RefreshInnCrews) so a hire
// can never silently regenerate the inn — a regen on the validation path could
// rebuild the inn in memory and then an early cost-rejection would leave memory
// diverged from DB until the next port/status.
func handleCrewHire(c *gin.Context) {
	packet := &c2l.FCrewHire{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := session.Default(c)
	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return
	}
	if s.Store().Port == nil {
		rtutil.JsonSerr(c, serr.CodeInvalidState)
		return
	}

	crewRow, ok := cms.Crew[packet.CrewNo]
	if !ok {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}

	// Tutorial 예외: 보유 crew 가 기본 지급 crew 수(len(cms.DefaultCrewNos)) 그대로면(= 신규 시작
	// 상태, 아직 아무도 고용 안 함) inn 은 항상 CrewNoTutorial 하나만 강제 노출하므로(crew/port_status
	// 동일), 고용도 CrewNoTutorial 만 허용하고 일반 inn 검증(만료/멤버십/소진)을 우회한다. 일반 모드는
	// stored inn 으로 검증한다.
	// The stored ports row for this port — the forced tutorial inn or the normal inn. It is
	// persisted by the client's prior crew/port_status, so a nil row means the client never opened
	// the inn here: reject as expired (the client refreshes via crew/port_status). Validated once
	// here so the rest of the handler can use portData unconditionally (inn validation, the
	// inn_hired_flags write, the inn in the response).
	portData := s.Store().Port.Get(packet.PortNo)
	if portData == nil {
		rtutil.JsonSerr(c, serr.CodeInnExpired)
		return
	}

	isTutorial := s.Store().Crew.Count() == len(cms.DefaultCrewNos)
	if isTutorial {
		if packet.CrewNo != cms.CrewNoTutorial {
			rtutil.JsonSerr(c, serr.CodeCrewNotInInn)
			return
		}
	} else {
		// Validate against the CURRENT inn snapshot via a pure peek (no mutation).
		nowSec := timeop.UnixSecNow().Unix()
		innCrews, _, valid := s.Store().Port.PeekInnCrews(packet.PortNo, nowSec)
		if !valid {
			// Inn snapshot missing or past its reset cycle → client refreshes via crew/port_status.
			rtutil.JsonSerr(c, serr.CodeInnExpired)
			return
		}
		if !containsCrew(innCrews, packet.CrewNo) {
			rtutil.JsonSerr(c, serr.CodeCrewNotInInn)
			return
		}
		// Defensive: a crew already CONSUMED by a FAILED hire has left this inn — not
		// hireable until the inn resets.
		if portData.IsCrewConsumed(packet.CrewNo) {
			rtutil.JsonSerr(c, serr.CodeCrewNotInInn)
			return
		}
	}

	// Defensive: a crew the user already owns is not hireable (common to both modes).
	if _, owned := s.Store().Crew.Map[packet.CrewNo]; owned {
		rtutil.JsonSerr(c, serr.CodeCrewNotInInn)
		return
	}

	// TODO hire: 친밀도에 따른 고용 확률 구현 — 지금은 항상 성공.
	hireSucceeded := true

	if !hireSucceeded {
		// 실패: 비용 미소모(환급), crew 미지급. 일반 모드는 InnCrews 슬롯의 hired-flag 비트를 세팅해
		// 해당 동료를 이 항구 여관에서 떠나게 한다(다른 항구에도 리셋 전까지 미등장). 튜토리얼은 강제
		// inn(미영속)이라 플래그가 불필요 — 실패해도 다음 호출에 다시 강제 등장.
		if !isTutorial {
			portData.MarkCrewConsumed(packet.CrewNo)
			if err := wdb.SavePortInn(s.UserId(), packet.PortNo, portData); err != nil {
				rtutil.JsonSerrWithError(c, serr.CodePortSaveFailed, err)
				return
			}
		}
		// 실패 응답: item_diff/crew 비움. (확률 구현 시 클라가 성공/실패를 구분 — 현재 미도달)
		c.JSON(http.StatusOK, &l2c.FCrewHire{})
		return
	}

	// 성공: 비용 소모 + crew 지급. 추가로 ports row 의 inn_hired_flags 에 해당 슬롯을 세팅해 여관에서
	// 제거된 것으로 표시하고(owned 필터가 이미 가리므로 보강 차원), 응답에 고용 후 inn(inn_crews)을
	// 실어 보내 클라가 port_status 재호출 없이 해당 port 캐시를 덮어쓰게 한다.

	// Consume the hire cost from the ITEMSTORE ONLY — every crew's HireItemNo in CMS is 골드
	// (Money, verified across Crew.csv: values are 0=free or 1=gold), which is never in 선창
	// cargo, so this is a currency spend, NOT a Goods cargo-fallback consume. Some crews are
	// free (HireItemNo == 0) — then there is no consume and item_diff carries only the
	// (negative-free) grant. SpendCurrency is Money-guarded (it panics on a Goods itemNo); if
	// a future crew ever costs a Goods material it must route through ConsumeWithCargoFallback.
	itemDiff := genv.NewItemDiff()
	if crewRow.HireItemNo != 0 && crewRow.HireItemAmount > 0 {
		witem.SpendCurrency(s.Store().Inven, crewRow.HireItemNo, int(crewRow.HireItemAmount), itemDiff)
		if err := witem.ValidateOptionalDiff(c, s, itemDiff); err != nil {
			rtutil.JsonSerrFull(c, err)
			return
		}
	}

	// Grant the crew through the common item pipeline: the crew-type backing item
	// (crewRow.ItemNoRow) folds into the SAME itemDiff and lands in the crews table
	// via saveInventoryBatch → saveCrewsBatch (applyCrewInc keys by crew_no).
	witem.IncItemGroupToDiff(s, &genv.FItem{Row: crewRow.ItemNoRow, Amount: 1}, itemDiff)

	// GetItem 적립 (GO_RULE standing rule) — keyed on the crew's backing ItemNo.
	trackDiff := genv.NewTrackDiff()
	wtrack.AccumulateToDiff(s, cms.TrackingTypeGetItem, 1, int(crewRow.ItemNoRow.No), 0, trackDiff)

	// Build the post-hire ports row to persist IN THE SAME tx as the grant: a COPY of the stored
	// inn with the hired crew's slot marked consumed (inn_hired_flags). The copy keeps the live
	// portData unmutated until the tx commits (mutate-after-commit).
	saved := *portData
	saved.MarkCrewConsumed(packet.CrewNo)

	if err := wdb.SaveCrewHire(s.UserId(), itemDiff, trackDiff, packet.CrewNo,
		packet.PortNo, &saved); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeCrewSaveFailed, err)
		return
	}

	// Save to memory (GO_RULE step 5): ApplyToInventory routes the crew-type Inc into Store().Crew
	// (applyCrewInc); reflect the now-durable inn flag.
	witem.ApplyToInventory(s, itemDiff)
	wtrack.ApplyTrackDiff(s, trackDiff)
	portData.HiredFlags = saved.HiredFlags

	// Read the granted crew back from the diff (same instance the pipeline cached).
	// A valid hire always grants exactly one; guard defensively (0 ⇒ a misconfigured
	// crew item with no crew mapping — deliberate surrogate code, unreachable with
	// valid CMS, since the hire validated and the tx committed).
	created := witem.CrewsFromDiff(itemDiff)
	if len(created) == 0 {
		rtutil.JsonSerr(c, serr.CodeCrewSaveFailed)
		return
	}

	// 고용 후 inn 동봉 — 클라가 port_status 재호출 없이 이 port 캐시를 덮어쓴다. owned 필터가 방금
	// 소유된 crew 를 가리고 inn_hired_flags 도 세팅됐으니 hired crew 가 빠진 inn 이 나간다.
	owned := func(no cms.FCrewNo) bool {
		_, has := s.Store().Crew.Map[no]
		return has
	}
	out := &l2c.FCrewHire{
		ItemDiff:      witem.ItemDiffToProtoItems(s, itemDiff),
		Crew:          wcrew.ToProtoCrew(created[0]),
		PortNo:        packet.PortNo,
		InnCrews:      toProtoCrewUnhired(portData, owned),
		InnUpdatedSec: cms.FI64Id(portData.InnUpdatedSec),
	}
	// 변경분 있을 때만 동봉 — 없으면 비워 두어 클라가 스킵한다.
	if trackDiff.HasChange() {
		out.TrackDiff = genv.ToProtoTrackDiff(trackDiff)
	}

	c.JSON(http.StatusOK, out)
}

// containsCrew reports whether crewNo is in the inn snapshot list.
func containsCrew(crews []cms.FCrewNo, crewNo cms.FCrewNo) bool {
	for _, c := range crews {
		if c == crewNo {
			return true
		}
	}
	return false
}
