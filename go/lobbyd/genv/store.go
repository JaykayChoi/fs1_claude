package genv

import "fs1/lobbyd/gconf"

// const (
// 	AreaFlagEncounterBoss = 1 << iota
// 	AreaFlagNone          = 0
// )

// FUserProfile is used as a data-transfer type from DB (wdb.GetProfile).
// Its fields have been integrated into FUser in the store.
type FUserProfile struct {
	Name            string
	NameChangeCount int

	// 캐릭터 프로파일 이미지 테이블
	// ChatProfileImageRow *cms.FChatProfileImageRow
}

// type FFoundMon struct {
// 	Row          *cms.FMonRow
// 	Way          cms.EWayToStage
// 	FindTime     time.Time
// 	FirstWinTime time.Time
// 	LastWinTime  time.Time
// 	KillCount    int
// }

// type FMonToFoundMap = map[cms.FMonNo]*FFoundMon

// type FMonKillInfo struct {
// 	KilledMonsters FMonToFoundMap
// 	ItemDiff       *FItemDiff
// 	TrackDiff      *FTrackDiff
// 	IsHunt         bool
// }

// type FCheatAdvGoTo struct {
// 	IsForward  bool
// 	Difficulty int
// 	StageRow   *cms.FAdvStageRow
// }

// type FAdvCommon struct {
// 	Difficulty            int
// 	HighestStageNo        cms.FAdvStageNo
// 	HighestStageTime      time.Time
// 	HighestStageDiff      int
// 	CurrentStageRow       *cms.FAdvStageRow
// 	CurrentStageTime      time.Time
// 	CurrentStageRng       *random.FGen
// 	CurrentStageSpawns    []co.FSpawnWave
// 	AreaFlag              int
// 	AreaBossEncounterTime time.Time
// 	IsNewStage            bool
// 	ReservedGoTo          *FCheatAdvGoTo
// }

// type FMateAdv struct {
// 	FAdvCommon

// 	DropDailyLimit *FMateAdvDropDailyLimit
// }

// type FAdv struct {
// 	FAdvCommon

// 	SummonStageRow    *cms.FAdvStageRow
// 	SummonStageTime   time.Time
// 	SummonStageRng    *random.FGen
// 	SummonStageSpawns []co.FSpawnWave
// 	SummonRepeatCount int
// 	SummonDropMult    int

// 	FoundMonMap map[cms.FMonNo]*FFoundMon
// }

// type FWas struct {
// 	Row *cms.FSummonWasPackRow
// 	*FSummonLv
// 	ResetCounter int
// 	Buttons      [cms.SummonBtnSeqMax]co.FSummonBtn
// 	IsWasLoaded  bool // loaded from databse? or default?
// }

// type FSummonLv struct {
// 	Lv         int
// 	Exp        int
// 	PityCount  int
// 	PityLv     int
// 	IsLvLoaded bool
// }

// type FSummonGlobalBoard struct {
// 	Row        *cms.FSummonGlobalPackRow
// 	Slots      []co.FSummonEventSlot
// 	SelectedNo cms.FSummonEventItemNo
// }

// type FSummon struct {
// 	Wass    []*FWas
// 	Lvs     map[cms.FSummonLvPackNo]*FSummonLv
// 	Globals []*FSummonGlobalBoard
// }

// type FJobQuest struct {
// 	State cms.EQuestState
// 	Count uint16
// }

// type FJobQuestPack struct {
// 	Index  int
// 	Row    *cms.FJobQuestPackRow
// 	Quests []*FJobQuest
// }

// type FJob struct {
// 	GirlJobRow         *cms.FJobRow
// 	LordJobRow         *cms.FJobRow
// 	QuestPackStates    []cms.EJobQuestPackState
// 	UnlockedQuestPacks []*FJobQuestPack // 1 to 1 with db, elem can be nil when not used
// 	GirlQuestPack      *FJobQuestPack   // can be nil when final quest is completed
// 	LordQuestPack      *FJobQuestPack   // can be nil

// 	// mapping to db columns
// 	DbQuestStateAll uint64
// 	DbQuestStates   [cms.MaxJobTreeWidth]uint64
// 	DbQuestCounts   [cms.MaxJobTreeWidth][]byte
// }

// type FJobAwakAttrGroup struct {
// 	Row *cms.FJobAwakeningAttributeGroupRow
// 	Lv  int
// }

// type FJobAwakEntry struct {
// 	Row      *cms.FJobAwakeningRow
// 	Groups   []*FJobAwakAttrGroup
// 	IsOpened bool
// }

