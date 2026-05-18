//go:build integration && !windows

package harness

import "os"

// FProcessJob — Unix 에서는 no-op. Unix process group semantics + SIGTERM/SIGKILL
// 전파로 충분. `kill_unix.go` 의 killGracefully 가 이미 graceful drain.
type FProcessJob struct{}

func newProcessJob() (*FProcessJob, error) { return &FProcessJob{}, nil }

func (j *FProcessJob) assign(p *os.Process) error { return nil }

func (j *FProcessJob) close() {}
