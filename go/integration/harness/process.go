//go:build integration

package harness

import (
	"fmt"
	"io"
	"net/http"
	"os"
	"os/exec"
	"strings"
	"sync"
	"testing"
	"time"
)

// FProcess 는 spawn 된 한 개 서버 인스턴스 (lobbyd / pushd / gatewayd / realmd).
// 생명주기는 FHarness 가 관리 — testcase 가 끝나면 Teardown 이 호출되고 모든
// FProcess 가 graceful kill.
type FProcess struct {
	Name   string // log/error prefix 용 — "lobbyd-1", "pushd-2" 등
	Binary Binary
	Env    []string // extra env (PATH 등은 OS 환경 inherit)
	cmd    *exec.Cmd
	stderr *strings.Builder
	stdout *strings.Builder
}

// FHarness 는 한 testcase scope 의 모든 spawn 된 process / temp resource 를 추적.
// New 로 만들고 Teardown 으로 일괄 정리. binary build 는 process-lifetime 1회.
//
// **t.Parallel() 금지**: 통합 시나리오들이 `wredis.Init/Close` 의 패키지-글로벌
// gClient 와 dev MySQL/Redis 의 공유 데이터 (account, registry keys) 를 함께
// 사용한다. `t.Parallel` 을 켜면 두 시나리오가 동시에 `wredis.Init` 으로 글로벌
// client 를 덮어쓰거나, 같은 `it-XXX` account name 이 충돌. integration tests
// 는 sequential 로 유지.
type FHarness struct {
	t         *testing.T
	binaries  *BinarySet
	processes []*FProcess
	job       *FProcessJob // Windows: JobObject for OS-level kill-on-close. Unix: no-op.
	mu        sync.Mutex
}

// New 는 prereq (Redis/MySQL) 검증하고 binary 빌드를 보장한 뒤 빈 harness 반환.
// 또한 이전 실행에서 남은 stale test data (`it-` prefix accounts + `live:*`
// registry keys) 를 정리 — 시나리오 격리.
// 실패 시 t.Fatalf — caller 가 nil 체크 안 해도 됨.
func New(t *testing.T) *FHarness {
	t.Helper()
	if err := CheckPrereqs(); err != nil {
		t.Fatalf("integration prereq: %v", err)
	}
	bins, err := BuildAll()
	if err != nil {
		t.Fatalf("build binaries: %v", err)
	}
	MustCleanupTestData(t)
	job, err := newProcessJob()
	if err != nil {
		t.Fatalf("create process job: %v", err)
	}
	return &FHarness{t: t, binaries: bins, job: job}
}

// Binaries 는 미리 빌드된 4 개 바이너리 셋 — 테스트가 어떤 걸 spawn 할지 결정.
func (h *FHarness) Binaries() *BinarySet { return h.binaries }

// Spawn 은 binary 를 자식 프로세스로 띄우고 추적. waitReadyURL 이 비어있지 않으면
// 그 URL 이 200 을 반환할 때까지 readyTimeout 만큼 polling.
func (h *FHarness) Spawn(name string, bin Binary, env []string, waitReadyURL string, readyTimeout time.Duration) *FProcess {
	h.t.Helper()
	p := &FProcess{
		Name:   name,
		Binary: bin,
		Env:    env,
		stderr: &strings.Builder{},
		stdout: &strings.Builder{},
	}
	// 모든 server binary 는 development env 로 띄움 — pushd 의 serverIds prod-panic
	// 가드를 회피하고, 그 외 conventional dev defaults 사용.
	fullEnv := append(os.Environ(), "GORUN_ENV=development")
	fullEnv = append(fullEnv, env...)

	// `-env=development` flag 도 명시. flag/env 양쪽 어디서 읽든 일치.
	cmd := exec.Command(bin.Path, "-env=development")
	cmd.Env = fullEnv
	cmd.Dir = bin.SourceDir
	cmd.Stderr = io.MultiWriter(os.Stderr, captureWriter{name: name, dst: p.stderr})
	cmd.Stdout = io.MultiWriter(os.Stderr, captureWriter{name: name, dst: p.stdout})

	if err := cmd.Start(); err != nil {
		h.t.Fatalf("spawn %s: %v", name, err)
	}
	p.cmd = cmd
	// Windows: 즉시 JobObject 에 assign — child 가 grandchild 띄우기 전에. job
	// close 시 OS 가 tree 전체 atomic terminate. Unix 는 no-op.
	if err := h.job.assign(cmd.Process); err != nil {
		// best-effort — assign 실패해도 spawn 자체는 성공. Teardown 에서
		// individual Kill 으로 fallback.
		h.t.Logf("warn: %s job.assign failed: %v", name, err)
	}
	h.mu.Lock()
	h.processes = append(h.processes, p)
	h.mu.Unlock()

	if waitReadyURL != "" {
		if err := waitFor200(waitReadyURL, readyTimeout); err != nil {
			h.t.Fatalf("%s did not become ready at %s within %v: %v\n--- stderr ---\n%s",
				name, waitReadyURL, readyTimeout, err, p.stderr.String())
		}
	}
	return p
}

