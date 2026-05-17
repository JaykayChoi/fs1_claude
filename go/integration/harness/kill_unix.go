//go:build integration && !windows

package harness

import (
	"os"
	"os/exec"
	"syscall"
	"time"
)

func killGracefully(cmd *exec.Cmd, gracePeriod time.Duration) error {
	if cmd == nil || cmd.Process == nil {
		return nil
	}
	if err := cmd.Process.Signal(syscall.SIGTERM); err != nil {
		// already dead?
		_ = cmd.Wait()
		return nil
	}
	done := make(chan struct{})
	go func() {
		_ = cmd.Wait()
		close(done)
	}()
	select {
	case <-done:
		return nil
	case <-time.After(gracePeriod):
		_ = cmd.Process.Signal(os.Kill)
		<-done
		return nil
	}
}
