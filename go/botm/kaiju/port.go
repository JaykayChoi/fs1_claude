package kaiju

import (
	"encoding/json"

	"fs1/cms"
	"fs1/proto/c2l"
	"fs1/proto/co"
	"fs1/proto/l2c"
)

// port/status + crew/port_status + crew/hire bot mirrors — PostLoginGameStateLoader.cs
// 와 1:1. port/status 는 ReqStatus() 스윕에서 track/status 바로 앞에 호출된다(서버가
// port.Route 를 track.Route 바로 앞에 등록한 것과 동일 순서).

// ReqPortStatus warms the server-side port store (loads all of the user's ports
// rows). The response carries nothing — the bot keeps no port mirror; inn
// snapshots are queried per-port via ReqCrewPortStatus.
func (this *FKaiju) ReqPortStatus() {
	this.request("/secure/port/status", &c2l.FPortStatus{}, this.onPortStatus)
}

func (this *FKaiju) onPortStatus() (l2c.IPacket, error) {
	packet := &l2c.FPortStatus{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}
	return packet, nil
}

// ReqCrewPortStatus queries one port's inn (hireable-crew) snapshot. Read the
// result via LastL2cPacket().(*l2c.FCrewPortStatus).
func (this *FKaiju) ReqCrewPortStatus(portNo cms.FPortNo) {
	this.request("/secure/crew/port_status", &c2l.FCrewPortStatus{PortNo: portNo}, this.onCrewPortStatus)
}

func (this *FKaiju) onCrewPortStatus() (l2c.IPacket, error) {
	packet := &l2c.FCrewPortStatus{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}
	return packet, nil
}

// ReqCrewHire hires crewNo from portNo's inn. On success the granted crew is
// upserted into the bot's crew mirror (so GetCrew reflects it without a reload).
func (this *FKaiju) ReqCrewHire(portNo cms.FPortNo, crewNo cms.FCrewNo) {
	this.request("/secure/crew/hire", &c2l.FCrewHire{PortNo: portNo, CrewNo: crewNo}, this.onCrewHire)
}

func (this *FKaiju) onCrewHire() (l2c.IPacket, error) {
	packet := &l2c.FCrewHire{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}
	// Mirror the granted crew into the bot store (crew/hire carries a single crew).
	this.applyCrewProtos([]co.FCrew{packet.Crew})
	return packet, nil
}
