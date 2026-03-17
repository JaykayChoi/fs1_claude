package ui

import (
	"fmt"
	"fs1/cms"
	"fs1/common/zapper"
	"fs1/proto/botco"
	"fs1/proto/botm2v"
	"math"
	"strconv"
	"time"

	"fyne.io/fyne/v2"
	"fyne.io/fyne/v2/container"
	"fyne.io/fyne/v2/layout"
	"fyne.io/fyne/v2/theme"
	"fyne.io/fyne/v2/widget"
)

type fDashboard struct {
	tabs    *container.AppTabs
	summary *fSummaryContainer
	packet  *fPacketContainer
	bot     *fBotContainer
}

type fSummaryContainer struct {
	container   *fyne.Container
	footer      *widget.Label
	botsTable   *widget.Table
	statesTable *widget.Table
	bots        []botco.FBotSummary
	states      []botco.FBotStateCount
}

type fPacketContainer struct {
	container    *fyne.Container
	footer       *widget.Label
	packetsTable *widget.Table
	packets      []botco.FPacketStat
}

type fBotContainer struct {
	container    *fyne.Container
	footer       *widget.Label
	packetsTable *widget.Table
	detail       *botm2v.FGetBot
	index        *widget.Entry
	name         *widget.Label
	adv          *widget.Label
}

func newDashboard() *fDashboard {
	dashboard := &fDashboard{}
	dashboard.init()
	return dashboard
}

func newSummaryContainer() *fSummaryContainer {
	summary := &fSummaryContainer{}
	summary.init()
	return summary
}

func newPacketContainer() *fPacketContainer {
	packet := &fPacketContainer{}
	packet.init()
	return packet
}

func newBotContainer() *fBotContainer {
	bot := &fBotContainer{}
	bot.init()
	return bot
}

func (this *fDashboard) init() {
	this.summary = newSummaryContainer()
	this.packet = newPacketContainer()
	this.bot = newBotContainer()
	this.tabs = container.NewAppTabs(
		container.NewTabItem("Summary", this.summary.container),
		container.NewTabItem("Packet", this.packet.container),
		container.NewTabItem("Bot", this.bot.container),
	)
	this.tabs.OnSelected = func(tab *container.TabItem) {
		zapper.Debug("Selected", "Tab", tab.Text)
		if tab.Text == "Packet" {
			if this.packet.packets == nil {
				gController.OnPacketStats()
			}
			return
		}
	}
}

func (this *fDashboard) refreshSummary() {
	this.summary.refresh()
}

func (this *fDashboard) refreshPacket() {
	this.packet.refresh()
}

func (this *fDashboard) refreshBot() {
	this.bot.refresh()
}

func (this *fSummaryContainer) init() {
	// header
	title := widget.NewLabel("All Bots Summary")

	refreshButton := widget.NewButtonWithIcon("", theme.ViewRefreshIcon(), func() {
		gController.OnSummary()
	})

	closeButton := widget.NewButtonWithIcon("", theme.MediaStopIcon(), func() {
		gController.OnStopBots()
	})

	this.states = gClient.BotStateCounts()
	this.initStatesTable()
	hbox := container.NewHBox(title, layout.NewSpacer(), refreshButton, closeButton)
	header := container.NewVBox(hbox, this.statesTable, widget.NewSeparator())

	// middle
	this.bots = gClient.Summary()
	this.initBotsTable()

	// footer
	this.footer = widget.NewLabel("Footer")
	this.footer.Alignment = fyne.TextAlignTrailing
	this.refreshFooter()

	this.container = container.NewBorder(header, this.footer, nil, nil, this.botsTable)
}

