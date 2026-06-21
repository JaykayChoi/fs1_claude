package gconf

import (
	"fmt"
	"fs1/common/config"
	"os"
	"path"
	"path/filepath"
	"strconv"
	"strings"
	"time"
)

type FGitConfig struct {
	PublicKeyPath  string
	PrivateKeyPath string
	CommitCount    int
	HashLen        int
}

const AppName string = "runner"
const AppShortName string = "RN"

var RunEnv string
var GitConfig FGitConfig
var RepositoryPath string

var YmlPath string
var YmlDefault string

var RunLogPath string
var CleanOnStart bool

var Paths map[string]string
var Strs map[string]string

// BuildDateTag is computed once per bat/cmd run: "YYMMDD-NN" where NN is the next
// available sequence for today across all platform subdirs of downloadsbasepath.
var BuildDateTag string

// ComputeBuildDateTag scans each immediate subdirectory of basePath for folders
// named "YYMMDD-NN" matching today's date, finds the highest NN, and sets
// BuildDateTag to "YYMMDD-(max+1)". Safe to call multiple times; overwrites each time.
func ComputeBuildDateTag(basePath string) {
	today := time.Now().Format("060102")
	pattern := today + "-"
	maxN := 0

	platformDirs, _ := os.ReadDir(basePath)
	for _, pd := range platformDirs {
		if !pd.IsDir() {
			continue
		}
		dateDirs, _ := os.ReadDir(filepath.Join(basePath, pd.Name()))
		for _, dd := range dateDirs {
			if !dd.IsDir() {
				continue
			}
			name := dd.Name()
			if strings.HasPrefix(name, pattern) {
				n, err := strconv.Atoi(name[len(pattern):])
				if err == nil && n > maxN {
					maxN = n
				}
			}
		}
	}
	BuildDateTag = fmt.Sprintf("%s-%02d", today, maxN+1)
}

func InitAfterApp() error {

	RunEnv = config.GetRunEnv()

	RepositoryPath = config.GetString("repositoryPath")

	GitConfigSub := config.Sub("git")
	GitConfig.PublicKeyPath = GitConfigSub.GetString("publicKeyPath")
	GitConfig.PrivateKeyPath = GitConfigSub.GetString("privateKeyPath")
	homeDir, err := os.UserHomeDir()
	if err == nil {
		GitConfig.PublicKeyPath = path.Join(homeDir, ".ssh", "id_rsa.pub")
		GitConfig.PrivateKeyPath = path.Join(homeDir, ".ssh", "id_rsa")
	}
	GitConfig.CommitCount = GitConfigSub.GetInt("commitCount")
	GitConfig.HashLen = GitConfigSub.GetInt("hashLen")

	YmlPath = config.GetString("yml.path")
	YmlDefault = config.GetString("yml.default")

	RunLogPath = config.GetString("run.logPath")
	CleanOnStart = config.GetBool("run.cleanOnStart")

	paths := config.GetStringMap("paths")
	Paths = make(map[string]string)
	for k, v := range paths {
		Paths[k] = v.(string)
	}

	strs := config.GetStringMap("strs")
	Strs = make(map[string]string)
	for k, v := range strs {
		Strs[k] = v.(string)
	}

	return nil
}
