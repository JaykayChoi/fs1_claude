package cmd

import (
	"fmt"
	"time"
)

type ECmd uint16

const (
	CmdEnter ECmd = iota
	CmdDetail
	CmdQuit
	MaxCmd
)

var gStrsCmd = [...]string{
	"Enter",
	"Detail",
	"Quit",
}

func (this ECmd) String() string {
	if this >= 0 && this < MaxCmd {
		return gStrsCmd[this]
	}

	return fmt.Sprintf("ECmd(%d)", this)
}

func toCmd(str string) (ECmd, error) {
	for i, v := range gStrsCmd {
		if v == str {
			return ECmd(i), nil
		}
	}

	return 0, fmt.Errorf("no command: %v", str)
}

type FCmdWithArgs struct {
	Cmd        ECmd
	Args       []string
	IssuedTime time.Time
	ResCh      chan<- any
}

func Quit() *FCmdWithArgs {
	return &FCmdWithArgs{Cmd: CmdQuit, IssuedTime: time.Now()}
}

func Enter() *FCmdWithArgs {
	return &FCmdWithArgs{Cmd: CmdEnter, IssuedTime: time.Now()}
}

func Detail(resCh chan<- any) *FCmdWithArgs {
	return &FCmdWithArgs{Cmd: CmdDetail, IssuedTime: time.Now(), ResCh: resCh}
}
