package world

import (
	"fs1/cms"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world/wfacility"
	"fs1/lobbyd/world/wfleet"
	"fs1/lobbyd/world/witem"
	"fs1/lobbyd/world/wmail"
)

type FItemApplyListener struct {
	s               genv.ISession
	diff            *genv.FItemDiff
	heroStatFlag    int
	contentStatFlag int
	// FS1: 장비/스킬/동료 카운트 필드 미구현 (MapByEquipNo 등 부재).
}

func Init() error {
	// genv(L1) 는 wdb(L2) 를 import 할 수 없어 함수 변수로 주입 — FTrack.FlushDirty 가 사용
	genv.GWdbUpdatePlayTrack = wdb.UpdatePlayTracks

	witem.Init(NewItemApplyListener)
	wfacility.Init()
	wfleet.Init()
	wmail.Init()

	return nil
}

func Shutdown() {
	// FS1: shutdownResetContents 미구현
}

func NewItemApplyListener(s genv.ISession, diff *genv.FItemDiff) witem.IApplyListener {
	return &FItemApplyListener{
		s:    s,
		diff: diff,
	}
}

func (this *FItemApplyListener) OnAction(action genv.IItemAction) error {
	if action.Row().ItemType == cms.ItemTypeExp {
		// Exp is a MONOTONIC cumulative currency: granted by facility harvest, READ by the
		// user-level gates (witem.MeetsUserLevel — tile expansion / storage unlock), and
		// never spent by anything. No grant-time side-effect needed — the gates derive the
		// level from the live vault amount on each check (no cached level to recompute).
		return nil
	}
	// FS1: CMS에 ContentStatPackNoRow, EquipNoRow, SkillItemNoRow, MateNoRow, MateSkillNoRow 미구현.
	// FS1: cms.GetHeroLvByExp, genv.GFriendLvUp 미구현.
	return nil
}

func (this *FItemApplyListener) OnComplete() error {
	// FS1: FInven.MapByEquipNo 등 미구현. 구현 시 count 비교 로직 복원.
	return nil
}