// type FJobAwak struct {
// 	Entries      []*FJobAwakEntry
// 	Groups       []*FJobAwakAttrGroup
// 	EnchantCount int
// 	EnchantCost  int
// 	DbState      uint32
// 	DbLv         [cms.MaxJobAwakGroup]byte
// 	IsLoaded     bool
// }

// type FAd struct {
// 	AccCount         int
// 	LastConsumedTime time.Time
// }

// type FRankingEntry struct {
// 	MyRefreshTime  time.Time
// 	TopRefreshTime time.Time
// }

// type FRanking struct {
// 	Entries []FRankingEntry
// }

// type FMailEx struct {
// 	co.FMail
// 	AttachedItems    []*gconf.FItem
// 	Origin           cms.EMailOrigin
// 	OriginData       int
// 	MailRow          *cms.FMailRow
// 	ShopRow          *cms.FShopRow
// 	RankingRewardRow *cms.FRankingRewardRow
// 	GmMail           *FGmMail
// 	SentTime         time.Time
// 	RewardedTime     time.Time
// 	DeletedTime      time.Time
// }

// type FGmMail struct {
// 	// from gm_mails table
// 	Id            int
// 	HeaderTexts   []co.FLocalText
// 	BodyTexts     []co.FLocalText
// 	HeaderTextRow *cms.FTextRow
// 	BodyTextRow   *cms.FTextRow
// 	DbItems       []co.FStackDropItem
// 	SentTime      time.Time

// 	LoadErr     error          // if not nil, this mail is not loaded properly
// 	IsBroadcast bool           // true if this mail is broadcasted to all users
// 	ConfItems   []*gconf.FItem // converted from DbItems
// 	UseTextNo   bool           // true if text rows should be used
// }

// type FMailbox struct {
// 	Mails              *orderedmap.OrderedMap[cms.FMailId, *FMailEx]
// 	SentTimes          map[cms.FMailNo]time.Time
// 	MoreMailsAvailable bool
// 	GmMails            []*FGmMail
// }

// type FShop struct {
// 	Entries     []*FShopEntry
// 	HotDeals    map[cms.FHotDealPackNo]*FShopHotDeal
// 	DominoDeals map[cms.FDominoDealPackNo]*FShopDominoDeal
// }

// type FShopEntry struct {
// 	Row          *cms.FShopRow
// 	ResetCounter int
// 	BuyCount     int
// 	IsLoaded     bool
// }

// type FShopHotDeal struct {
// 	PackRow    *cms.FHotDealPackRow
// 	OpenedRow  *cms.FHotDealRow
// 	OpenedTime time.Time
// 	Bought     bool
// }

// type FShopDominoDeal struct {
// 	PackRow    *cms.FDominoDealPackRow
// 	OpenedTime time.Time
// }

// type FDailyCheckIn struct {
// 	Row          *cms.FDailyRewardPackRow
// 	ResetCounter int
// 	CheckInStep  int
// 	RewardedStep int
// }

// type FOnlineCheckIn struct {
// 	Row         *cms.FTimeRewardPackRow
// 	CheckInTime time.Time
// 	RewardRng   *random.FGen
// 	RewardCount int

// 	// RewardCount stored in DB can exceed the max duration,
// 	// AccCount is used to limit the reward count

// 	// memory only, not saved to db
// 	AccCount       int                          // accumulated count of reward
// 	AccItems       map[cms.FItemNo]*gconf.FItem // accumulated items of reward
// 	MaxDurationSec int
// }

// type FRoulette struct {
// 	Row          *cms.FRoulettePackRow
// 	ResetCounter int
// 	TryCount     int
// }

// type FRankCandi struct {
// 	RecentRc int
// 	PrevRc   int
// }

// type FRankingReward struct {
// 	PackRow      *cms.FRankingPackRow
// 	RewardRc     int
// 	RewardRow    *cms.FRankingRewardRow
// 	RewardedTime time.Time
// 	IsMailed     bool
// }

// type FRankingCheckIn struct {
// 	AdvRankCandi     FRankCandi
// 	MateAdvRankCandi FRankCandi
// 	RewardMap        map[cms.FRankingPackNo]*FRankingReward
// }

// type FCheckIn struct {
// 	MapByDaily       map[cms.FDailyRewardPackNo]*FDailyCheckIn
// 	MapByOnline      map[cms.FTimeRewardPackNo]*FOnlineCheckIn
// 	AdTickets        []*FAdTicket
// 	MapByItemTicket  map[cms.FContentTicketNo]*FItemTicket
// 	Roulettes        map[cms.FRoulettePackNo]*FRoulette
// 	Ranking          FRankingCheckIn
// 	LoginTime        time.Time
// 	HasOfflineReward bool
// 	Friends          []co.FFriend
// }

