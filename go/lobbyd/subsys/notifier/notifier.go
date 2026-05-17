package notifier

import (
	"bytes"
	"encoding/json"
	"fmt"
	"io"
	"fs1/lobbyd/gconf"
	"net/http"
)

var gCommonHeader map[string]string = map[string]string{
	"Content-Type": "application/json",
}

// https://pkg.go.dev/net/http#hdr-Clients_and_Transports
var gClient *http.Client

func Init() error {
	gClient = &http.Client{
		Timeout: gconf.PushdReqTimeout,
	}

	return nil
}

// request 가 pushd 의 (addr+path) 에 POST. Phase G 부터는 caller 가 addr 를 명시적
// 으로 전달 — 단일 PushdBindAddr 가 아닌 wredis registry 기반 multi-pushd 라우팅이
// 가능해졌다. addr 은 "host:port" 형태 (scheme 없음); request 가 "http://" prefix 를
// prepend.
//
// var 로 노출되어 있는 이유: 패키지 내부 RegisterUser/UnregisterUser/... 의 unit
// test 가 fake 로 swap 해서 HTTP layer 를 우회할 수 있게 한다. 운영에서는 doRequest
// 가 default binding.
var request = doRequest

func doRequest(addr, path string, packet any, handler func([]byte) error) error {
	out, err := json.Marshal(packet)
	if err != nil {
		return err
	}

	req, err := http.NewRequest("POST", "http://"+addr+path, bytes.NewBuffer(out))
	if err != nil {
		return err
	}

	for k, v := range gCommonHeader {
		req.Header.Set(k, v)
	}

	res, err := gClient.Do(req)
	if err != nil {
		return err
	}

	defer res.Body.Close()

	// net/http 의 Client.Do contract: err==nil 이면 res 는 non-nil 보장. nil-check 불필요.
	if res.ContentLength == 0 {
		code := res.StatusCode
		if code == http.StatusOK {
			return nil
		}
		return fmt.Errorf("status %d, zero length", code)
	}

	if body, err := io.ReadAll(res.Body); err != nil {
		return err
	} else {
		return handler(body)
	}
}
