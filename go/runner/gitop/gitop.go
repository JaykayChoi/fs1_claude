package gitop

import (
	"encoding/json"
	"fmt"
	"fs1/common/zapper"
	"fs1/runner/gconf"
	"fs1/runner/process"
	"strings"

	"github.com/go-git/go-git/v5"
	"github.com/go-git/go-git/v5/plumbing/object"
)

type FLFSLockOwner struct {
	Name string `json:"name"`
}

type FLFSLock struct {
	Id       string        `json:"id"`
	Path     string        `json:"path"`
	Owner    FLFSLockOwner `json:"owner"`
	LockedAt string        `json:"locked_at"`
}

type FCommit struct {
	Hash    string
	Message string
}

func (this *FCommit) String() string {
	msg := strings.ReplaceAll(this.Message, "\n", "")
	return fmt.Sprintf("%s : %s", this.Hash, msg)
}

func RecentCommits() ([]FCommit, error) {
	zapper.Debug("Open Repository...", "path", gconf.RepositoryPath)

	repo, err := git.PlainOpen(gconf.RepositoryPath)
	if err != nil {
		return nil, fmt.Errorf("Git 저장소를 찾을 수 없습니다: %w\n\nGit 저장소가 필요한 기능입니다. Git 저장소를 초기화하거나 올바른 경로를 설정해주세요.", err)
	}

	headHash, err := repo.Head()
	if err != nil {
		return nil, fmt.Errorf("HEAD 정보를 가져올 수 없습니다: %w", err)
	}

	cIter, err := repo.Log(&git.LogOptions{From: headHash.Hash()})
	if err != nil {
		return nil, fmt.Errorf("커밋 로그를 가져올 수 없습니다: %w", err)
	}

	var data = []FCommit{}

	i := 0
	cIter.ForEach(func(c *object.Commit) error {
		h := c.Hash.String()
		data = append(data, FCommit{Hash: h[:gconf.GitConfig.HashLen], Message: c.Message})
		if i += 1; i >= gconf.GitConfig.CommitCount {
			return fmt.Errorf("done")
		}
		return nil
	})

	return data, nil
}

func AllLFSLocks() ([]FLFSLock, error) {
	jsonLocks, err := process.RunProcess(gconf.RepositoryPath,
		[]string{"git", "lfs", "locks", "--json"})
	if err != nil {
		// Git 저장소가 없거나 Git 명령어 실패 시 사용자 친화적인 에러 메시지 반환
		return nil, fmt.Errorf("Git 저장소를 찾을 수 없거나 LFS 잠금 정보를 가져올 수 없습니다: %w\n\nGit 저장소가 필요한 기능입니다. Git 저장소를 초기화하거나 올바른 경로를 설정해주세요.", err)
	}

	locks := []FLFSLock{}
	err = json.Unmarshal(jsonLocks, &locks)
	if err != nil {
		return nil, fmt.Errorf("LFS 잠금 정보를 파싱할 수 없습니다: %w", err)
	}

	return locks, nil
}

func User() (string, error) {
	user, err := process.RunProcess(gconf.RepositoryPath,
		[]string{"git", "config", "--global", "user.name"})
	if err != nil {
		// Git 사용자 정보를 가져올 수 없을 때 사용자 친화적인 에러 메시지 반환
		return "", fmt.Errorf("Git 사용자 정보를 가져올 수 없습니다: %w\n\nGit 저장소가 필요한 기능입니다. Git 저장소를 초기화하거나 올바른 경로를 설정해주세요.", err)
	}

	return strings.TrimSpace(string(user)), nil
}

func UnlockLFS(lock FLFSLock, force bool) error {
	args := []string{"git", "lfs", "unlock"}
	if force {
		args = append(args, "--force")
	}

	args = append(args, "--id", lock.Id)

	_, err := process.RunProcess(gconf.RepositoryPath, args)
	if err != nil {
		// Git 저장소가 없거나 LFS 잠금 해제 실패 시 사용자 친화적인 에러 메시지 반환
		return fmt.Errorf("LFS 잠금을 해제할 수 없습니다: %w\n\nGit 저장소가 필요한 기능입니다. Git 저장소를 초기화하거나 올바른 경로를 설정해주세요.", err)
	}

	return nil
}
