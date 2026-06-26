package kaiju

import (
	"encoding/json"
	"fs1/cms"
	"fs1/lobbyd/genv"
	"fs1/proto/c2l"
	"fs1/proto/co"
	"fs1/proto/l2c"
)

// ReqTradePortStatus drives /secure/trade/port_status — the read-only 시세 list
// for one port. It mutates no store; tests read the result via
// k.LastL2cPacket().(*l2c.FTradePortStatus).
func (this *FKaiju) ReqTradePortStatus(portNo cms.FPortNo) {
	packet := &c2l.FTradePortStatus{PortNo: portNo}
	this.request("/secure/trade/port_status", packet, this.onTradePortStatus)
}

func (this *FKaiju) onTradePortStatus() (l2c.IPacket, error) {
	packet := &l2c.FTradePortStatus{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}
	return packet, nil
}

// ReqTradeBuy drives /secure/trade/buy — debit gold, credit goods to FirstFleet
// cargo. On success the bot mirror applies the gold ItemDiff and replaces the
// fleet's cargo from the response so cargo/gold assertions see the post-buy state.
// totalPrice is the TAX-INCLUDED TOTAL for `count` (genv.GetBuyTotal), NOT a per-unit
// price — the handler charges it as-is.
func (this *FKaiju) ReqTradeBuy(portNo cms.FPortNo, goodsNo cms.FGoodsNo, totalPrice, count int32) {
	packet := &c2l.FTradeBuy{
		PortNo:     portNo,
		GoodsNo:    goodsNo,
		TotalPrice: totalPrice,
		Count:      count,
	}
	this.request("/secure/trade/buy", packet, this.onTradeBuy)
}

func (this *FKaiju) onTradeBuy() (l2c.IPacket, error) {
	packet := &l2c.FTradeBuy{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	// Mirror the gold debit — ItemDiff carries the (negative) gold delta. Goods
	// are NEVER in this diff (they go to cargo, not the inventory).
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

	// Mirror the fleet's new cargo (and pos/target) from the response.
	if this.store.Fleet != nil {
		if item, ok := this.store.Fleet.MapByIdx[packet.Fleet.No]; ok {
			applyFleetProto(item, packet.Fleet)
			item.Cargo = cargoFromProto(packet.Fleet.Cargos)
		}
	}

	return packet, nil
}

// ReqTradeSell drives /secure/trade/sell — decrement goods from FirstFleet cargo,
// credit the gold proceeds to the vault. The inverse of ReqTradeBuy. On success the
// bot mirror applies the (positive) gold ItemDiff and replaces the fleet's cargo
// from the response so cargo/gold assertions see the post-sell state.
// totalPrice is the TAX-INCLUDED TOTAL for `count` (genv.GetSellTotal), NOT a per-unit
// price — the handler credits it as-is.
func (this *FKaiju) ReqTradeSell(portNo cms.FPortNo, goodsNo cms.FGoodsNo, totalPrice, count int32) {
	packet := &c2l.FTradeSell{
		PortNo:     portNo,
		GoodsNo:    goodsNo,
		TotalPrice: totalPrice,
		Count:      count,
	}
	this.request("/secure/trade/sell", packet, this.onTradeSell)
}

func (this *FKaiju) onTradeSell() (l2c.IPacket, error) {
	packet := &l2c.FTradeSell{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	// Mirror the gold credit — ItemDiff carries the (positive) gold delta. The same
	// signed-add loop as onTradeBuy works unchanged: for a sale the delta is a
	// credit (+), so `sg.Amount += int(src.Amount)` adds gold. Goods are NEVER in
	// this diff (they leave cargo, not the inventory).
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

	// Mirror the fleet's new cargo (and pos/target) from the response.
	if this.store.Fleet != nil {
		if item, ok := this.store.Fleet.MapByIdx[packet.Fleet.No]; ok {
			applyFleetProto(item, packet.Fleet)
			item.Cargo = cargoFromProto(packet.Fleet.Cargos)
		}
	}

	return packet, nil
}

// cargoFromProto converts the wire cargo slice to the genv cargo slice. Empty
// input yields nil (matches "no cargo" persistence).
func cargoFromProto(src []co.FFleetCargo) []genv.FFleetCargo {
	if len(src) == 0 {
		return nil
	}
	out := make([]genv.FFleetCargo, len(src))
	for i := range src {
		out[i] = genv.FFleetCargo{
			ItemNo:      src[i].ItemNo,
			Amount:      src[i].Amount,
			AverageCost: src[i].AverageCost,
		}
	}
	return out
}
