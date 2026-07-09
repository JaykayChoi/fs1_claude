package kaiju

import (
	"encoding/json"

	"fs1/cms"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
)

// auction handlers — 거래소 API 드라이버. mail.go / fleet.go 패턴 동일.
// auction/status 는 로그인 스윕(ReqStatus)에 포함되지 않는다: 거래소 보드는 UI 진입 시
// 온디맨드 로드되는 도메인이라, 각 테스트/봇이 필요 시 직접 ReqAuctionStatus 를 호출한다.
// 응답은 LastL2cPacket().(*l2c.FAuctionXxx) 로 읽는다 (trade.go 관례).

func (this *FKaiju) ReqAuctionStatus() {
	this.request("/secure/auction/status", &c2l.FAuctionStatus{}, this.onAuctionStatus)
}

func (this *FKaiju) onAuctionStatus() (l2c.IPacket, error) {
	packet := &l2c.FAuctionStatus{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}
	return packet, nil
}

// ReqAuctionRegister lists a product. Stackable(item) listings identify by productNo+count
// (itemId 0); unique listings identify by itemId (productNo 0, count 1).
func (this *FKaiju) ReqAuctionRegister(category cms.EAuctionCategory, productNo cms.FItemNo,
	itemId cms.FItemId, price int64, count int32) {
	packet := &c2l.FAuctionRegister{
		ProductCategory: category,
		ProductNo:       productNo,
		ItemId:          itemId,
		Price:           cms.FI64Id(price),
		Count:           count,
	}
	this.request("/secure/auction/register", packet, this.onAuctionRegister)
}

func (this *FKaiju) onAuctionRegister() (l2c.IPacket, error) {
	packet := &l2c.FAuctionRegister{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}
	return packet, nil
}

func (this *FKaiju) ReqAuctionQueryProducts(category cms.EAuctionCategory,
	policy cms.EAuctionSortPolicy, page int32) {
	this.ReqAuctionQueryProductsFiltered(category, policy, page, nil)
}

// ReqAuctionQueryProductsFiltered browses with the product_nos name-search filter
// (nil/empty = unfiltered — what ReqAuctionQueryProducts forwards).
func (this *FKaiju) ReqAuctionQueryProductsFiltered(category cms.EAuctionCategory,
	policy cms.EAuctionSortPolicy, page int32, productNos []cms.FItemNo) {
	packet := &c2l.FAuctionQueryProducts{
		Category:   category,
		SortPolicy: policy,
		Page:       page,
		ProductNos: productNos,
	}
	this.request("/secure/auction/queryProducts", packet, this.onAuctionQueryProducts)
}

func (this *FKaiju) onAuctionQueryProducts() (l2c.IPacket, error) {
	packet := &l2c.FAuctionQueryProducts{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}
	return packet, nil
}

func (this *FKaiju) ReqAuctionQuerySalePrices(category cms.EAuctionCategory,
	productNo cms.FItemNo) {
	packet := &c2l.FAuctionQuerySalePrices{
		Category:  category,
		ProductNo: productNo,
	}
	this.request("/secure/auction/querySalePrices", packet, this.onAuctionQuerySalePrices)
}

func (this *FKaiju) onAuctionQuerySalePrices() (l2c.IPacket, error) {
	packet := &l2c.FAuctionQuerySalePrices{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}
	return packet, nil
}

func (this *FKaiju) ReqAuctionBuy(id cms.FAuctionProductId) {
	this.request("/secure/auction/buy", &c2l.FAuctionBuy{Id: id}, this.onAuctionBuy)
}

func (this *FKaiju) onAuctionBuy() (l2c.IPacket, error) {
	packet := &l2c.FAuctionBuy{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}
	return packet, nil
}

func (this *FKaiju) ReqAuctionCancel(id cms.FAuctionProductId) {
	this.request("/secure/auction/cancel", &c2l.FAuctionCancel{Id: id}, this.onAuctionCancel)
}

func (this *FKaiju) onAuctionCancel() (l2c.IPacket, error) {
	packet := &l2c.FAuctionCancel{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}
	return packet, nil
}

func (this *FKaiju) ReqAuctionReceiveProceeds(ids []cms.FAuctionProductId) {
	this.request("/secure/auction/receiveProceeds",
		&c2l.FAuctionReceiveProceeds{Ids: ids}, this.onAuctionReceiveProceeds)
}

func (this *FKaiju) onAuctionReceiveProceeds() (l2c.IPacket, error) {
	packet := &l2c.FAuctionReceiveProceeds{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}
	return packet, nil
}

func (this *FKaiju) ReqAuctionReregister(id cms.FAuctionProductId, price int64) {
	packet := &c2l.FAuctionReregister{
		Id:    id,
		Price: cms.FI64Id(price),
	}
	this.request("/secure/auction/reregister", packet, this.onAuctionReregister)
}

func (this *FKaiju) onAuctionReregister() (l2c.IPacket, error) {
	packet := &l2c.FAuctionReregister{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}
	return packet, nil
}
