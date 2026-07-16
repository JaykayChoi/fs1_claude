package kaiju

import (
	"encoding/json"

	"fs1/cms"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
)

// friend handlers — 친구 API 드라이버. guild.go 패턴 동일. 친구 API 는 로그인 스윕(ReqStatus)에
// 포함되지 않는다: UI 진입 시 온디맨드로 로드되는 도메인이라 각 테스트/봇이 필요 시 직접 호출한다.

// ReqFriendHelpFacility drives /friend/helpFacility — the caller helps `friendUserId`'s facility.
func (this *FKaiju) ReqFriendHelpFacility(friendUserId cms.FUserId, facilityId cms.FFacilityId) {
	packet := &c2l.FFriendHelpFacility{FriendUserId: friendUserId, FacilityId: facilityId}
	this.request("/secure/friend/helpFacility", packet, this.onFriendHelpFacility)
}

func (this *FKaiju) onFriendHelpFacility() (l2c.IPacket, error) {
	packet := &l2c.FFriendHelpFacility{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}
	return packet, nil
}