func (this *fSummaryContainer) initBotsTable() {
	headers := []string{"Index", "Name", "Account Id", "Session Id", "State", "Last Packet"}
	colWidthRefStr := strconv.FormatUint(math.MaxUint64, 10)

	this.botsTable = widget.NewTableWithHeaders(
		func() (int, int) { return len(this.bots), len(headers) },
		func() fyne.CanvasObject {
			// set long text
			return widget.NewLabel(colWidthRefStr)
		},
		func(id widget.TableCellID, cell fyne.CanvasObject) {
			label := cell.(*widget.Label)
			bot := &this.bots[id.Row]
			switch id.Col {
			case 0:
				label.SetText(strconv.Itoa(id.Row))
			case 1:
				label.SetText(bot.Name)
			case 2:
				label.SetText(strconv.Itoa(int(bot.AccountId)))
			case 3:
				label.SetText(strconv.FormatUint(bot.SessionId, 10))
			case 4:
				label.SetText(bot.State)
			case 5:
				label.SetText(makeLastPacketText(bot))
			default:
				label.SetText("N/A")
			}
		},
	)

	this.botsTable.ShowHeaderColumn = false

	this.botsTable.CreateHeader = func() fyne.CanvasObject {
		label := widget.NewLabel(colWidthRefStr)
		label.TextStyle.Bold = true
		label.Alignment = fyne.TextAlignCenter

		return label
	}

	this.botsTable.UpdateHeader = func(id widget.TableCellID, cell fyne.CanvasObject) {
		label := cell.(*widget.Label)
		label.SetText(headers[id.Col])
	}

	this.botsTable.SetColumnWidth(0, 50)
	this.botsTable.SetColumnWidth(1, 100)
	this.botsTable.SetColumnWidth(2, 120)
	this.botsTable.SetColumnWidth(4, 240)
}

func (this *fSummaryContainer) initStatesTable() {
	colWidthRefStr := strconv.Itoa(9999999)

	this.statesTable = widget.NewTableWithHeaders(
		func() (int, int) { return 1, len(this.states) + 1 },
		func() fyne.CanvasObject {
			return widget.NewLabel(colWidthRefStr)
		},
		func(id widget.TableCellID, cell fyne.CanvasObject) {
			label := cell.(*widget.Label)
			if id.Col < len(this.states) {
				label.SetText(strconv.Itoa(int(this.states[id.Col].Count)))
			} else {
				label.SetText(strconv.Itoa(len(this.bots)))
			}
		},
	)

	this.statesTable.ShowHeaderColumn = false

	this.statesTable.CreateHeader = func() fyne.CanvasObject {
		label := widget.NewLabel(colWidthRefStr)
		label.TextStyle.Bold = true
		label.Alignment = fyne.TextAlignCenter

		return label
	}

	this.statesTable.UpdateHeader = func(id widget.TableCellID, cell fyne.CanvasObject) {
		label := cell.(*widget.Label)
		if id.Col < len(this.states) {
			label.SetText(this.states[id.Col].State)
		} else {
			label.SetText("Total")
		}
	}
}

func (this *fSummaryContainer) refreshFooter() {
	formattedTime := time.Now().Format("2006-01-02 15:04:05")
	this.footer.SetText(fmt.Sprintf("Total %d bots, Last updated at %s",
		len(this.bots), formattedTime))
}

func (this *fSummaryContainer) refresh() {
	this.bots = gClient.Summary()
	this.states = gClient.BotStateCounts()
	this.botsTable.Refresh()
	this.statesTable.Refresh()
	this.refreshFooter()
}

func (this *fPacketContainer) init() {
	// header
	title := widget.NewLabel("Packets Statistics")

	refreshButton := widget.NewButtonWithIcon("", theme.ViewRefreshIcon(), func() {
		gController.OnPacketStats()
	})

	closeButton := widget.NewButtonWithIcon("", theme.MediaStopIcon(), func() {
		gController.OnStopBots()
	})
	header := container.NewHBox(title, layout.NewSpacer(), refreshButton, closeButton)

	// middle
	this.packets = gClient.PacketStats()
	this.initPacketsTable()

	// footer
	this.footer = widget.NewLabel("Footer")
	this.footer.Alignment = fyne.TextAlignTrailing
	this.refreshFooter()

	this.container = container.NewBorder(header, this.footer, nil, nil, this.packetsTable)
}

