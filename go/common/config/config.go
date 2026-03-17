package config

import (
	"fmt"
	"log"
	"os"
	"strings"

	"github.com/spf13/viper"
)

const (
	EnvKey            = "GORUN_ENV"
	EnvProductionVal  = "production"
	EnvDevelopmentVal = "development"
)

var gProduction bool

// GetGonEnv returns service environment of production or development
func GetRunEnv() string {
	if gProduction {
		return EnvProductionVal
	}
	return EnvDevelopmentVal
}

// IsDevelopment returns true in development environment
func IsDevelopment() bool {
	return !gProduction
}

// IsProduction returns true in production environment
func IsProduction() bool {
	return gProduction
}

// Init reads config files in the specified folders
// if empty, from ./config
func Init(envPrefix string, configFolders ...string) error {
	initMinimum(envPrefix)

	if len(configFolders) > 0 {
		for _, folder := range configFolders {
			viper.AddConfigPath(folder)
		}
	} else {
		viper.AddConfigPath("./config")
	}

	// default
	viper.SetConfigName("default")
	err := viper.ReadInConfig()
	if err != nil {
		return fmt.Errorf("failed to read: %w", err)
	}

	applied := []string{"default"}

	// development or production
	if applied, err = mergeConfigIfExist(GetRunEnv(), applied); err != nil {
		return err
	}

	// local
	if applied, err = mergeConfigIfExist("local", applied); err != nil {
		return err
	}

	log.Println("Load config:", strings.Join(applied, " -> "))
	return nil
}

// InitMinimum is for testing
func initMinimum(envPrefix string) {
	switch strings.ToLower(os.Getenv(EnvKey)) {
	case "development":
		gProduction = false
	case "production":
		gProduction = true
	default:
		gProduction = false
	}

	// setup for environment variables
	viper.SetEnvPrefix(envPrefix)
	viper.AutomaticEnv()
	viper.SetEnvKeyReplacer(strings.NewReplacer(".", "_"))
}

func mergeConfigIfExist(name string, applied []string) ([]string, error) {
	viper.SetConfigName(name)
	err := viper.MergeInConfig()
	if err == nil {
		return append(applied, name), nil
	}

	if _, ok := err.(viper.ConfigFileNotFoundError); !ok {
		return applied, err
	}

	return applied, nil
}
