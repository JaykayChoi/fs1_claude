//go:build integration && windows

package harness

import (
	"fmt"
	"os"

	"github.com/kolesnikovae/go-winjob"
)

// FProcessJob — Windows JobObject wrapper.
//
// Windows 의 cmd.Process.Kill() 은 single PID 의 TerminateProcess 만 호출하고
// process tree (자식의 자식) 를 정리하지 않는다. Job Object 의
// `JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE` 가 OS-level 보장 — job handle 이 close
// 되면 assigned process + 그 모든 descendant 가 atomic 으로 terminate.
//
// 본 wrapper 는 Spawn 직후 Assign, Teardown 에서 Close. Unix 는 no-op (process
// group 으로 충분).
//
// 참조:
//   - github.com/golang/go#51151 (Kill on Windows 의 한계)
//   - learn.microsoft.com/en-us/windows/win32/procthread/job-objects
type FProcessJob struct {
	job *winjob.JobObject
}

func newProcessJob() (*FProcessJob, error) {
	// 의도적으로 breakaway 옵션 미사용 — 자식의 자식이 `CREATE_BREAKAWAY_FROM_JOB`
	// 으로 job 밖으로 escape 못 하게. 우리 서버 binary (lobbyd/pushd/gatewayd/
	// realmd) 는 외부 watchdog 같은 detached child 안 띄우므로 default 가 정공법.
	// 향후 그런 detached process 가 필요해지면 본 위치에 명시적 breakaway 옵션.
	job, err := winjob.Create("", winjob.WithKillOnJobClose())
	if err != nil {
		return nil, fmt.Errorf("winjob.Create: %w", err)
	}
	return &FProcessJob{job: job}, nil
}

func (j *FProcessJob) assign(p *os.Process) error {
	if j == nil || j.job == nil {
		return nil
	}
	if err := j.job.Assign(p); err != nil {
		return fmt.Errorf("winjob.Assign pid=%d: %w", p.Pid, err)
	}
	return nil
}

func (j *FProcessJob) close() {
	if j == nil || j.job == nil {
		return
	}
	// Close 자체가 JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE 를 trigger — assigned
	// process tree 전체 atomic terminate.
	_ = j.job.Close()
	j.job = nil
}