func (this *fPacketContainer) initPacketsTable() {
	headers := []string{"Name", "Bots", "Average", "Median", "Min", "Min Bot", "Max", "Max Bot"}
	colWidthRefStr := "9999.99ms"

	this.packetsTable = widget.NewTableWithHeaders(
		func() (int, int) { return len(this.packets), len(headers) },
		func() fyne.CanvasObject {
			// set long text
			return widget.NewLabel(colWidthRefStr)
		},
		func(id widget.TableCellID, cell fyne.CanvasObject) {
			label := cell.(*widget.Label)
			packet := &this.packets[id.Row]

			if packet.Count == 0 {
				if id.Col == 0 {
					label.SetText(packet.Name)
				} else {
					label.SetText("N/A")
				}
				return
			}

			switch id.Col {
			case 0:
				label.SetText(packet.Name)
			case 1:
				label.SetText(strconv.Itoa(int(packet.Count)))
			case 2:
				label.SetText(formatLatencySec(packet.AvgSec))
			case 3:
				label.SetText(formatLatencySec(packet.MedSec))
			case 4:
				label.SetText(formatLatencySec(packet.MinSec))
			case 5:
				label.SetText(strconv.Itoa(int(packet.MinBot)))
			case 6:
				label.SetText(formatLatencySec(packet.MaxSec))
			case 7:
				label.SetText(strconv.Itoa(int(packet.MaxBot)))
			default:
				label.SetText("N/A")
			}
		},
	)

	this.packetsTable.ShowHeaderColumn = false

	this.packetsTable.CreateHeader = func() fyne.CanvasObject {
		label := widget.NewLabel(colWidthRefStr)
		label.TextStyle.Bold = true
		label.Alignment = fyne.TextAlignCenter

		return label
	}

	this.packetsTable.UpdateHeader = func(id widget.TableCellID, cell fyne.CanvasObject) {
		label := cell.(*widget.Label)
		label.SetText(headers[id.Col])
	}

	this.packetsTable.SetColumnWidth(0, 240)
}

func (this *fPacketContainer) refreshFooter() {
	activeCount := 0
	for _, packet := range this.packets {
		if packet.Count > 0 {
			activeCount++
		}
	}

	formattedTime := time.Now().Format("2006-01-02 15:04:05")
	this.footer.SetText(fmt.Sprintf("Used %d / total %d packet types, Last updated at %s",
		activeCount, len(this.packets), formattedTime))
}

func (this *fPacketContainer) refresh() {
	this.packets = gClient.PacketStats()
	this.packetsTable.Refresh()
	this.refreshFooter()
}

func (this *fBotContainer) init() {
	// header
	title := widget.NewLabel("Bot Details By Index")

	refreshButton := widget.NewButtonWithIcon("", theme.ViewRefreshIcon(), func() {
		index, _ := strconv.Atoi(this.index.Text)
		gController.OnGetBot(index)
	})

	closeButton := widget.NewButtonWithIcon("", theme.MediaStopIcon(), func() {
		gController.OnStopBots()
	})

	this.index = widget.NewEntry()
	this.index.Validator = func(s string) error {
		n, err := strconv.ParseInt(s, 10, 64)
		if err != nil {
			return fmt.Errorf("should be number")
		}
		if n < 0 || n >= int64(gClient.StartFlags().Count) {
			return fmt.Errorf("should be between 0 and %d", gClient.StartFlags().Count)
		}
		return nil
	}
	this.index.SetText("0")

	header := container.NewGridWithRows(1, title, this.index,
		container.NewHBox(layout.NewSpacer(), refreshButton, closeButton))

	this.name = widget.NewLabel("Name: N/A")
	this.adv = widget.NewLabel("Adventure: N/A")
	header = container.NewVBox(header, this.name, this.adv, widget.NewLabel("Packet History"))

	this.detail = gClient.BotDetail()
	if this.detail != nil {
		this.index.SetText(strconv.Itoa(int(this.detail.Index)))
		this.name.SetText(this.detail.Name)
	}

	// middle
	this.initPacketsTable()

	// footer
	this.footer = widget.NewLabel("Footer")
	this.footer.Alignment = fyne.TextAlignTrailing
	this.refreshFooter()

	this.container = container.NewBorder(header, this.footer, nil, nil, this.packetsTable)
	// this.container.Refresh()
}

