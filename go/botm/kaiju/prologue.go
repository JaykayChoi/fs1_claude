package kaiju

import (
	"encoding/json"

	"fs1/proto/c2l"
	"fs1/proto/l2c"
)

// prologue completed — 프롤로그 컷신 시청 완료 ACK (멱등 API). crew.go 패턴 동일.
// 성공 시 bot store 의 IsPrologueSeen 도 미러 (서버의 memory-update 와 동일하게,
// 재로그인 없이도 bot 쪽 상태가 서버 세션 상태와 일치).

func (this *FKaiju) ReqPrologueCompleted() {
	this.request("/secure/user/prologueCompleted", &c2l.FPrologueCompleted{},
		this.onPrologueCompleted)
}

func (this *FKaiju) onPrologueCompleted() (l2c.IPacket, error) {
	packet := &l2c.FPrologueCompleted{}
	if err := json.Unmarshal(this.lastRes.body, packet); err != nil {
		return nil, err
	}

	this.store.User.IsPrologueSeen = true

	return packet, nil
}
