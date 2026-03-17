package gconf

import (
	"fmt"
	"fs1/common/config"
	"strings"
	"time"
)

type FRanking struct {
	Name                 string
	RefreshInterval      time.Duration
	BreakTieWithinRank   int
	ReloadWredisMode     EReloadRankingMode
	ThresholdToRemoveOld int
	DebugLogEnabled      bool
}

var AdvRanking FRanking
var AntRanking FRanking
var DgMainRanking FRanking
var FestivalRanking FRanking
var EventRanking FRanking
var ClusterRanking FRanking

func loadRanking() error {
	if err := loadEntry("ranking.adv", &AdvRanking); err != nil {
		return err
	}

	if err := loadEntry("ranking.ant", &AntRanking); err != nil {
		return err
	}

	if err := loadEntry("ranking.dg_main", &DgMainRanking); err != nil {
		return err
	}

	if err := loadEntry("ranking.festival", &FestivalRanking); err != nil {
		return err
	}

	if err := loadEntry("ranking.event", &EventRanking); err != nil {
		return err
	}

	if err := loadEntry("ranking.cluster", &ClusterRanking); err != nil {
		return err
	}

	return nil
}

func loadEntry(key string, dst *FRanking) error {
	cfg := config.Sub(key)
	if cfg == nil {
		return fmt.Errorf("config not found: %s", key)
	}

	refreshIntervalSec := cfg.GetInt("refreshIntervalSec")
	if err := validateRefreshIntervalSec(refreshIntervalSec); err != nil {
		return err
	}

	dst.Name = strings.Split(key, ".")[1]
	dst.RefreshInterval = time.Second * time.Duration(refreshIntervalSec)
	dst.BreakTieWithinRank = cfg.GetInt("breakTieWithinRank")
	dst.ThresholdToRemoveOld = cfg.GetInt("thresholdToRemoveOld")
	dst.DebugLogEnabled = cfg.GetBool("debugLogEnabled")

	if cfg.IsSet("reloadWredisMode") {
		var err error
		dst.ReloadWredisMode, err = toReloadRankingMode(cfg.GetString("reloadWredisMode"))
		if err != nil {
			return err
		}
	} else {
		dst.ReloadWredisMode = ReloadRankingDisabled
	}

	return nil
}

func validateRefreshIntervalSec(intervalSec int) error {
	if 3600%intervalSec != 0 {
		return fmt.Errorf("refreshIntervalSec must be divisor of 3600: %d", intervalSec)
	}
	return nil
}