func (this *fBotContainer) packets() []botco.FPacket {
	if this.detail == nil {
		return nil
	}
	return this.detail.PacketHistory
}

func (this *fBotContainer) initPacketsTable() {
	headers := []string{"Sequence", "Name", "Time", "Latency", "Error"}
	colWidthRefStr := "9999.99ms"

	this.packetsTable = widget.NewTableWithHeaders(
		func() (int, int) { return len(this.packets()), len(headers) },
		func() fyne.CanvasObject {
			// set long text
			return widget.NewLabel(colWidthRefStr)
		},
		func(id widget.TableCellID, cell fyne.CanvasObject) {
			label := cell.(*widget.Label)
			packet := &this.packets()[id.Row]

			switch id.Col {
			case 0:
				label.SetText(strconv.Itoa(id.Row + 1))
			case 1:
				label.SetText(packet.Name)
			case 2:
				lastTime := time.Unix(packet.TimeUs, 0)
				label.SetText(lastTime.Format("2006-01-02 15:04:05"))
			case 3:
				if packet.LatencySec == 0 {
					label.SetText("N/A")
				} else {
					label.SetText(formatLatencySec(packet.LatencySec))
				}
			case 4:
				if len(packet.Error) == 0 {
					label.SetText("N/A")
				} else {
					label.SetText(packet.Error)
				}
			default:
				label.SetText("N/A")
			}
		},
	)

	this.packetsTable.ShowHeaderColumn = false

	this.packetsTable.CreateHeader = func() fyne.CanvasObject {
		label := widget.NewLabel(colWidthRefStr)
		label.TextStyle.Bold = true
		label.Alignment = fyne.TextAlignCenter

		return label
	}

	this.packetsTable.UpdateHeader = func(id widget.TableCellID, cell fyne.CanvasObject) {
		label := cell.(*widget.Label)
		label.SetText(headers[id.Col])
	}

	this.packetsTable.SetColumnWidth(1, 200)
	this.packetsTable.SetColumnWidth(2, 200)
}

func (this *fBotContainer) refreshFooter() {
	formattedTime := time.Now().Format("2006-01-02 15:04:05")
	this.footer.SetText(fmt.Sprintf("Last updated at %s", formattedTime))
}

func (this *fBotContainer) refresh() {
	this.detail = gClient.BotDetail()

	this.index.SetText(strconv.Itoa(int(this.detail.Index)))
	this.name.SetText(fmt.Sprintf("Name: %s Hero Level: %d", this.detail.Name, this.detail.HeroLv))

	this.refreshAdv()

	this.packetsTable.Refresh()
	this.refreshFooter()
}

func (this *fBotContainer) refreshAdv() {
	stageNo := this.detail.Adv.StageNo
	if stageNo == cms.AdvStageNoInvalid {
		this.adv.SetText("Adventure: Not created yet")
		return
	}

	stageRow := cms.AdvStage[stageNo]
	this.adv.SetText(fmt.Sprintf("Adventure: Difficulty %d Stage %s", this.detail.Adv.Difficulty,
		stageRow.Name))
}

func makeLastPacketText(bot *botco.FBotSummary) string {
	packet := bot.LastPacket
	if packet.TimeUs == cms.DateTimeZeroUs {
		return "N/A"
	}

	lastTime := time.Unix(packet.TimeUs, 0)
	dur := time.Since(lastTime)
	durSec := time.Duration(int64(dur.Seconds())) * time.Second

	if len(packet.Error) > 0 {
		return fmt.Sprintf("%v %v ago: %s", packet.Name, durSec, packet.Error)
	}

	return fmt.Sprintf("%v %v ago: %.2fms ", packet.Name, durSec, packet.LatencySec*1000)
}

func formatLatencySec(v float64) string {
	if v > 1 {
		return fmt.Sprintf("%.2fs", v)
	}

	return fmt.Sprintf("%.2fms", v*1000)
}
