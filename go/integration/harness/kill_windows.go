//go:build integration && windows

package harness

import (
	"os/exec"
	"time"
)

// Windows: 자식 console process 에 SIGTERM 같은 graceful signal 을 안정적으로
// 보내려면 별도 IPC 가 필요 (taskkill /T 등). harness 가 가벼워야 해서 그냥
// Process.Kill (= TerminateProcess) 만 사용.
//
// **주의**: 함수 이름이 `killGracefully` 지만 Windows 에서는 사실상 SIGKILL —
// 자식 server binary 가 shutdown hook (wredis unregister, kick subscriber
// 정리 등) 을 실행할 기회 없음. Unix 경로 (`kill_unix.go`) 와 의미가 다르다.
// `FProcess.Kill()` godoc 의 graceful 약속이 OS-별로 달라진다는 점 명시.
func killGracefully(cmd *exec.Cmd, _ time.Duration) error {
	if cmd == nil || cmd.Process == nil {
		return nil
	}
	_ = cmd.Process.Kill()
	_ = cmd.Wait()
	return nil
}
