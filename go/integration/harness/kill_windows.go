//go:build integration && windows

package harness

import (
	"os/exec"
	"time"
)

// Windows: 자식 console process 에 SIGTERM 같은 graceful signal 을 안정적으로
// 보내려면 별도 IPC 가 필요 (taskkill /T 등). harness 가 가벼워야 해서 그냥
// Process.Kill (= TerminateProcess) 만 사용. 서버 binary 는 가급적 OS-signal
// 의존하지 않는 shutdown path 를 가져야 하지만, 현 시점에서는 hard kill 만으로도
// 통합 테스트가 의도한 contract (process 종료 후 cleanup) 는 검증 가능.
func killGracefully(cmd *exec.Cmd, _ time.Duration) error {
	if cmd == nil || cmd.Process == nil {
		return nil
	}
	_ = cmd.Process.Kill()
	_ = cmd.Wait()
	return nil
}
