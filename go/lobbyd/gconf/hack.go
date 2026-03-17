package gconf

import (
	"fmt"
	"fs1/cms"
	"fs1/common/config"
	"fs1/common/num"
	"fs1/common/zapper"
)

type FAntiHack struct {
	DetectEnabled      bool
	PunishEnabled      bool
	DevAccountExcluded bool
	Ranking            [cms.RankingTypeMax]FAntiHackRanking
}

type FAntiHackRanking struct {
	GrayVal     float64
	BlackVal    float64
	IsAscending bool
	IsSet       bool

	detectDisabled bool
}

var AntiHack FAntiHack

var requiredAntiHackRanking = []cms.ERankingType{
	cms.RankingTypeStage,
	cms.RankingTypeAntMagic,
	cms.RankingTypeAntPhysical,
	cms.RankingTypeEventDg1,
	cms.RankingTypeEventDg2,
	cms.RankingTypeDgMain1,
	cms.RankingTypeDgMain2,
}

func loadAntiHack() error {
	if !config.IsSet("antiHack.detectEnabled") || !config.IsSet("antiHack.punishEnabled") {
		return fmt.Errorf("antiHack.detectEnabled or punishEnabled is not set")
	}
	if !config.IsSet("antiHack.devAccountExcluded") {
		return fmt.Errorf("antiHack.devAccountExcluded is not set")
	}

	AntiHack.DetectEnabled = config.GetBool("antiHack.detectEnabled")
	AntiHack.PunishEnabled = config.GetBool("antiHack.punishEnabled")
	AntiHack.DevAccountExcluded = config.GetBool("antiHack.devAccountExcluded")

	for rankingType := range cms.RankingTypeMax {
		key := fmt.Sprintf("antiHack.ranking.%s", rankingType.String())
		cfg := config.Sub(key)
		if cfg == nil {
			continue
		}

		if !cfg.IsSet("grayValue") || !cfg.IsSet("blackValue") {
			return fmt.Errorf("%s greyValue or blackValue is not set", key)
		}

		if !cfg.IsSet("isAscending") {
			return fmt.Errorf("%s isAscending is not set", key)
		}

		// Read as string and parse to handle comma-separated currency format
		grayValueStr := cfg.GetString("grayValue")
		blackValueStr := cfg.GetString("blackValue")

		grayValue, err := num.FromCurrencyToFloat64(grayValueStr)
		if err != nil {
			return fmt.Errorf("%s grayValue parsing error: %v", key, err)
		}

		blackValue, err := num.FromCurrencyToFloat64(blackValueStr)
		if err != nil {
			return fmt.Errorf("%s blackValue parsing error: %v", key, err)
		}

		AntiHack.Ranking[rankingType].GrayVal = grayValue
		AntiHack.Ranking[rankingType].BlackVal = blackValue
		AntiHack.Ranking[rankingType].IsAscending = cfg.GetBool("isAscending")
		AntiHack.Ranking[rankingType].IsSet = true

		if cfg.IsSet("detectDisabled") {
			AntiHack.Ranking[rankingType].detectDisabled = cfg.GetBool("detectDisabled")
		}
	}

	for _, rankingType := range requiredAntiHackRanking {
		if err := validateAntiHackRanking(rankingType); err != nil {
			return fmt.Errorf("antiHack.ranking.%s is not valid: %w", rankingType.String(), err)
		}
	}

	for rtype := range cms.RankingTypeMax {
		if AntiHack.Ranking[rtype].detectDisabled {
			AntiHack.Ranking[rtype].IsSet = false
			zapper.Info("Disabled AntiHack ranking detection", "RankingType", rtype.String())
		}
	}

	return nil
}

func validateAntiHackRanking(rankingType cms.ERankingType) error {
	target := &AntiHack.Ranking[rankingType]

	if !target.IsSet {
		return fmt.Errorf("antiHack.ranking.%s is not set", rankingType.String())
	}

	if target.GrayVal <= 0 || target.BlackVal <= 0 {
		return fmt.Errorf("grayValue and blackValue must be greater than 0")
	}

	if target.IsAscending {
		if target.GrayVal >= target.BlackVal {
			return fmt.Errorf("grayValue must be less than blackValue for ascending")
		}
	} else {
		if target.GrayVal <= target.BlackVal {
			return fmt.Errorf("grayValue must be greater than blackValue for descending")
		}
	}

	return nil
}
