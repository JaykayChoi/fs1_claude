package kaiju

import (
	"encoding/json"

	"fs1/lobbyd/genv"
	"fs1/proto/c2l"
	"fs1/proto/co"
	"fs1/proto/l2c"
)

// crew status — walking-skeleton 의 PostLoginGameStateLoader.cs 와 1:1.
// facility.go / fleet.go 패턴 동일. 봇 store 는 crew_no + assigned_id 를 미러
// (ship_cabin_idx 는 wire 에 없음 — roster 순서는 co.ship.assigned_crew_nos
// 배열 순서로 전달되므로 ship store 쪽에서 본다).

func (this *FKaiju) GetCrew() *genv.FCrew {
	return this.store.Crew
}

func (this *FKaiju) ReqCrewStatus() {
	this.request("/secure/crew/status", &c2l.FCrewStatus{}, this.onCrewStatus)
}

func (this *FKaiju) onCrewStatus() (l2c.IPacket, error) {
	packet := &l2c.FCrewStatus{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	crew := genv.NewCrew()
	for _, src := range packet.Crews {
		crew.Add(crewFromProto(src))
	}
	this.store.Crew = crew

	return packet, nil
}

// applyCrewProtos upserts assignCrew-response crews into the bot mirror —
// both assignCrew packets carry every crew whose assigned_id changed.
func (this *FKaiju) applyCrewProtos(crews []co.FCrew) {
	if this.store.Crew == nil {
		this.store.Crew = genv.NewCrew()
	}
	for _, src := range crews {
		if item, ok := this.store.Crew.Map[src.No]; ok {
			item.AssignedId = src.AssignedId
		} else {
			this.store.Crew.Add(crewFromProto(src))
		}
	}
}

func crewFromProto(src co.FCrew) *genv.FCrewItem {
	return &genv.FCrewItem{
		No:         src.No,
		AssignedId: src.AssignedId,
		// ShipCabinIdx travels only via the ship's ordered assigned_crew_nos —
		// the bot mirror leaves it 0 (tests assert order on the ship side and
		// raw DB rows, not on this field).
	}
}
