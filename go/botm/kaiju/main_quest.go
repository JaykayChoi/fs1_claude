package kaiju

import (
	"encoding/json"

	"fs1/proto/c2l"
	"fs1/proto/l2c"
)

// main_quest handlers — mirrors PostLoginGameStateLoader.cs one-to-one.
// Called by ReqStatus() as part of the post-login status sequence.
// Pattern: same as mail.go / facility.go / crew.go.

func (this *FKaiju) ReqMainQuestStatus() {
	this.request("/secure/mainquest/status", &c2l.FMainQuestStatus{}, this.onMainQuestStatus)
}

func (this *FKaiju) onMainQuestStatus() (l2c.IPacket, error) {
	packet := &l2c.FMainQuestStatus{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}
	return packet, nil
}
