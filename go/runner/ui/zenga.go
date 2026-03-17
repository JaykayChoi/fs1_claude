package ui

import (
	"fs1/runner/gitop"

	"fyne.io/fyne/v2"
	"fyne.io/fyne/v2/container"
	"fyne.io/fyne/v2/widget"
)

type FZengaContent struct {
	content     *fyne.Container
	gitHashList *widget.List
	commits     []gitop.FCommit
}

func (this *FZengaContent) Content() *fyne.Container {
	return this.content
}

func (this *FZengaContent) RefreshContent() {
	commits, err := gitop.RecentCommits()
	if err != nil {
		GMainWin.Warn(err, nil)
		this.commits = []gitop.FCommit{}
	} else {
		this.commits = commits
	}
	this.gitHashList.Refresh()
}

func (this *FZengaContent) SetContent() error {
	this.commits, _ = gitop.RecentCommits() // 초기화 시 에러는 무시

	this.gitHashList = widget.NewList(
		func() int {
			return len(this.commits)
		},
		func() fyne.CanvasObject {
			return widget.NewLabel("template")
		},
		func(i widget.ListItemID, o fyne.CanvasObject) {
			if i < len(this.commits) {
				o.(*widget.Label).SetText(this.commits[i].String())
			}
		})

	refreshButton := widget.NewButton("갱신", func() {
		this.RefreshContent()
	})

	topMenu := container.NewHBox(refreshButton)

	this.content = container.NewBorder(topMenu, nil, nil, nil, this.gitHashList)
	return nil
}

func (this *FZengaContent) Cleanup() {
}

func CreateZengaContent(mainWindow *FMainWindow) *FZengaContent {

	return &FZengaContent{
		content:     nil,
		gitHashList: nil,
	}
}