type FStore struct {
	cached         bool
	shouldNotCache bool

	// set by final status request(adv)
	IsComplete bool

	// can be nil after all status requests
	// Ad                *FAd
	// Ranking           *FRanking
	// HuntContent       *FHuntContent
	// PendingTrackDiffs []FPendingTrackDiff

	// should not be nil after all status requests
	Inven    *FInven
	User     *FUser
	Facility *FFacility // loaded by facility.handleStatus; updated by write APIs
	Crew     *FCrew     // loaded by crew.handleStatus; updated by write APIs
	Fleet    *FFleet    // loaded by fleet.handleStatus; updated by write APIs
	// MateReg *FMateReg
	// Job     *FJob
	// JobAwak *FJobAwak
	// Summon  *FSummon
	// Mailbox *FMailbox
	// Shop    *FShop
	// Dungeon *FDungeon
	// Track   *FTrack
	// CheckIn *FCheckIn
	// Adv     *FAdv
}

// func NewMateAdv() *FMateAdv {
// 	return &FMateAdv{}
// }

// func NewMateAdvDropDailyLimit() *FMateAdvDropDailyLimit {
// 	return NewMateAdvDropDailyLimitWithResetCounter(GResetCounter(cms.ResetContentAdvDaily))
// }

// func NewMateAdvDropDailyLimitWithResetCounter(resetCounter int) *FMateAdvDropDailyLimit {
// 	return &FMateAdvDropDailyLimit{
// 		ResetCounter: resetCounter,
// 		DropCounts:   make(map[cms.FMateAdvDropDailyLimitPackNo]int),
// 	}
// }

// func NewAdv() *FAdv {
// 	return &FAdv{}
// }

// func NewDefaultSummon() *FSummon {
// 	lvs := newDefaultSummonLvs()

// 	wass := make([]*FWas, len(cms.SummonWasPackArr))
// 	for i, row := range cms.SummonWasPackArr {
// 		wass[i] = newWasWith(row)
// 		wass[i].FSummonLv = lvs[row.SummonLvPackNo]
// 		if wass[i].FSummonLv == nil {
// 			panic("no summon lv for was")
// 		}
// 	}

// 	globals := make([]*FSummonGlobalBoard, 0, len(cms.SummonGlobalPackArr))

// 	return &FSummon{Wass: wass, Lvs: lvs, Globals: globals}
// }

// func NewSummonGlobalBoard(row *cms.FSummonGlobalPackRow,
// 	slotsJson string, selectedNo cms.FSummonEventItemNo) (*FSummonGlobalBoard, error) {

// 	board := &FSummonGlobalBoard{Row: row}

// 	if err := json.Unmarshal([]byte(slotsJson), &board.Slots); err != nil {
// 		return nil, err
// 	}

// 	selectedRow := cms.SummonEventItem[selectedNo]
// 	if selectedRow == nil {
// 		return nil, fmt.Errorf("invalid selected no: %d", selectedNo)
// 	}
// 	if selectedRow.SummonEventItemPackNo != row.SelectedNoRow.SummonEventItemPackNo {
// 		return nil, fmt.Errorf("selected no %d does not belong to summon event pack %d",
// 			selectedNo, row.No)
// 	}
// 	board.SelectedNo = selectedNo

// 	return board, nil
// }

// func InitSummonButtons(was *FWas) {
// 	for i, btn := range was.Row.SummonCostNoRows {
// 		was.Buttons[i].No = btn.No
// 	}
// }

// func NewJob() *FJob {
// 	job := &FJob{
// 		QuestPackStates:    make([]cms.EJobQuestPackState, len(cms.JobQuestPackArr)),
// 		UnlockedQuestPacks: make([]*FJobQuestPack, cms.MaxJobTreeWidth),
// 	}

// 	for i := 0; i < int(cms.MaxJobTreeWidth); i++ {
// 		job.DbQuestCounts[i] = make([]byte, cms.MaxQuestsPerJob*2)
// 	}

// 	return job
// }

// func NewDefaultJobAwak() *FJobAwak {
// 	entries := make([]*FJobAwakEntry, len(cms.JobAwakeningArr))
// 	groups := make([]*FJobAwakAttrGroup, len(cms.JobAwakeningAttributeGroupArr))
// 	for i := range groups {
// 		groups[i] = &FJobAwakAttrGroup{
// 			Row: cms.JobAwakeningAttributeGroupArr[i],
// 		}
// 	}

// 	for i := range entries {
// 		entries[i] = newJobAwakEntry(cms.JobAwakeningArr[i], groups)
// 	}

// 	return &FJobAwak{
// 		Entries: entries,
// 		Groups:  groups,
// 	}
// }

// func NewRanking() *FRanking {
// 	return &FRanking{
// 		Entries: make([]FRankingEntry, cms.RankingTypeMax),
// 	}
// }

