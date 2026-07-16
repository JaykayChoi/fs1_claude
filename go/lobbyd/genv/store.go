package genv

import "fs1/lobbyd/gconf"

// FUserProfile is used as a data-transfer type from DB (wdb.GetProfile).
// Its fields have been integrated into FUser in the store.
type FUserProfile struct {
	Name            string
	NameChangeCount int

	// Profile edit fields loaded alongside the nickname from the nicknames row
	// (chat_profile_image_no / intro). Copied into FStore.User at session.onLogin so the
	// store mirror is real for the /user/profile/setImage + /setIntro handlers.
	ProfileImageNo int32
	Intro          string

	// 캐릭터 프로파일 이미지 테이블
	// ChatProfileImageRow *cms.FChatProfileImageRow
}

type FStore struct {
	cached         bool
	shouldNotCache bool

	IsComplete bool

	// should not be nil after all status requests
	Inven    *FInven
	User     *FUser
	Facility *FFacility // loaded by facility.handleStatus; updated by write APIs
	Crew     *FCrew     // loaded by crew.handleStatus (FIRST in the sweep, before facility/fleet derive their views from it); updated by write APIs
	Fleet    *FFleet    // loaded by fleet.handleStatus; updated by write APIs. OWNS the ships (Fleet.Ships) — ships ride the fleet surface, no peer Ship field
	Mailbox  *FMailbox  // lazy-loaded by mail/status; updated by write APIs
	Track    *FTrack    // lazy-loaded by track.handleStatus; play track 은 FlushDirty 지연 저장
	Port     *FPort     // loaded by port/status (all rows); inn snapshots refreshed by crew/port_status, consumed by crew/hire
	Shipyard *FShipyard // lazy-loaded by fleet.handleStatus (rides the fleet-status surface); updated by fleet/buildShip + fleet/getShip
	Auction  *FAuctionBoard // lazy-loaded by auction.handleStatus (my listings only — the global board lives in MySQL+Redis); updated by auction write APIs
	// FS1: MateReg, Job, JobAwak, Summon, Shop, Dungeon, CheckIn, Adv 미구현
}

func NewStore() *FStore {
	return &FStore{
		shouldNotCache: !gconf.CacheEnabled,
	}
}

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
