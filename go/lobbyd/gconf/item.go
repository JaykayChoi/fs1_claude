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

var UserInitialItems = []FItem{}

func loadUserInitialItems() error {
	isEnabled := config.GetBool("userInitialItems.enabled")
	if !isEnabled {
		zapper.Debug("User initial items", "Enabled", false)
		return nil
	}

	cfg := config.Get("userInitialItems.items")
	if cfg == nil {
		return fmt.Errorf("config userInitialItems not found")
	}

	items, ok := cfg.([]interface{})
	if !ok {
		return fmt.Errorf("config userInitialItems not an array")
	}

	for _, item := range items {
		// Assuming each item is a map with "no" and "amount" keys
		itemMap, ok := item.(map[string]interface{})
		if !ok {
			return fmt.Errorf("config userInitialItems item not a map")
		}

		no, ok := itemMap["no"].(int)
		if !ok {
			return fmt.Errorf("config userInitialItems item no not an int")
		}

		amount, ok := itemMap["amount"].(int)
		if !ok {
			return fmt.Errorf("config userInitialItems item amount not an int")
		}

		row := cms.Item[cms.FItemNo(no)]
		if row == nil {
			return fmt.Errorf("config userInitialItems item no %d not found", no)
		}

		UserInitialItems = append(UserInitialItems, FItem{Row: row, Amount: amount})
	}

	logItems := make([]fLogItem, len(UserInitialItems))
	for i := range UserInitialItems {
		logItems[i] = fLogItem{
			No:     UserInitialItems[i].Row.No,
			Name:   UserInitialItems[i].Row.Name,
			Amount: UserInitialItems[i].Amount,
		}
	}

	zapper.Info("User initial items", "Enabled", true,
		"Count", len(UserInitialItems), "Items", logItems)

	return nil
}
