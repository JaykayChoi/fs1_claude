//go:build integration

package harness

import (
	"fmt"
	"os"
	"os/exec"
	"path/filepath"
	"runtime"
	"sync"
)

// Binary 는 미리 빌드된 서버 바이너리 (lobbyd/pushd/gatewayd/realmd) 의 경로와
// 원본 source 디렉터리를 묶는다. ProcessSpawn 이 Dir 로 source 를 사용해야
// 바이너리가 `./config/default.yml` 을 정상 로드한다.
type Binary struct {
	// Path 는 빌드된 실행파일의 절대경로.
	Path string
	// SourceDir 는 binary 의 main 패키지가 위치한 디렉토리. exec.Command 의 cwd
	// 로 사용 — config 폴더가 cwd 기준 ./config 이므로.
	SourceDir string
}

// BinarySet 은 4개 서버 바이너리를 한 번에 묶어 보관.
type BinarySet struct {
	Lobbyd   Binary
	Pushd    Binary
	Gatewayd Binary
	Realmd   Binary

	tempDir string
}

var (
	gBuildOnce sync.Once
	gBuildErr  error
	gBuildSet  *BinarySet
)

// BuildAll 은 4 개 바이너리를 process-lifetime 동안 한 번만 빌드한다 (sync.Once).
// 같은 테스트 프로세스 안에서 여러 _test.go 가 호출해도 컴파일은 1 회.
func BuildAll() (*BinarySet, error) {
	gBuildOnce.Do(func() {
		gBuildSet, gBuildErr = buildAllOnce()
	})
	return gBuildSet, gBuildErr
}

func buildAllOnce() (*BinarySet, error) {
	repoRoot, err := findRepoRoot()
	if err != nil {
		return nil, err
	}
	goDir := filepath.Join(repoRoot, "go")

	tempDir, err := os.MkdirTemp("", "fs1-integration-bin-*")
	if err != nil {
		return nil, fmt.Errorf("mkdir temp bin: %w", err)
	}

	set := &BinarySet{tempDir: tempDir}
	targets := []struct {
		name string
		pkg  string
		dst  *Binary
	}{
		{"lobbyd", "./lobbyd", &set.Lobbyd},
		{"pushd", "./pushd", &set.Pushd},
		{"gatewayd", "./gatewayd", &set.Gatewayd},
		{"realmd", "./realmd", &set.Realmd},
	}
	for _, tg := range targets {
		exeName := tg.name
		if runtime.GOOS == "windows" {
			exeName += ".exe"
		}
		out := filepath.Join(tempDir, exeName)
		cmd := exec.Command("go", "build", "-o", out, tg.pkg)
		cmd.Dir = goDir
		cmd.Stderr = os.Stderr
		cmd.Stdout = os.Stderr
		if err := cmd.Run(); err != nil {
			return nil, fmt.Errorf("build %s: %w", tg.name, err)
		}
		*tg.dst = Binary{
			Path:      out,
			SourceDir: filepath.Join(goDir, tg.name),
		}
	}
	return set, nil
}

// findRepoRoot 은 cwd 에서 위로 올라가며 .git 디렉토리 또는 go.mod 가 있는 지점을
// 찾는다. integration 테스트가 어디서 invoke 되든 동작하도록.
func findRepoRoot() (string, error) {
	cwd, err := os.Getwd()
	if err != nil {
		return "", err
	}
	dir := cwd
	for {
		if _, err := os.Stat(filepath.Join(dir, ".git")); err == nil {
			return dir, nil
		}
		parent := filepath.Dir(dir)
		if parent == dir {
			return "", fmt.Errorf("repo root (.git) not found from %s", cwd)
		}
		dir = parent
	}
}

// Cleanup 은 BuildAll 이 생성한 temp dir 을 제거.
func (s *BinarySet) Cleanup() {
	if s == nil || s.tempDir == "" {
		return
	}
	_ = os.RemoveAll(s.tempDir)
}
