package ui

import (
	"cmp"
	"fmt"
	"fs1/runner/gitop"
	"slices"

	"fyne.io/fyne/v2"
	"fyne.io/fyne/v2/container"
	"fyne.io/fyne/v2/widget"
	"golang.org/x/text/language"
	"golang.org/x/text/search"
)

const (
	SearchID = iota
	SearchUser
	SearchPath
	SearchLockedAt
)

const (
	SortAsc = iota
	SortDesc
)

type FUnlockContent struct {
	content       *fyne.Container
	showAll       bool
	items         []fUnlockItem
	curLocks      []gitop.FLFSLock
	curUser       string
	searchKeyword string
	searchField   int
	sortRule      int
	lockList      *widget.List
}

func (this *FUnlockContent) RefreshGitLFS() error {
	locks, err := gitop.AllLFSLocks()
	if err != nil {
		return err
	}

	user, err := gitop.User()
	if err != nil {
		return err
	}

	this.curLocks = locks
	this.curUser = user
	return nil
}

func (this *FUnlockContent) RefreshContent(refreshLockList bool) {
	if refreshLockList {
		err := this.RefreshGitLFS()
		if err != nil {
			// Git 저장소 관련 에러가 발생해도 프로그램이 계속 실행되도록 함
			// 대신 사용자에게 경고 메시지를 표시하고 빈 리스트 사용
			GMainWin.Warn(err, nil)
			this.curLocks = []gitop.FLFSLock{}
			this.curUser = ""
		}
	}

	this.RefreshItems()
	this.lockList.Refresh()
}

func (this *FUnlockContent) RefreshItems() {
	this.items = []fUnlockItem{}
	for _, lock := range this.curLocks {
		if !this.showAll && lock.Owner.Name != this.curUser {
			continue
		}

		if this.searchKeyword != "" {
			source := func(lock *gitop.FLFSLock) string {
				switch this.searchField {
				case SearchID:
					return lock.Id
				case SearchUser:
					return lock.Owner.Name
				case SearchPath:
					return lock.Path
				case SearchLockedAt:
					return lock.LockedAt
				}
				return ""
			}(&lock)
			s, e := search.New(language.English, search.IgnoreCase).IndexString(source, this.searchKeyword)
			if s == -1 && e == -1 {
				continue
			}
		}

		this.items = append(this.items, fUnlockItem{
			unlock: false,
			item:   lock,
		})
	}

	slices.SortFunc(this.items, func(a, b fUnlockItem) int {
		return a.Compare(this.sortRule, this.searchField, b)
	})
}

type fUnlockItem struct {
	unlock bool
	item   gitop.FLFSLock
}

func (this *fUnlockItem) Compare(sortRule int, searchField int, other fUnlockItem) int {
	switch searchField {
	case SearchID:
		if sortRule == SortAsc {
			return cmp.Compare(this.item.Id, other.item.Id)
		} else {
			return -cmp.Compare(this.item.Id, other.item.Id)
		}
	case SearchUser:
		if sortRule == SortAsc {
			return cmp.Compare(this.item.Owner.Name, other.item.Owner.Name)
		} else {
			return -cmp.Compare(this.item.Owner.Name, other.item.Owner.Name)
		}
	case SearchPath:
		if sortRule == SortAsc {
			return cmp.Compare(this.item.Path, other.item.Path)
		} else {
			return -cmp.Compare(this.item.Path, other.item.Path)
		}
	case SearchLockedAt:
		if sortRule == SortAsc {
			return cmp.Compare(this.item.LockedAt, other.item.LockedAt)
		} else {
			return -cmp.Compare(this.item.LockedAt, other.item.LockedAt)
		}
	}

	return 0
}

func (this *FUnlockContent) Content() *fyne.Container {
	return this.content
}

func (this *FUnlockContent) SetContent() error {
	_ = this.RefreshGitLFS() // 초기화 시 에러는 무시 (Git이 없어도 러너 실행 가능하게)

	this.RefreshItems()

	this.lockList = widget.NewList(
		func() int {
			return len(this.items)
		},
		func() fyne.CanvasObject {
			button := widget.NewCheck("", func(c bool) {})
			path := widget.NewLabel("")
			lockedAt := widget.NewLabel("")
			return container.NewHBox(button, path, lockedAt)
		},
		func(i widget.ListItemID, o fyne.CanvasObject) {
			c := o.(*fyne.Container)
			b := c.Objects[0].(*widget.Check)
			p := c.Objects[1].(*widget.Label)
			l := c.Objects[2].(*widget.Label)

			it := this.items[i].item
			b.SetChecked(this.items[i].unlock)
			b.OnChanged = func(c bool) {
				this.items[i].unlock = c
			}
			b.SetText(fmt.Sprintf("%s %s", it.Id, it.Owner.Name))
			p.SetText(it.Path)
			l.SetText(it.LockedAt)
		})
	refreshButton := widget.NewButton("갱신", func() {
		this.RefreshContent(true)
	})

	selectAllButton := widget.NewButton("전체 선택", func() {
		for i := range this.items {
			this.items[i].unlock = true
		}
		this.lockList.Refresh()
	})

	unlockButton := widget.NewButton("잠금 해제", func() {
		// Modal dialog until unlock is done
		unlocks := []gitop.FLFSLock{}
		for _, item := range this.items {
			if item.unlock {
				unlocks = append(unlocks, item.item)
			}
		}
		ShowUnlockStatusDialog(unlocks, this.showAll)
	})

	showAllCheck := widget.NewCheck("모두 보기", func(b bool) {
		this.showAll = b
		this.RefreshContent(false)
	})

	sortRule := widget.NewSelect([]string{"ID", "사용자", "경로", "잠금 시간"}, func(s string) {
		switch s {
		case "ID":
			this.searchField = SearchID
		case "사용자":
			this.searchField = SearchUser
		case "경로":
			this.searchField = SearchPath
		case "잠금 시간":
			this.searchField = SearchLockedAt
		}

		this.RefreshContent(false)
	})
	sortRule.SetSelectedIndex(2)

	sortAsc := widget.NewSelect([]string{"오름차순", "내림차순"}, func(s string) {
		switch s {
		case "오름차순":
			this.sortRule = SortAsc
		case "내림차순":
			this.sortRule = SortDesc
		}

		this.RefreshContent(false)
	})
	sortAsc.SetSelectedIndex(0)

	searchEntry := widget.NewEntry()
	searchEntry.SetPlaceHolder("검색")
	searchEntry.Resize(fyne.NewSize(200, 30))
	searchEntry.OnChanged = func(s string) {
		this.searchKeyword = s
		this.RefreshContent(false)
	}

	topMenu := container.NewBorder(
		nil, nil,
		container.NewHBox(refreshButton, selectAllButton),
		nil,
		container.NewBorder(nil, nil, unlockButton, nil,
			container.NewBorder(nil, nil, showAllCheck, nil,
				container.NewBorder(nil, nil, sortRule, nil,
					container.NewBorder(nil, nil, sortAsc, nil, searchEntry),
				),
			),
		),
	)

	this.content = container.NewBorder(
		topMenu,
		nil, nil, nil,
		this.lockList)

	return nil
}

func (this *FUnlockContent) Cleanup() {
}

func CreateUnlockContent(mainWindow *FMainWindow) *FUnlockContent {
	return &FUnlockContent{
		showAll:       false,
		content:       nil,
		searchKeyword: "",
		searchField:   SearchPath,
		sortRule:      SortAsc,
	}
}
