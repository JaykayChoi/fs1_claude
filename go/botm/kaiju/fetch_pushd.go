package kaiju

import (
	"bytes"
	"encoding/json"
	"fmt"
	"net/http"

	"fs1/proto/c2p"
	"fs1/proto/co"
	"fs1/proto/p2c"
)

// pushd 클라이언트 흐름(봇용) — ReqRegisterChat 로 받은 PushdUrl(chat 서비스) 에
// 대해 실제 클라이언트와 동일한 순서로 호출한다:
//
//	registerChat(lobbyd) → ReqPushdStatus(pushd /status) → ReqFetchPushd(pushd /fetch) …
//
// 인증은 lobbyd login 때 받아 this.header 에 보관된 X-Secret-Session 을 그대로
// 재사용한다. pushd 세션은 lobbyd registerChat 핸들러가 *동일* session id 로 noti
// `/register` RPC 를 호출해 만들었으므로 같은 토큰으로 resolve 된다.

// pushdPost — PushdUrl+path 로 POST. 헤더(X-Secret-Session 포함)는 lobbyd 호출과
// 동일 셋 재사용. 응답 본문을 out 에 unmarshal(out=nil 이면 skip). 결과/에러는
// this.lastRes 에 적재돼 GetLastErr() 로 확인. procError 가 gzip 해제 + 200/에러
// 본문 판별까지 처리(lobbyd 경로와 동일).
func (this *FKaiju) pushdPost(path string, reqPacket any, out any) {
	this.ClearRes()

	if !this.pushdUrlSet || this.pushdUrl == "" {
		this.setError("(pushd)"+path,
			fmt.Errorf("pushdUrl not set — call ReqRegisterChat first"))
		return
	}
	url := this.pushdUrl + path

	body, err := json.Marshal(reqPacket)
	if err != nil {
		this.setError(url, err)
		return
	}
	req, err := http.NewRequest("POST", url, bytes.NewBuffer(body))
	if err != nil {
		this.setError(url, err)
		return
	}
	for k, v := range this.header {
		req.Header.Set(k, v)
	}

	res, err := this.httpClient.Do(req)
	this.procError(url, res, err)
	if this.GetLastErr() != nil {
		return
	}
	if out != nil && len(this.lastRes.body) > 0 {
		if err := json.Unmarshal(this.lastRes.body, out); err != nil {
			this.setError(url, fmt.Errorf("%s unmarshal: %w", path, err))
		}
	}
}

// ReqPushdStatus — pushd chat `/status` 호출로 세션을 OnConnected(open) 상태로
// 만든다. **fetch 전에 반드시 한 번 호출해야 한다**: pushd 의 WriteMessage 는
// 아직 open 안 된(=Closed) 세션으로의 push 를 gErrClosed 로 *드롭*하므로
// (handleStatus 가 "서버→클라 전송 시작"을 트리거하는 지점), /status 를 건너뛰면
// 이후 도착하는 채팅/게임이벤트가 버퍼에 쌓이지 않고 사라진다.
func (this *FKaiju) ReqPushdStatus() {
	this.pushdPost("/status", &c2p.FStatus{}, &p2c.FStatus{})
}

// ReqFetchPushd — pushd chat `/fetch` long-poll 을 한 번 호출해 그 봇 세션에 큐잉된
// push 이벤트(채팅 / 게임이벤트 / 컨트롤)를 수신한다. ReqPushdStatus 선행 필요.
//
// long-poll 특성: 버퍼에 이벤트가 있으면 즉시, 없으면 poll 중 도착 시 notify 로 즉시
// 깨어나 반환, 끝내 없으면 ChatSvcConfig.FetchIntervalInSec 후 FetchTimeout 컨트롤
// 이벤트로 반환(에러 아님). 따라서 http client timeout 은 그 interval 보다 길어야 함.
//
// reqTime: 서버가 응답에 echo 하는 클라 식별용 값(라우팅에는 영향 없음).
func (this *FKaiju) ReqFetchPushd(reqTime int64) {
	out := &p2c.FFetch{}
	this.pushdPost("/fetch", &c2p.FFetch{ReqTime: reqTime}, out)
	if this.GetLastErr() != nil {
		this.lastPushdEvents = nil
		return
	}
	this.lastPushdEvents = out.Events
}

// LastPushdEvents — 가장 최근 ReqFetchPushd 가 수신한 push 이벤트 슬라이스(없으면 nil).
func (this *FKaiju) LastPushdEvents() []co.FPushdEvent {
	return this.lastPushdEvents
}
