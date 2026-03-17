package config

import (
	"fmt"
)

type FAntiSpamEntry struct {
	Path     string
	Interval int32
}

func LoadAntiSpamLog(root string) ([]FAntiSpamEntry, []FAntiSpamEntry, error) {
	globalAntiSpamLog := make([]FAntiSpamEntry, 0)
	sessionAntiSpamLog := make([]FAntiSpamEntry, 0)

	isEnabled := GetBool(root + ".antiSpamLog.enabled")
	if !isEnabled {
		return globalAntiSpamLog, sessionAntiSpamLog, nil
	}

	cfg := Get(root + ".antiSpamLog.urls")
	if cfg == nil {
		return globalAntiSpamLog, sessionAntiSpamLog, fmt.Errorf("config AntiSpamLog not found")
	}

	urls, ok := cfg.([]interface{})
	if !ok {
		return globalAntiSpamLog, sessionAntiSpamLog, fmt.Errorf("config AntiSpamLog not an array")
	}

	paths := make([]string, 0)

	for _, url := range urls {
		urlMap, ok := url.(map[string]interface{})
		if !ok {
			return globalAntiSpamLog, sessionAntiSpamLog, fmt.Errorf("config AntiSpamLog url is not a map")
		}

		path, ok := urlMap["path"].(string)
		if !ok {
			return globalAntiSpamLog, sessionAntiSpamLog, fmt.Errorf("config AntiSpamLog url.path is not a string")
		}

		scope, ok := urlMap["scope"].(string)
		if !ok {
			return globalAntiSpamLog, sessionAntiSpamLog, fmt.Errorf("config AntiSpamLog url.scope is not a string")
		}

		intervalCount, ok := urlMap["intervalcount"].(int)
		if !ok {
			return globalAntiSpamLog, sessionAntiSpamLog, fmt.Errorf("config AntiSpamLog url.intervalCount is not an int")
		}

		entry := FAntiSpamEntry{
			Path:     path,
			Interval: int32(intervalCount),
		}

		switch scope {
		case "global":
			globalAntiSpamLog = append(globalAntiSpamLog, entry)
		case "session":
			sessionAntiSpamLog = append(sessionAntiSpamLog, entry)
		default:
			return globalAntiSpamLog, sessionAntiSpamLog, fmt.Errorf("config AntiSpamLog url.scope is invalid")
		}

		paths = append(paths, path)
	}

	return globalAntiSpamLog, sessionAntiSpamLog, nil
}
