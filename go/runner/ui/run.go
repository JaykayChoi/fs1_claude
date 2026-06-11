package ui

import (
	"fmt"
	"fs1/common/zapper"
	"fs1/runner/process"
	"fs1/runner/yml"
	"strings"
	"sync"
	"time"

	"fyne.io/fyne/v2"
	"fyne.io/fyne/v2/container"
	"fyne.io/fyne/v2/widget"
)

type FRunHistory struct {
	Name        string
	Dir         string
	Args        []string
	Process     *process.FProcess
	statusLabel *widget.Label // updated by ticker to reflect process state
}

type FRunTabContent struct {
	content       *container.Split
	historyBox    *fyne.Container // VBox holding one item per run
	historyScroll *container.Scroll
	mu            sync.Mutex    // guards history slice; never held across Fyne calls
	history       []FRunHistory
	running       bool         // set by FMainWindow.RunCmd/RunBat; unused internally
	tickerDone    chan struct{} // closed by Cleanup to stop the status ticker goroutine
}

func (this *FRunTabContent) Content() *container.Split {
	return this.content
}

func (this *FRunTabContent) RunCmd(name string, wait bool, dir string, args []string,
	callback process.FOnFinished) {

	p, err := process.CreateProcess(wait, dir, args, callback)
	if err != nil {
		return
	}

	statusLabel := widget.NewLabel("⏳")
	h := FRunHistory{
		Name:        name,
		Dir:         dir,
		Args:        args,
		Process:     p,
		statusLabel: statusLabel,
	}

	killBtn := widget.NewButton("Kill", func() {
		zapper.Debug("Kill process...", "pid", p.PID())
		p.Kill()
	})
	logBtn := widget.NewButton("log", func() {
		p.ShowLog()
	})
	// Truncate the dir+args label so long paths don't wrap and expand the item height.
	dirLabel := widget.NewLabel(fmt.Sprintf("%s> %s", h.Dir, strings.Join(h.Args, " ")))
	dirLabel.Truncation = fyne.TextTruncateEllipsis
	item := container.NewBorder(
		widget.NewLabel(name),
		dirLabel,
		killBtn,
		logBtn,
		statusLabel)

	// Update history under lock; capture how many entries to trim so that the
	// matching VBox trim (below) uses the same count without holding the lock
	// across Fyne calls.
	this.mu.Lock()
	this.history = append(this.history, h)
	removed := 0
	if len(this.history) > 50 {
		removed = len(this.history) - 50
		this.history = this.history[removed:]
	}
	this.mu.Unlock()

	// Trim the VBox to match the history trim, then add the new item.
	// Doing both here (same goroutine, no other goroutine mutates historyBox)
	// keeps the two collections in sync.
	if removed > 0 {
		this.historyBox.Objects = this.historyBox.Objects[removed:]
		this.historyBox.Refresh()
	}
	this.historyBox.Add(item)
	// VScroll.ScrollToBottom reads Content.MinSize() synchronously after Add,
	// so the new item is already included — no async resize race like widget.List.
	this.historyScroll.ScrollToBottom()
}

// RunBat delegates to ShowBatStatusDialog. ymlFile is forwarded from RunBatDialog
// so the status dialog reloads the correct yml for per-command execution.
func (this *FRunTabContent) RunBat(ymlFile, bat string, cmds []string) {
	ShowBatStatusDialog(ymlFile, bat, cmds)
}

func (this *FRunTabContent) SetContent() error {
	this.historyBox = container.NewVBox()
	this.historyScroll = container.NewVScroll(this.historyBox)

	ymlFiles, err := yml.YmlFiles()
	if err != nil {
		return GMainWin.Fatal(err)
	}

	zapper.Debug("YML loading info:", "ymlFiles", ymlFiles)

	// Build one AppTab per yml file found in ./cmd/.
	// Each tab owns its own cmd/bat lists so switching tabs never reloads data.
	var tabItems []*container.TabItem
	for _, ymlFile := range ymlFiles {
		ymlContent, err := yml.LoadYmlFile(ymlFile)
		if err != nil {
			return GMainWin.Fatal(err)
		}

		bats := ymlContent.BatList()
		cmds := ymlContent.CmdList()
		capturedYml := ymlFile // one capture per loop iteration

		batList := widget.NewList(
			func() int { return len(bats) },
			func() fyne.CanvasObject {
				return widget.NewButton("Bat", nil)
			},
			func(i widget.ListItemID, o fyne.CanvasObject) {
				bb := o.(*widget.Button)
				bb.SetText(bats[i])
				bb.OnTapped = func() {
					RunBatDialog(capturedYml, bats[i])
				}
			})

		cmdList := widget.NewList(
			func() int { return len(cmds) },
			func() fyne.CanvasObject {
				return widget.NewButton("Cmd", nil)
			},
			func(i widget.ListItemID, o fyne.CanvasObject) {
				cb := o.(*widget.Button)
				cb.SetText(cmds[i])
				cb.OnTapped = func() {
					RunCmdDialog(capturedYml, cmds[i])
				}
			})

		tabName := strings.TrimSuffix(ymlFile, ".yml")
		tabContent := container.NewVSplit(
			container.NewBorder(widget.NewLabel("cmds"), nil, nil, nil, cmdList),
			container.NewBorder(widget.NewLabel("bats"), nil, nil, nil, batList),
		)
		tabItems = append(tabItems, container.NewTabItem(tabName, tabContent))
	}

	tabs := container.NewAppTabs(tabItems...)

	this.content = container.NewHSplit(tabs, this.historyScroll)

	this.tickerDone = make(chan struct{})
	go func() {
		// Snapshot label+process pairs under mu to avoid racing with RunCmd's
		// append/reslice. SetText is called outside the lock so Fyne's own
		// internal locking isn't nested inside mu.
		type entry struct {
			label   *widget.Label
			process *process.FProcess
		}
		ticker := time.NewTicker(1 * time.Second)
		defer ticker.Stop()
		for {
			select {
			case <-this.tickerDone:
				return
			case <-ticker.C:
				this.mu.Lock()
				snapshot := make([]entry, 0, len(this.history))
				for _, h := range this.history {
					if h.statusLabel != nil && h.Process != nil {
						snapshot = append(snapshot, entry{h.statusLabel, h.Process})
					}
				}
				this.mu.Unlock()

				for _, e := range snapshot {
					if e.process.IsFinished() {
						if e.process.IsExitSuccess() {
							e.label.SetText("✅")
						} else {
							e.label.SetText("❌")
						}
					}
				}
			}
		}
	}()

	return nil
}

func (this *FRunTabContent) Cleanup() {
	if this.tickerDone != nil {
		close(this.tickerDone)
	}
}

func CreateRunContent(mainWindow *FMainWindow) *FRunTabContent {
	return &FRunTabContent{}
}
