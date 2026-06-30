package kaiju

import (
	"encoding/json"

	"fs1/cms"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
)

// ReqTownInvest drives /secure/town/invest — spend `goldCount` gold to raise a port's
// commerce exp + the user's per-port invest accumulator. On success the bot mirror applies
// the gold ItemDiff (the negative delta) so gold assertions see the post-invest balance.
// Tests read the result via k.LastL2cPacket().(*l2c.FTownInvest).
func (this *FKaiju) ReqTownInvest(portNo cms.FPortNo, goldCount int64) {
	packet := &c2l.FTownInvest{
		PortNo:    portNo,
		GoldCount: cms.FI64Id(goldCount),
	}
	this.request("/secure/town/invest", packet, this.onTownInvest)
}

func (this *FKaiju) onTownInvest() (l2c.IPacket, error) {
	packet := &l2c.FTownInvest{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	// Mirror the gold debit — ItemDiff carries the (negative) gold delta. Invest never grants
	// an item, so the diff is gold only.
	for i := range packet.ItemDiff {
		src := &packet.ItemDiff[i]
		ig := this.store.Inven.MapByItemNo[src.No]
		if ig == nil {
			continue
		}
		if sg := ig.ToStackItem(); sg != nil {
			sg.Amount += int(src.Amount)
		}
	}

	return packet, nil
}
