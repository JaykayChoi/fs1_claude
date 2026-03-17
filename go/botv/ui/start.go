package ui

import (
	"fmt"
	"fs1/proto/botco"
	"strconv"

	"fyne.io/fyne/v2"
	"fyne.io/fyne/v2/container"
	"fyne.io/fyne/v2/data/validation"
	"fyne.io/fyne/v2/layout"
	"fyne.io/fyne/v2/theme"
	"fyne.io/fyne/v2/widget"
)

type fStartFlagsContainer struct {
	container *fyne.Container
	addr      *widget.Entry
	prefix    *widget.Entry
	count     *widget.Entry
}

func newStartFlagsContainer() *fStartFlagsContainer {
	startFlags := &fStartFlagsContainer{}
	startFlags.init()
	return startFlags
}

func (this *fStartFlagsContainer) init() {
	intro := widget.NewRichTextFromMarkdown(`
### Connected to bot manager!

* A bot's dev account will be prefix + 4 digit index eg) bot0000
* A bot's password will be the same as the account
* A bot's nickname will be the same as the account
	`)

	this.addr = widget.NewEntry()
	this.addr.SetPlaceHolder("lobbyd address")
	this.addr.Validator = validation.NewRegexp(`^[^\s/$.?#].[^\s]*:[[:digit:]]{4}$`, "invalid URL")

	this.prefix = widget.NewEntry()
	this.prefix.SetPlaceHolder("bot name prefix")
	this.prefix.Validator = validation.NewRegexp(`^[a-zA-Z]{2,4}$`, "invalid prefix")

	this.count = widget.NewEntry()
	this.count.SetPlaceHolder("bot count")
	this.count.Validator = func(s string) error {
		n, err := strconv.ParseInt(s, 10, 64)
		if err != nil {
			return fmt.Errorf("should be number")
		}
		if n < 1 || n > 10000 {
			return fmt.Errorf("should be between 1 and 10000")
		}
		return nil
	}

	button := &widget.Button{
		Text:       "Start Bots",
		Importance: widget.HighImportance,
		Icon:       theme.ConfirmIcon(),
		OnTapped: func() {
			gController.OnStartBots(this.toStartFlags())
		},
	}

	resetButton := &widget.Button{
		Text:       "Reset To Default",
		Importance: widget.MediumImportance,
		Icon:       theme.ViewRefreshIcon(),
		OnTapped: func() {
			this.resetToDefault()
		},
	}

	form := &widget.Form{
		Items: []*widget.FormItem{
			{Text: "lobbyd Address", Widget: this.addr, HintText: "URL root of lobbyd server"},
			{Text: "Name Prefix", Widget: this.prefix, HintText: "2~4 alphabets"},
			{Text: "Count", Widget: this.count, HintText: "1~10000"},
		},
	}

	form.SetOnValidationChanged(func(err error) {
		if err == nil {
			button.Enable()
		} else {
			button.Disable()
		}
	})

	this.container = container.NewVBox(intro, widget.NewSeparator(), layout.NewSpacer(), form,
		layout.NewSpacer(), container.NewGridWithColumns(2, button, resetButton))

	this.resetToDefault()
}

func (this *fStartFlagsContainer) refresh() {
}

func (this *fStartFlagsContainer) resetToDefault() {
	srcFlags := gClient.StartFlags()
	this.addr.SetText(srcFlags.Addr)
	this.prefix.SetText(srcFlags.Prefix)
	this.count.SetText(strconv.Itoa(int(srcFlags.Count)))
}

func (this *fStartFlagsContainer) toStartFlags() *botco.FStartFlags {
	count, _ := strconv.ParseInt(this.count.Text, 10, 64)
	return &botco.FStartFlags{
		Addr:   this.addr.Text,
		Prefix: this.prefix.Text,
		Count:  int32(count),
	}
}
