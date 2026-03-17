package ui

import (
	"fmt"
	"fs1/common/zapper"
	"fs1/runner/gconf"
	"fs1/runner/process"
	"fs1/runner/yml"
	"strings"
	"time"

	"fyne.io/fyne/v2"
	"fyne.io/fyne/v2/container"
	"fyne.io/fyne/v2/widget"
)

type FRunHistory struct {
	Name    string
	Dir     string
	Args    []string
	Process *process.FProcess
}

type FRunTabContent struct {
	content     *container.Split
	ymlSelect   *widget.Select
	cmdList     *widget.List
	batList     *widget.List
	cmds        []string
	bats        []string
	historyList *widget.List
	history     []FRunHistory
	running     bool
	ticker      *time.Ticker
}

func (this *FRunTabContent) Content() *container.Split {
	return this.content
}

func (this *FRunTabContent) OnYmlSelected(ymlFile string) {
	zapper.Debug("Selected yml file...", "ymlFile", ymlFile)

	ymlContent, err := yml.LoadYmlFile(ymlFile)
	if err != nil {
		GMainWin.Fatal(err)
		return
	}

	this.bats = ymlContent.BatList()
	this.cmds = ymlContent.CmdList()

	this.batList.Refresh()
	this.cmdList.Refresh()
}

func (this *FRunTabContent) ConfirmCmd(cmd string) {
	RunCmdDialog(this.ymlSelect.Selected, cmd)
}

func (this *FRunTabContent) RunCmd(name string, wait bool, dir string, args []string,
	callback process.FOnFinished) {

	p, err := process.CreateProcess(wait, dir, args, callback)
	if err != nil {
		return
	}

	this.history = append(this.history, FRunHistory{
		Name:    name,
		Dir:     dir,
		Args:    args,
		Process: p})
	this.historyList.Refresh()
	this.historyList.ScrollToBottom()
}

func (this *FRunTabContent) RunBat(bat string, cmds []string) {
	ShowBatStatusDialog(this.ymlSelect.Selected, bat, cmds)
}

func (this *FRunTabContent) SetContent() error {
	this.historyList = widget.NewList(
		func() int {
			return len(this.history)
		},
		func() fyne.CanvasObject {
			return container.NewBorder(
				widget.NewLabel("Running"),
				widget.NewLabel("Dir"),
				widget.NewButton("Kill", nil),
				widget.NewButton("log", nil),
				widget.NewLabel("Args"))
		},
		func(i widget.ListItemID, o fyne.CanvasObject) {
			c := o.(*fyne.Container)
			h := this.history[i]

			// all
			if h.Process != nil && h.Process.IsFinished() {
				if h.Process.IsExitSuccess() {
					c.Objects[0].(*widget.Label).SetText("✅")
				} else {
					c.Objects[0].(*widget.Label).SetText("❌")
				}
			} else {
				c.Objects[0].(*widget.Label).SetText("⏳")
			}
			// top
			c.Objects[1].(*widget.Label).SetText(h.Name)
			// bottom
			c.Objects[2].(*widget.Label).SetText(fmt.Sprintf("%s> %s", h.Dir, strings.Join(h.Args, " ")))
			// left
			kbtn := c.Objects[3].(*widget.Button)
			kbtn.OnTapped = func() {
				zapper.Debug("Kill process...", "pid", this.history[i].Process.PID())
				h.Process.Kill()
			}
			// right
			lbtn := c.Objects[4].(*widget.Button)
			lbtn.OnTapped = func() {
				this.history[i].Process.ShowLog()
			}
		})

	ymlFiles, err := yml.YmlFiles()
	if err != nil {
		return GMainWin.Fatal(err)
	}

	ymlFileToLoad := gconf.YmlDefault
	ymlContent, err := yml.LoadYmlFile(ymlFileToLoad)
	if err != nil {
		return GMainWin.Fatal(err)
	}

	this.bats = ymlContent.BatList()
	this.cmds = ymlContent.CmdList()

	zapper.Debug("YML loading info:",
		"ymlContent", ymlContent,
		"bats", this.bats,
		"cmds", this.cmds,
		"ymlFiles", ymlFiles)
	this.batList = widget.NewList(
		func() int {
			return len(this.bats)
		},
		func() fyne.CanvasObject {
			b := widget.NewButton("Bat", nil)
			return b
		},
		func(i widget.ListItemID, o fyne.CanvasObject) {
			bb := o.(*widget.Button)
			bb.SetText(this.bats[i])
			bb.OnTapped = func() {
				RunBatDialog(this.ymlSelect.Selected, this.bats[i])
			}
		})
	this.cmdList = widget.NewList(
		func() int {
			return len(this.cmds)
		},
		func() fyne.CanvasObject {
			return widget.NewButton("Cmd", nil)
		},
		func(i widget.ListItemID, o fyne.CanvasObject) {
			cb := o.(*widget.Button)
			cb.SetText(this.cmds[i])
			cb.OnTapped = func() {
				this.ConfirmCmd(this.cmds[i])
			}
		})
	this.ymlSelect = widget.NewSelect(ymlFiles, func(selectedYml string) {
		this.OnYmlSelected(selectedYml)
	})
	this.ymlSelect.SetSelected(ymlFileToLoad)
	this.content = container.NewHSplit(
		container.NewBorder(
			this.ymlSelect, nil, nil, nil,
			container.NewVSplit(
				container.NewBorder(widget.NewLabel("cmds"), nil, nil, nil, this.cmdList),
				container.NewBorder(widget.NewLabel("bats"), nil, nil, nil, this.batList)),
		),
		this.historyList)

	go func() {
		ticker := time.NewTicker(1 * time.Second)
		defer ticker.Stop()
		for {
			select {
			case <-ticker.C:
				this.historyList.Refresh()
			}
		}
	}()

	return nil
}

func (this *FRunTabContent) Cleanup() {
	if this.ticker != nil {
		this.ticker.Stop()
	}
}

func CreateRunContent(mainWindow *FMainWindow) *FRunTabContent {

	return &FRunTabContent{
		content:   nil,
		history:   nil,
		ymlSelect: nil,
		batList:   nil,
		cmdList:   nil,
		cmds:      []string{},
		bats:      []string{},
	}
}
