package kaiju

import (
	"encoding/json"

	"fs1/proto/c2l"
	"fs1/proto/l2c"
)

// register chat — lobbyd /secure/user/registerChat 호출. lobbyd 가 봇을 위해
// pushd 를 P2C 로 sticky 선택하고 그 URL 을 응답에 포함 (l2c.FRegisterChat.PushdUrl).
// load test 봇이 chat fetch 까지 안 하더라도 봇별 pushd 선택 분포를 측정하는 surface.

func (this *FKaiju) ReqRegisterChat() {
	this.request("/secure/user/registerChat", &c2l.FRegisterChat{}, this.onRegisterChat)
}

func (this *FKaiju) onRegisterChat() (l2c.IPacket, error) {
	packet := &l2c.FRegisterChat{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}
	this.pushdUrl = packet.PushdUrl
	this.pushdUrlSet = true
	return packet, nil
}

// PushdUrl 은 가장 최근 ReqRegisterChat 응답의 pushd URL + 호출 여부 flag.
//
// 반환:
//   - url: pushd URL 또는 빈 문자열
//   - set: ReqRegisterChat 이 한 번이라도 성공 응답을 받았는지
//
// 두 case 구분:
//   - (`""`, false) → ReqRegisterChat 호출 안 됨
//   - (`""`, true)  → 호출됐지만 lobbyd 가 pushd 못 선택 (pushd 비활성 / wredis
//                      장애 fallback) — 정상적인 빈 응답
//   - (url, true)   → 정상 pushd 할당
//
// load test 의 봇별 분포 측정 시 두 빈 케이스를 다르게 분류해야 silent miss
// 회피.
func (this *FKaiju) PushdUrl() (string, bool) {
	return this.pushdUrl, this.pushdUrlSet
}
