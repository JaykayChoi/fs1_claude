package wredis

import (
	"os"
	"strings"
)

// Phase A-full / Codex #2 — bind addr 와 advertise addr 분리.
//
// FS1 의 config 파일은 service 마다 `bindAddr: ":9001"` 식으로 host 가 비어있는
// 형태가 흔하다. Listen 측면에서는 "모든 인터페이스" 의미라 정상이지만, 그
// 값을 그대로 wredis registry 에 등록하면 다른 노드/클라가 `http://:9001` 로
// 접속 시도해서 깨진다. caller 는 advertise addr (외부에서 도달 가능한 host:port)
// 를 명시적으로 전달해야 한다.
//
// BindToAdvertise 는 walking-skeleton 안전망 — bind 가 ":port" 형태면 OS hostname
// 을 prepend 해서 자동 advertise 생성. 컨테이너 환경에서는 컨테이너 hostname
// (e.g. Docker 의 container id 또는 service name), bare-metal 에서는 머신
// hostname.
//
// 한계:
//   - hostname 이 LAN/internet 에서 resolve 안 되는 환경은 부적합 (e.g. AWS
//     ALB 뒤에 떠있는데 ALB DNS 를 알려줘야 하는 경우)
//   - 운영 환경에서는 yml config 에 advertise 를 명시하는 게 정답. helper 는
//     명시되지 않은 dev 케이스의 안전망.
//
// 운영 가이드는 SESSION_TODO 에 "Phase A-full advertise addr 명시 필수화" 항목.
func BindToAdvertise(bindAddr string) string {
	// 이미 host:port 형태 (host 가 비어있지 않음) — 그대로 사용.
	if !strings.HasPrefix(bindAddr, ":") {
		return bindAddr
	}
	// ":port" — hostname prepend.
	hostname, err := os.Hostname()
	if err != nil || hostname == "" {
		// Hostname 조회 실패: localhost 로 fallback. dev 환경의 single-machine
		// 운영을 보장 — 부팅 자체를 막지 않는다.
		return "localhost" + bindAddr
	}
	return hostname + bindAddr
}