// Teardown 은 모든 자식 프로세스 + 그들이 남긴 wredis 흔적을 정리.
//
// 순서:
//  1. (Unix) 각 process 에 SIGTERM → 1.5s grace → SIGKILL — shutdown hook 실행.
//  2. JobObject close (Windows 만 실효, Unix no-op) — OS-level 보장으로 살아있는
//     descendant tree 까지 atomic terminate. Step 1 의 graceful kill 이 실패해도
//     본 step 이 fallback.
//  3. wredis cleanup — Windows JobObject 의 즉시 SIGKILL 은 자식의 wredis
//     unregister hook 을 못 돌게 함. 자식이 `live:lobbyd:N` / `live:pushd:N` 같은
//     entry 를 남긴 채 죽으면 RegistryTTL(30s) 까지 stale entry 잔존. 본 run
//     종료 직후에도 Redis 가 깨끗하도록 명시 cleanup.
//
// 빌드 temp dir 은 fixed `.bin/` 경로 사용 후 보존 (incremental build cache).
func (h *FHarness) Teardown() {
	// capture-then-release: 이후 process kill + network I/O (CleanupTestData) 가
	// 수 초 걸릴 수 있어 lock 짧게 유지. 향후 concurrent caller (예: 봇
	// goroutine 에서 h.Stderr(name) 조회 등) 가 추가돼도 block 안 됨.
	h.mu.Lock()
	procs := h.processes
	h.processes = nil
	job := h.job
	h.job = nil
	h.mu.Unlock()

	for _, p := range procs {
		_ = killGracefully(p.cmd, 1500*time.Millisecond)
	}
	// Windows: JobObject 의 KILL_ON_JOB_CLOSE flag 가 assigned tree 정리. Unix:
	// no-op (step 1 이 충분).
	job.close()
	// graceful drain 부재 시 자식이 남긴 wredis live:* entry 정리. mysql 의
	// it-prefix accounts 도 같이 (defer RemoveKaijuFromDb 가 누락된 봇 대비).
	_ = CleanupTestData()
}

// Stderr 는 한 process 의 누적 stderr — test assertion 에 사용.
func (p *FProcess) Stderr() string { return p.stderr.String() }

// Kill 은 단일 process 를 graceful kill (Unix: SIGTERM → 1.5s → SIGKILL).
//
// Windows 주의: `os/exec` 에는 SIGTERM 등가 IPC 가 없어 `kill_windows.go` 의
// `killGracefully` 는 즉시 `cmd.Process.Kill()` (= TerminateProcess) 만 수행 —
// Unix 의 graceful drain 단계가 없다. 즉 같은 메서드가 OS 별로 다른 path 를
// 탄다. CI 가 Linux 면 lobbyd 가 wredis unregister / kick subscriber 정리 같은
// shutdown hook 을 실행한 뒤 종료. Windows 에서는 그 hook 실행 못함.
//
// "진짜 crash 모사" (heartbeat 가 끊기는 순간 process 즉시 사라짐) 가 필요한
// 시나리오는 KillNow 를 사용. E1 같은 crash failover test 가 해당.
func (p *FProcess) Kill() {
	_ = killGracefully(p.cmd, 1500*time.Millisecond)
}

// KillNow 는 SIGTERM 없이 즉시 process 강제 종료 — graceful drain 단계 skip.
// Unix/Windows 동일 (`cmd.Process.Kill()`).
// 자식이 wredis unregister, kick subscriber 정리 등의 shutdown hook 을 실행할
// 기회 없음 — "선언적으로 crash" 가 필요한 시나리오 (E1 lobbyd crash failover
// 등) 용.
func (p *FProcess) KillNow() {
	if p.cmd == nil || p.cmd.Process == nil {
		return
	}
	_ = p.cmd.Process.Kill()
	_ = p.cmd.Wait()
}

// --- helpers ---

func waitFor200(url string, timeout time.Duration) error {
	client := &http.Client{Timeout: 500 * time.Millisecond}
	deadline := time.Now().Add(timeout)
	lastErr := "no attempt"
	lastStatus := 0
	var lastBody string
	for time.Now().Before(deadline) {
		req, _ := http.NewRequest(http.MethodGet, url, nil)
		resp, err := client.Do(req)
		if err != nil {
			lastErr = err.Error()
		} else {
			lastStatus = resp.StatusCode
			b, _ := io.ReadAll(resp.Body)
			lastBody = string(b)
			_ = resp.Body.Close()
			if resp.StatusCode == http.StatusOK {
				return nil
			}
			lastErr = fmt.Sprintf("status=%d body=%s", resp.StatusCode, lastBody)
		}
		time.Sleep(100 * time.Millisecond)
	}
	return fmt.Errorf("timeout polling %s — lastErr=%s lastStatus=%d", url, lastErr, lastStatus)
}

// captureWriter 는 자식 process 의 stderr/stdout 을 test-visible builder 에
// 보관만 한다. 실제 stderr 콘솔 출력은 본 writer 와 별도로 MultiWriter 의 첫
// 인자 (os.Stderr) 가 처리한다 — line prefix 는 붙지 않는다. 디버깅 시 여러
// process 의 로그가 interleave 되면 builder 별로 분리해 보거나 process 별
// `name` 으로 grep 해야 한다. (`prefixWriter` 라는 옛 이름은 misleading 이라
// 새 이름으로 정리.)
type captureWriter struct {
	name string // 식별용. 현재 Write 본문에서는 사용 X — interleaving 분석 시 builder 별 매핑 위함.
	dst  *strings.Builder
}

func (w captureWriter) Write(p []byte) (int, error) {
	w.dst.Write(p)
	return len(p), nil
}
