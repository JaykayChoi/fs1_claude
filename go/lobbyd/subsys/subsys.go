package subsys

import (
	"fs1/lobbyd/subsys/admob"
	"fs1/lobbyd/subsys/apple"
	"fs1/lobbyd/subsys/galaxystore"
	"fs1/lobbyd/subsys/google"
	"fs1/lobbyd/subsys/notifier"
	"fs1/lobbyd/subsys/onestore"
	"fs1/lobbyd/subsys/selfjwt"
)

// Init initializes all subsystems.
func Init() error {
	if err := selfjwt.Init(); err != nil {
		return err
	}

	if err := notifier.Init(); err != nil {
		return err
	}

	if err := admob.Init(); err != nil {
		return err
	}

	if err := apple.Init(); err != nil {
		return err
	}

	if err := google.Init(); err != nil {
		return err
	}

	if err := onestore.Init(); err != nil {
		return err
	}

	if err := galaxystore.Init(); err != nil {
		return err
	}

	// FS1: gemini.Init 주석 처리됨 (gemini 패키지 전체 주석 처리)
	// if err := gemini.Init(); err != nil {
	// 	return err
	// }

	return nil
}