// func NewMailbox() *FMailbox {
// 	return &FMailbox{
// 		Mails:     orderedmap.NewOrderedMap[cms.FMailId, *FMailEx](),
// 		SentTimes: make(map[cms.FMailNo]time.Time),
// 	}
// }

// func NewDefaultShop() *FShop {
// 	entries := make([]*FShopEntry, len(cms.ShopArr))
// 	for i, row := range cms.ShopArr {
// 		entries[i] = &FShopEntry{
// 			Row: row,
// 		}
// 	}
// 	return &FShop{
// 		Entries:     entries,
// 		HotDeals:    make(map[cms.FHotDealPackNo]*FShopHotDeal),
// 		DominoDeals: make(map[cms.FDominoDealPackNo]*FShopDominoDeal),
// 	}
// }

// func NewCheckIn() *FCheckIn {
// 	return &FCheckIn{
// 		MapByDaily:      make(map[cms.FDailyRewardPackNo]*FDailyCheckIn),
// 		MapByOnline:     make(map[cms.FTimeRewardPackNo]*FOnlineCheckIn),
// 		AdTickets:       newDefaultAdTickets(),
// 		MapByItemTicket: make(map[cms.FContentTicketNo]*FItemTicket),
// 		Roulettes:       make(map[cms.FRoulettePackNo]*FRoulette),
// 	}
// }

func NewStore() *FStore {
	return &FStore{
		shouldNotCache: !gconf.CacheEnabled,
		// HuntContent:       NewHuntContent(),
		// PendingTrackDiffs: []FPendingTrackDiff{},
	}
}

// func InitJobAwakFromDb(myAwak *FJobAwak) error {
// 	state := myAwak.DbState
// 	for _, entry := range myAwak.Entries {
// 		// read 1 bit each from state
// 		entry.IsOpened = (state & 0x1) > 0
// 		state >>= 1
// 	}

// 	for i, group := range myAwak.Groups {
// 		group.Lv = int(myAwak.DbLv[i])
// 	}

// 	return nil
// }

func (this *FStore) ShouldNotCache() bool {
	return this.shouldNotCache
}

func (this *FStore) SetShouldNotCache(flag bool) {
	this.shouldNotCache = flag
}

func (this *FStore) Cached() bool {
	return this.cached
}

func (this *FStore) SetCached(enableCache bool) {
	this.cached = enableCache
}

// func (this *FShopEntry) GetAppleProductId() string {
// 	return gconf.InAppStore.AppleStore.ProductIdPrefix + "." + this.Row.StoreProductId
// }

// func (this *FShopEntry) GetGoogleProductId() string {
// 	return gconf.InAppStore.GoogleStore.ProductIdPrefix + "." + this.Row.StoreProductId
// }

// func (this *FShopEntry) GetOneStoreProductId() string {
// 	return gconf.InAppStore.OneStore.ProductIdPrefix + "." + this.Row.StoreProductId
// }

// func (this *FShopEntry) GetGalaxyStoreProductId() string {
// 	return gconf.InAppStore.GalaxyStore.ProductIdPrefix + "." + this.Row.StoreProductId
// }

// func (this *FSummon) FindGlobalBoard(packNo cms.FSummonGlobalPackNo) *FSummonGlobalBoard {
// 	for _, board := range this.Globals {
// 		if board.Row.No == packNo {
// 			return board
// 		}
// 	}
// 	return nil
// }

// func newDefaultSummonLvs() map[cms.FSummonLvPackNo]*FSummonLv {
// 	lvs := make(map[cms.FSummonLvPackNo]*FSummonLv)
// 	for _, row := range cms.SummonLvPackArr {
// 		lvs[row.No] = &FSummonLv{
// 			Lv:        1,
// 			Exp:       0,
// 			PityCount: 0,
// 			PityLv:    1,
// 		}
// 	}

// 	return lvs
// }

// func newWasWith(row *cms.FSummonWasPackRow) *FWas {
// 	was := &FWas{
// 		Row:          row,
// 		ResetCounter: 0,
// 	}

// 	InitSummonButtons(was)

// 	return was
// }

// func newJobAwakEntry(row *cms.FJobAwakeningRow, allGroups []*FJobAwakAttrGroup) *FJobAwakEntry {
// 	groupRows := row.AttributePackNoRow.JobAwakeningAttributeGroupNoRows
// 	groups := make([]*FJobAwakAttrGroup, len(groupRows))
// 	for i := range groups {
// 		groups[i] = allGroups[groupRows[i].GroupIndex]
// 	}

// 	return &FJobAwakEntry{
// 		Row:    row,
// 		Groups: groups,
// 	}
// }
