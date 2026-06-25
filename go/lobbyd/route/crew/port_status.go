package crew

import (
	"net/http"

	"fs1/cms"
	"fs1/common/timeop"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"
	"fs1/proto/c2l"
	"fs1/proto/co"
	"fs1/proto/l2c"
	"fs1/serr"

	"github.com/gin-gonic/gin"
)

// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/LocalPortBackend.cs#LocalPortBackend — change both sides
// (method twin: LocalPortBackend.ReqCrewPortStatusAsync.)
// handleCrewPortStatus returns the hireable-crew (inn) snapshot for one port.
// It is the ONLY caller of FPort.RefreshInnCrews (the mutating inn path): a
// missing port is created, an expired inn is regenerated, a valid inn is reused.
// When the snapshot changed it is persisted BEFORE responding (rdb-sync-before-
// return) so memory and DB never diverge.
func handleCrewPortStatus(c *gin.Context) {
	packet := &c2l.FCrewPortStatus{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := session.Default(c)
	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return
	}
	// Port store is warmed by port/status (login sweep). Nil ⇒ that step was
	// skipped — an invalid session/store state, not a user-recoverable rejection.
	if s.Store().Port == nil {
		rtutil.JsonSerr(c, serr.CodeInvalidState)
		return
	}

	nowSec := timeop.UnixSecNow().Unix()
	owned := func(no cms.FCrewNo) bool {
		_, has := s.Store().Crew.Map[no]
		return has
	}

	// Tutorial 예외: 보유 crew 가 기본 지급 crew 수(len(cms.DefaultCrewNos)) 그대로면(= 신규 시작
	// 상태)이면 inn 을 항상 CrewNoTutorial 하나로 강제하고 inn_updated 를 0(유닉스 시작)으로 둔다 —
	// 클라는 inn_updated_sec==0 을 튜토리얼 신호로 받아 갱신 시각 UI 를 숨기고, 만료(0)이므로 열 때마다
	// 다시 호출한다. 튜토리얼을 벗어나면(고용으로 crew 수가 늘면) 일반 RefreshInnCrews 가 만료된 stored
	// inn(0)을 재생성한다.
	if cms.Port[packet.PortNo] == nil {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}
	if s.Store().Crew.Count() == len(cms.DefaultCrewNos) {
		data, dirty := s.Store().Port.ForceTutorialInn(packet.PortNo)
		if dirty != genv.PortDirtyNone {
			if err := wdb.SavePortInn(s.UserId(), packet.PortNo, data); err != nil {
				rtutil.JsonSerrWithError(c, serr.CodePortSaveFailed, err)
				return
			}
		}
		c.JSON(http.StatusOK, &l2c.FCrewPortStatus{
			PortNo:        packet.PortNo,
			CrewUnhired:   toProtoCrewUnhired(data, owned),
			InnUpdatedSec: cms.FI64Id(data.InnUpdatedSec),
		})
		return
	}

	data, dirty, ok := s.Store().Port.RefreshInnCrews(packet.PortNo, nowSec, owned)
	if !ok {
		// Unknown / invalid port_no (no CMS port or region) — bad request param.
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}

	// rdb-sync-before-return: persist the (re)generated snapshot BEFORE responding.
	if dirty != genv.PortDirtyNone {
		if err := wdb.SavePortInn(s.UserId(), packet.PortNo, data); err != nil {
			rtutil.JsonSerrWithError(c, serr.CodePortSaveFailed, err)
			return
		}
	}

	out := &l2c.FCrewPortStatus{
		PortNo:        packet.PortNo,
		CrewUnhired:   toProtoCrewUnhired(data, owned),
		InnUpdatedSec: cms.FI64Id(data.InnUpdatedSec),
	}
	c.JSON(http.StatusOK, out)
}

// toProtoCrewUnhired maps the in-store inn to the wire type, HIDING crews the player
// can no longer hire here until the inn resets: a crew already HIRED (success → owned)
// and a crew that LEFT the inn after a FAILED hire (its slot's hired-flag bit). Both
// stay in data.InnCrews so cross-port dedup keeps them out of OTHER ports until this
// inn regenerates — that is the "한 번만 시도, 리셋 전까지 다른 항구에도 안 나옴" rule.
// Intimacy is 0 for now (nothing writes crew_unhired_records yet). The route owns the
// proto mapping so genv stays proto-free.
func toProtoCrewUnhired(data *genv.FPortData, owned func(cms.FCrewNo) bool) []co.FCrewUnhired {
	result := make([]co.FCrewUnhired, 0, len(data.InnCrews))
	for i, no := range data.InnCrews {
		if owned(no) {
			continue
		}
		if data.HiredFlags&(1<<uint(i)) != 0 {
			continue
		}
		result = append(result, co.FCrewUnhired{CrewNo: no, Intimacy: 0})
	}
	return result
}
