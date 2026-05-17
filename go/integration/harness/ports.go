//go:build integration

package harness

import (
	"fmt"
	"net"
	"sync/atomic"
)

// 19000+ 영역은 dev/prod 어디서도 쓰지 않아 안전. 동시에 여러 테스트 프로세스가
// 같은 호스트에서 돌면 충돌 가능하지만 본 harness 는 단일 프로세스 안에서만
// 호출되므로 process-local 카운터로 충분.
var nextPort int32 = 18999

// NextPort 는 binding 가능한 다음 TCP 포트를 할당. 호출자가 실제 listen 까지
// 책임지므로 race 가능 (TOCTOU) — listen-then-close 검사 후 자식 process 가
// bind 하는 사이에 다른 process 가 점유할 수 있음. 19000+ 영역이 흔치 않게
// 점유되었다면 다음 슬롯 시도.
//
// IPv4/IPv6 주의: available() 은 ":port" (all interfaces, IPv4+IPv6) 로 listen
// 검사한다 — 자식 binary 도 ":port" 로 bind 하므로 동일 검사. 만약 자식이
// 127.0.0.1:port 로만 bind 하도록 변경되면 false-positive 가능 (예: 다른
// process 가 [::]:port 만 점유 시 본 검사는 free 라 보고 자식 bind 실패).
func NextPort() int {
	for tries := 0; tries < 50; tries++ {
		p := int(atomic.AddInt32(&nextPort, 1))
		if available(p) {
			return p
		}
	}
	panic("harness: cannot find free port in 19000-19049 — kill stale test processes")
}

func available(port int) bool {
	// 자식 binary 도 ":port" (all interfaces) 로 bind 하므로 같은 모양으로 검사.
	l, err := net.Listen("tcp", fmt.Sprintf(":%d", port))
	if err != nil {
		return false
	}
	_ = l.Close()
	return true
}
