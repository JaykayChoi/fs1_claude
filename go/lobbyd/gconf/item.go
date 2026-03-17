package gconf

import (
	"fmt"
	"fs1/cms"
	"fs1/common/config"
	"fs1/common/zapper"
)

type FItem struct {
	Row    *cms.FItemRow
	Amount int
}

type fLogItem struct {
	No     cms.FItemNo
	Name   string
	Amount int
}

var HeroInitialItems = []FItem{}

func loadHeroInitialItems() error {
	isEnabled := config.GetBool("heroInitialItems.enabled")
	if !isEnabled {
		zapper.Debug("Hero initial items", "Enabled", false)
		return nil
	}

	cfg := config.Get("heroInitialItems.items")
	if cfg == nil {
		return fmt.Errorf("config heroInitialItems not found")
	}

	items, ok := cfg.([]interface{})
	if !ok {
		return fmt.Errorf("config heroInitialItems not an array")
	}

	for _, item := range items {
		// Assuming each item is a map with "no" and "amount" keys
		itemMap, ok := item.(map[string]interface{})
		if !ok {
			return fmt.Errorf("config heroInitialItems item not a map")
		}

		no, ok := itemMap["no"].(int)
		if !ok {
			return fmt.Errorf("config heroInitialItems item no not an int")
		}

		amount, ok := itemMap["amount"].(int)
		if !ok {
			return fmt.Errorf("config heroInitialItems item amount not an int")
		}

		row := cms.Item[cms.FItemNo(no)]
		if row == nil {
			return fmt.Errorf("config heroInitialItems item no %d not found", no)
		}

		HeroInitialItems = append(HeroInitialItems, FItem{Row: row, Amount: amount})
	}

	logItems := make([]fLogItem, len(HeroInitialItems))
	for i := range HeroInitialItems {
		logItems[i] = fLogItem{
			No:     HeroInitialItems[i].Row.No,
			Name:   HeroInitialItems[i].Row.Name,
			Amount: HeroInitialItems[i].Amount,
		}
	}

	zapper.Info("Hero initial items", "Enabled", true,
		"Count", len(HeroInitialItems), "Items", logItems)

	return nil
}
