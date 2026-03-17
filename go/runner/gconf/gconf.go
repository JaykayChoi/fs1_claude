package gconf

import (
	"fs1/common/config"
	"os"
	"path"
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
