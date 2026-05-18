package kaiju

import (
	"encoding/json"

	"fs1/proto/c2l"
	"fs1/proto/l2c"
)

// crew status — walking-skeleton 의 PostLoginGameStateLoader.cs 와 1:1.
// facility.go / fleet.go 패턴 동일. 봇 store 업데이트는 후속 — minimal handler
// 는 round-trip 검증 + unmarshal success.

func (this *FKaiju) ReqCrewStatus() {
	this.request("/secure/crew/status", &c2l.FCrewStatus{}, this.onCrewStatus)
}

func (this *FKaiju) onCrewStatus() (l2c.IPacket, error) {
	packet := &l2c.FCrewStatus{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}
	return packet, nil
}
