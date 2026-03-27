package battlefield

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
package battlefield

import (
	"fmt"
	"fs1/cms"
	"fs1/common/zapper"
	"fs1/lobbyd/gconf"
	"fs1/lobbyd/social/guild"
	"fs1/lobbyd/subsys/notifier"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world"
	"fs1/lobbyd/wredis"
	"fs1/proto/co"
	"fs1/serr"
	"math"
	"sync"
	"time"
)

type FBattlefield struct {
	ClusterId cms.FClusterId
	Zones     map[cms.FBattlefieldZoneNo]*FBattlefieldZone
	Users     map[cms.FUserId]*FBattlefieldUserInfo
	mutex     sync.RWMutex
}

type FBattlefieldZone struct {
	No    cms.FBattlefieldZoneNo
	Row   *cms.FBattlefieldZoneRow
	Spots map[int]*FBattlefieldSpot
}

type FBattlefieldSpot struct {
	ZoneNo             cms.FBattlefieldZoneNo
	Index              int
	UserId             cms.FUserId
	MateNo             cms.FMateNo
	PlaceDt            time.Time
	UserName           string
	GuildName          string
	ChatProfileImageNo cms.FChatProfileImageNo
	CombatPower        float64
	CombatStartDt      time.Time
	AttackerUserId     cms.FUserId
}

type FBattlefieldHistory struct {
	zoneNo         cms.FBattlefieldZoneNo
	attackerUserId cms.FUserId
	defenderUserId cms.FUserId
	bWin           bool
	dt             time.Time
}

type FBattlefieldResult struct {
	ResetCounter        int
	DurationMin         int
	RewardedDurationMin int
}

type FBattlefieldUserInfo struct {
	AttackingSpot *FBattlefieldSpot
	Spots         []*FBattlefieldSpot
	Mates         map[cms.FMateNo]*FBattlefieldResult
}

var gBattlefieldByCluster = make(map[cms.FClusterId]*FBattlefield)
var gSettledDailyResetCounter int
var gMutex sync.Mutex // gBattlefieldByCluster 키 접근과 daily reset 시 사용
var gMaxDurationMin int

func Init() error {
	// 정산된 reset counter 로드
	resetRc, _ := wredis.HGetInt(wredis.GBattlefieldDailyResetSettleKey, wredis.GResetCounterField)
	gSettledDailyResetCounter = resetRc

	// 변수 초기화
	gMaxDurationMin = int(cms.BattlefieldMaxPlaceHourPerMate) * 60

	// 존 로드
	dbBattlefields, err := wdb.GetAllBattlefields()
	if err != nil {
		return serr.New(serr.CodeGeneral, err)
	}

	for _, b := range dbBattlefields {
		_, ok := gBattlefieldByCluster[b.ClusterId]
		if !ok {
			lockedAddBattlefield(b.ClusterId)
		}

		spot := &FBattlefieldSpot{
			ZoneNo:             b.BattlefieldZoneNo,
			Index:              b.SpotIndex,
			UserId:             b.UserId,
			MateNo:             b.MateNo,
			PlaceDt:            b.PlaceDt,
			UserName:           b.UserName,
			GuildName:          b.GuildName,
			CombatPower:        (b.GirlCombatPower + b.LordCombatPower) / 2,
			ChatProfileImageNo: b.ChatProfileImageNo,
		}
		gBattlefieldByCluster[b.ClusterId].Zones[b.BattlefieldZoneNo].Spots[b.SpotIndex] = spot
		userInfo, ok := gBattlefieldByCluster[b.ClusterId].Users[b.UserId]
		if !ok {
			userInfo = &FBattlefieldUserInfo{
				Spots: make([]*FBattlefieldSpot, 0),
				Mates: make(map[cms.FMateNo]*FBattlefieldResult),
			}
			gBattlefieldByCluster[b.ClusterId].Users[b.UserId] = userInfo
		}
		userInfo.Spots = append(userInfo.Spots, spot)
	}

	lockedLoadBattlefieldResults()

	CheckDailyReset()

	zapper.Info("Loaded battlefields", "Count", len(dbBattlefields))

	return nil
}

func GetZonePlacedCount(clusterId cms.FClusterId) []co.FBattlefieldZone {
	ret := make([]co.FBattlefieldZone, 0)

	battlefield := getBattlefield(clusterId)
	battlefield.mutex.RLock()
	defer battlefield.mutex.RUnlock()

	for _, zone := range battlefield.Zones {
		placedCount := 0
		for _, spot := range zone.Spots {
			if spot.UserId != cms.UserIdInvalid {
				placedCount++
			}
		}

		ret = append(ret, co.FBattlefieldZone{
			BattlefieldZoneNo: zone.No,
			PlacedCount:       int32(placedCount),
		})
	}

	return ret
}

func GetSpots(clusterId cms.FClusterId, zoneNo cms.FBattlefieldZoneNo) ([]co.FBattlefieldSpot, *serr.FError) {
	battlefield := getBattlefield(clusterId)
	battlefield.mutex.RLock()
	defer battlefield.mutex.RUnlock()

	zone, ok := battlefield.Zones[zoneNo]
	if !ok {
		return nil, serr.New(serr.CodeInvalidParam,
			fmt.Errorf("(zoneNo: %d)", zoneNo))
	}

	ret := make([]co.FBattlefieldSpot, 0)
	for _, spot := range zone.Spots {
		ret = append(ret, co.FBattlefieldSpot{
			BattlefieldZoneNo:  zone.No,
			SpotIndex:          int32(spot.Index),
			UserId:             spot.UserId,
			MateNo:             spot.MateNo,
			PlaceUs:            cms.FI64Id(spot.PlaceDt.Unix()),
			CombatStartUs:      cms.FI64Id(spot.CombatStartDt.Unix()),
			UserName:           spot.UserName,
			GuildName:          spot.GuildName,
			ChatProfileImageNo: spot.ChatProfileImageNo,
			CombatPower:        spot.CombatPower,
		})
	}

	return ret, nil
}

func TryPlace(clusterId cms.FClusterId, zoneNo cms.FBattlefieldZoneNo, spotIndex int,
	attackerUserId cms.FUserId, attackerUserName string, attackerServerId cms.FServerId,
	attackerMateNo cms.FMateNo, attackerGuildName string,
	attackerChatProfileImageNo cms.FChatProfileImageNo, attackerCombatPower float64,
	defenderUserId cms.FUserId) *serr.FError {

	CheckDailyReset()

	// 오픈 시간 체크
	now := time.Now()
	if isBattlefieldClosedNow(now) {
		return serr.New(serr.CodeBattlefieldClosed, nil)
	}

	battlefield := getBattlefield(clusterId)
	battlefield.mutex.Lock()
	defer battlefield.mutex.Unlock()

	// 배치 가능한 동료인지 확인
	if err := lockedCheckPlaceMate(battlefield, attackerUserId, attackerMateNo); err != nil {
		return err
	}

	zone, ok := battlefield.Zones[zoneNo]
	if !ok {
		return serr.New(serr.CodeInvalidParam,
			fmt.Errorf("(zoneNo: %d, spotIndex: %d, targetUserId: %d)",
				zoneNo, spotIndex, defenderUserId))
	}

	spot, ok := zone.Spots[spotIndex]
	if zone.Row.SpotCount > 0 && ok {
		// 자리 만료되었는지 확인
		err := lockedCheckExpired(clusterId, battlefield, zone, spotIndex)
		if err != nil {
			return err
		}

		// 보호 시간 체크
		placedAt := int32(time.Since(spot.PlaceDt).Seconds())
		if placedAt < zone.Row.ProtectionSec {
			return serr.New(serr.CodeBattlefieldInProtection,
				fmt.Errorf("(remainSec: %d)", zone.Row.ProtectionSec-placedAt))
		}

		// 전투 락 체크
		if !spot.CombatStartDt.IsZero() {
			placedAt := int32(time.Since(spot.CombatStartDt).Seconds())
			if placedAt < zone.Row.CombatLockSec {
				return serr.New(serr.CodeBattlefieldInCombatLock, fmt.Errorf("(remainSec: %d)",
					zone.Row.CombatLockSec-placedAt))
			} else {
				// 락 만료된 경우 전투 종료 처리

				oldAttackerUserInfo, ok := battlefield.Users[spot.AttackerUserId]
				if ok {
					oldAttackerUserInfo.AttackingSpot = nil
				}

				// 히스토리 저장
				if err := addHistory(clusterId, zoneNo, spot.AttackerUserId, spot.UserId, false); err != nil {
					return serr.New(serr.CodeGeneral, err)
				}
			}
		}

		// 클라 서버간에 정보가 안맞는 경우
		if spot.UserId != defenderUserId {
			return serr.New(serr.CodeBattlefieldOutOfSync,
				fmt.Errorf("(zoneNo: %d, spotIndex: %d, targetUserId: %d)",
					zoneNo, spotIndex, defenderUserId))
		}
	}

	// 공격 중인 다른 spot이 있는지 체크
	_, ok = battlefield.Users[attackerUserId]
	if !ok {
		userInfo := &FBattlefieldUserInfo{
			Spots: make([]*FBattlefieldSpot, 0),
			Mates: make(map[cms.FMateNo]*FBattlefieldResult),
		}
		battlefield.Users[attackerUserId] = userInfo
	} else {
		if battlefield.Users[attackerUserId].AttackingSpot != nil {
			return serr.New(serr.CodeBattlefieldAlreadyInAttack,
				fmt.Errorf("(zoneNo: %d, spotIndex: %d, targetUserId: %d)",
					zoneNo, spotIndex, defenderUserId))
		}
	}

	// 자리가 무제한인 존의 경우 바로 배치한다.
	if zone.Row.SpotCount == 0 {
		emptySpotIndex := len(zone.Spots)
		for _, s := range zone.Spots {
			if s.UserId == cms.UserIdInvalid {
				emptySpotIndex = s.Index
				break
			}
		}
		if err := lockedPlaceUser(clusterId, battlefield, attackerUserId, zone, emptySpotIndex,
			attackerMateNo, attackerUserName, attackerGuildName, attackerChatProfileImageNo,
			attackerCombatPower); err != nil {
			return err
		}
		return nil
	}

	// 자리가 비어 있는 경우 바로 배치한다
	if spot == nil || spot.UserId == cms.UserIdInvalid {
		if defenderUserId != cms.UserIdInvalid {
			return serr.New(serr.CodeBattlefieldOutOfSync,
				fmt.Errorf("empty spot (zoneNo: %d, spotIndex: %d, targetUserId: %d)",
					zoneNo, spotIndex, defenderUserId))
		}

		if err := lockedPlaceUser(clusterId, battlefield, attackerUserId, zone, spotIndex,
			attackerMateNo, attackerUserName, attackerGuildName, attackerChatProfileImageNo,
			attackerCombatPower); err != nil {
			return err
		}

		return nil
	}

	// 공격 정보 저장 (전투 락 만료되거나 종료되면 삭제됨)
	spot.CombatStartDt = now
	spot.AttackerUserId = attackerUserId
	battlefield.Users[attackerUserId].AttackingSpot = spot

	return nil
}

func ApplyResult(clusterId cms.FClusterId, zoneNo cms.FBattlefieldZoneNo, spotIndex int,
	attackerUserId cms.FUserId, attackerUserName string, attackerServerId cms.FServerId,
	attackerGuildName string, attackerMateNo cms.FMateNo,
	attackerChatProfileImageNo cms.FChatProfileImageNo, attackerCombatPower float64,
	bWin bool) *serr.FError {

	CheckDailyReset()

	now := time.Now()
	if isBattlefieldClosedNow(now) {
		return serr.New(serr.CodeBattlefieldClosed, nil)
	}

	battlefield := getBattlefield(clusterId)
	battlefield.mutex.Lock()
	defer battlefield.mutex.Unlock()

	zone, ok := battlefield.Zones[zoneNo]
	if !ok {
		return serr.New(serr.CodeInvalidParam,
			fmt.Errorf("(zoneNo: %d, spotIndex: %d, targetUserId: %d, bWin: %t)",
				zoneNo, spotIndex, attackerUserId, bWin))
	}
	spot, ok := zone.Spots[spotIndex]
	if !ok || spot.UserId == cms.UserIdInvalid {
		return serr.New(serr.CodeInvalidParam,
			fmt.Errorf("(zoneNo: %d, spotIndex: %d, targetUserId: %d, bWin: %t)",
				zoneNo, spotIndex, attackerUserId, bWin))
	}

	// userInfo attacking spot 초기화
	userInfo, ok := battlefield.Users[attackerUserId]
	if ok {
		userInfo.AttackingSpot = nil
	}

	// 전투 락 만료 체크
	placedAt := int32(time.Since(spot.CombatStartDt).Seconds())
	if spot.AttackerUserId != attackerUserId ||
		spot.CombatStartDt.IsZero() ||
		placedAt > zone.Row.CombatLockSec {

		addHistory(clusterId, spot.ZoneNo, spot.AttackerUserId, spot.UserId, false)

		return serr.New(serr.CodeBattlefieldCombatLockExpired,
			fmt.Errorf("(zoneNo: %d, spotIndex: %d, targetUserId: %d, bWin: %t, placedAt: %d)",
				zoneNo, spotIndex, attackerUserId, bWin, placedAt))
	}

	// 전투 결과 적용
	defenderUserId := spot.UserId
	if bWin {
		if _, err := lockedWithdrawMate(clusterId, battlefield, zone, spotIndex, false); err != nil {
			return err
		}

		if err := lockedPlaceUser(clusterId, battlefield, attackerUserId, zone, spotIndex,
			attackerMateNo, attackerUserName, attackerGuildName, attackerChatProfileImageNo,
			attackerCombatPower); err != nil {
			return err
		}

		notifier.SendLostBattleField(defenderUserId, zone.No)

	} else {
		spot.AttackerUserId = cms.UserIdInvalid
		spot.CombatStartDt = time.Time{}
	}

	// 히스토리 저장
	if err := addHistory(clusterId, zoneNo, attackerUserId, defenderUserId, bWin); err != nil {
		return serr.New(serr.CodeGeneral, err)
	}

	return nil
}

func WithdrawMate(clusterId cms.FClusterId, zoneNo cms.FBattlefieldZoneNo,
	userId cms.FUserId, mateNo cms.FMateNo) (int, *serr.FError) {

	CheckDailyReset()

	battlefield := getBattlefield(clusterId)
	battlefield.mutex.Lock()
	defer battlefield.mutex.Unlock()

	zone, ok := battlefield.Zones[zoneNo]
	if !ok {
		return 0, serr.New(serr.CodeInvalidParam,
			fmt.Errorf("no zone (clusterId: %d, zoneNo: %d, targetUserId: %d)",
				clusterId, zoneNo, userId))
	}

	userInfo, ok := battlefield.Users[userId]
	if !ok {
		return 0, serr.New(serr.CodeInvalidParam,
			fmt.Errorf("no user info (clusterId: %d, zoneNo: %d, targetUserId: %d)",
				clusterId, zoneNo, userId))
	}
	spotIndex := -1
	for _, spot := range userInfo.Spots {
		if spot.ZoneNo == zoneNo && spot.MateNo == mateNo {
			spotIndex = spot.Index
			break
		}
	}
	if spotIndex == -1 {
		return 0, serr.New(serr.CodeInvalidParam,
			fmt.Errorf("no user spot (clusterId: %d, zoneNo: %d, targetUserId: %d)", clusterId, zoneNo, userId))
	}

	spot, ok := zone.Spots[spotIndex]
	if !ok || spot.UserId == cms.UserIdInvalid {
		return 0, serr.New(serr.CodeInvalidParam,
			fmt.Errorf("no spot(clusterId: %d, zoneNo: %d, spotIndex: %d, targetUserId: %d)",
				clusterId, zoneNo, spotIndex, userId))
	}

	if spot.UserId != userId || spot.MateNo != mateNo {
		return 0, serr.New(serr.CodeInvalidParam,
			fmt.Errorf("not matched mate (clusterId: %d, zoneNo: %d, spotIndex: %d, targetUserId: %d)",
				clusterId, zoneNo, spotIndex, userId))
	}

	durationMin, err := lockedWithdrawMate(clusterId, battlefield, zone, spotIndex, true)
	if err != nil {
		return 0, err
	}

	return durationMin, nil
}

func RewardMatePlacement(clusterId cms.FClusterId, userId cms.FUserId, mateNo cms.FMateNo,
	curRc int) *serr.FError {

	battlefield := getBattlefield(clusterId)
	battlefield.mutex.Lock()
	defer battlefield.mutex.Unlock()

	userInfo, ok := battlefield.Users[userId]
	if !ok {
		return serr.New(serr.CodeInvalidParam,
			fmt.Errorf("no user info (clusterId: %d, targetUserId: %d, mateNo: %d)",
				clusterId, userId, mateNo))
	}
	result, ok := userInfo.Mates[mateNo]
	if !ok {
		return serr.New(serr.CodeInvalidParam,
			fmt.Errorf("no result (clusterId: %d, targetUserId: %d, mateNo: %d)",
				clusterId, userId, mateNo))
	}

	if result.ResetCounter == curRc {
		result.RewardedDurationMin += result.DurationMin
	} else {
		result.ResetCounter = curRc
		result.RewardedDurationMin = 0
	}
	result.ResetCounter = curRc
	result.DurationMin = 0

	return nil
}

func lockedPlaceUser(clusterId cms.FClusterId, bf *FBattlefield, userId cms.FUserId,
	battlefieldZone *FBattlefieldZone, spotIndex int, mateNo cms.FMateNo,
	userName string, guildName string, chatProfileImageNo cms.FChatProfileImageNo,
	power float64) *serr.FError {

	spot, ok := battlefieldZone.Spots[spotIndex]
	if ok && spot.UserId != cms.UserIdInvalid {
		return serr.New(serr.CodeInvalidParam,
			fmt.Errorf("(zoneNo: %d, spotIndex: %d, targetUserId: %d)",
				battlefieldZone.No, spotIndex, userId))
	}

	now := time.Now()
	err := wdb.SaveBattlefield(clusterId, battlefieldZone.No, spotIndex, userId, mateNo, now)
	if err != nil {
		return serr.New(serr.CodeGeneral, err)
	}
	battlefieldZone.Spots[spotIndex] = &FBattlefieldSpot{
		ZoneNo:             battlefieldZone.No,
		Index:              spotIndex,
		UserId:             userId,
		MateNo:             mateNo,
		PlaceDt:            now,
		UserName:           userName,
		GuildName:          guildName,
		ChatProfileImageNo: chatProfileImageNo,
		CombatPower:        power,
		AttackerUserId:     cms.UserIdInvalid,
		CombatStartDt:      time.Time{},
	}

	lockedAddSpotFromUser(bf, battlefieldZone.Spots[spotIndex])

	return nil
}

func GetUserSpots(clusterId cms.FClusterId, userId cms.FUserId) []co.FBattlefieldSpot {
	b := getBattlefield(clusterId)
	b.mutex.Lock()
	defer b.mutex.Unlock()

	userInfo, ok := b.Users[userId]
	if !ok {
		return nil
	}

	spots := make([]co.FBattlefieldSpot, 0, len(userInfo.Spots))
	for _, spot := range userInfo.Spots {
		spots = append(spots, co.FBattlefieldSpot{
			BattlefieldZoneNo:  spot.ZoneNo,
			SpotIndex:          int32(spot.Index),
			UserId:             spot.UserId,
			MateNo:             spot.MateNo,
			PlaceUs:            cms.FI64Id(spot.PlaceDt.Unix()),
			CombatStartUs:      cms.FI64Id(spot.CombatStartDt.Unix()),
			UserName:           spot.UserName,
			GuildName:          spot.GuildName,
			ChatProfileImageNo: spot.ChatProfileImageNo,
			CombatPower:        spot.CombatPower,
		})
	}

	return spots
}

func CheckExpired(clusterId cms.FClusterId, zoneNo cms.FBattlefieldZoneNo,
	spotIndex int) *serr.FError {

	b := getBattlefield(clusterId)
	b.mutex.Lock()
	defer b.mutex.Unlock()

	_, ok := b.Zones[zoneNo]
	if !ok {
		return serr.New(serr.CodeInvalidParam,
			fmt.Errorf("(zoneNo: %d, spotIndex: %d)",
				zoneNo, spotIndex))
	}

	return lockedCheckExpired(clusterId, b, b.Zones[zoneNo], spotIndex)
}

func CheckExpiredUserSpots(clusterId cms.FClusterId, userId cms.FUserId) *serr.FError {
	bf := getBattlefield(clusterId)
	bf.mutex.Lock()
	defer bf.mutex.Unlock()

	userInfo, ok := bf.Users[userId]
	if !ok {
		return nil
	}

	// 전투 락 체크
	if userInfo.AttackingSpot != nil {
		spot := userInfo.AttackingSpot
		zoneRow := bf.Zones[spot.ZoneNo].Row
		if !spot.CombatStartDt.IsZero() {
			placedAt := int32(time.Since(spot.CombatStartDt).Seconds())
			// 락 만료된 경우 전투 종료 처리
			if placedAt >= zoneRow.CombatLockSec {
				oldAttackerUserInfo, ok := bf.Users[spot.AttackerUserId]
				if ok {
					oldAttackerUserInfo.AttackingSpot = nil
				}

				// 히스토리 저장
				if err := addHistory(clusterId, spot.ZoneNo, spot.AttackerUserId, spot.UserId, false); err != nil {
					return serr.New(serr.CodeGeneral, err)
				}
			}
		}
	}

	for _, spot := range userInfo.Spots {
		if err := lockedCheckExpired(clusterId, bf, bf.Zones[spot.ZoneNo], spot.Index); err != nil {
			return err
		}
	}

	return nil
}

func CheckExpiredZoneSpots(clusterId cms.FClusterId, zoneNo cms.FBattlefieldZoneNo) *serr.FError {
	b := getBattlefield(clusterId)
	b.mutex.Lock()
	defer b.mutex.Unlock()
	zone, ok := b.Zones[zoneNo]
	if !ok {
		return serr.New(serr.CodeInvalidParam,
			fmt.Errorf("(zoneNo: %d)", zoneNo))
	}

	for spotIndex := range zone.Spots {
		if err := lockedCheckExpired(clusterId, b, zone, spotIndex); err != nil {
			return err
		}
	}

	return nil
}

func lockedCheckExpired(clusterId cms.FClusterId, bf *FBattlefield,
	battlefieldZone *FBattlefieldZone, spotIndex int) *serr.FError {

	spot, ok := battlefieldZone.Spots[spotIndex]
	if !ok {
		return nil
	}

	if spot.UserId == cms.UserIdInvalid {
		return nil
	}

	// 동료는 하루에 최대 8시간까지만 배치 가능
	duration := int(math.Ceil(time.Since(spot.PlaceDt).Minutes()))
	rewardedDurationMin := lockedGetRewardedDurationMin(bf, spot.UserId, spot.MateNo)
	if duration < gMaxDurationMin-rewardedDurationMin {
		return nil
	}
	duration = gMaxDurationMin - rewardedDurationMin
	if duration <= 0 {
		return serr.New(serr.CodeInvalidParam,
			fmt.Errorf("lockedCheckExpired invalid duration (clusterId: %d, spotIndex: %d, targetUserId: %d, duration: %d)",
				clusterId, spotIndex, spot.UserId, duration))
	}

	rc := world.ResetCounter(cms.ResetContentBattlefieldDaily)
	zapper.Info("[DEBUG] SaveBattlefieldResult - lockedCheckExpired",
		"ClusterId", clusterId,
		"SpotIndex", spotIndex,
		"UserId", int(spot.UserId),
		"ZoneNo", battlefieldZone.No,
		"MateNo", spot.MateNo,
		"RewardedDurationMin", rewardedDurationMin,
		"Rc", rc,
		"Duration", duration)
	err := wdb.SaveBattlefieldResult(clusterId, spotIndex, spot.UserId, battlefieldZone.No,
		spot.MateNo, rc, duration)
	if err != nil {
		return serr.New(serr.CodeGeneral, err)
	}

	lockedAddDuration(bf, spot.UserId, spot.MateNo, duration)
	lockedRemoveSpotFromUser(bf, spot.UserId, spot, clusterId, battlefieldZone, spotIndex)
	spot.UserId = cms.UserIdInvalid

	return nil
}

func lockedGetRewardedDurationMin(bf *FBattlefield, userId cms.FUserId, mateNo cms.FMateNo) int {
	userInfo, ok := bf.Users[userId]
	if !ok {
		return 0
	}

	result, ok := userInfo.Mates[mateNo]
	if !ok {
		return 0
	}

	if result.ResetCounter != world.ResetCounter(cms.ResetContentBattlefieldDaily) {
		return 0
	}

	return result.RewardedDurationMin
}

func lockedAddDuration(bf *FBattlefield, userId cms.FUserId, mateNo cms.FMateNo, durationMin int) {
	userInfo, ok := bf.Users[userId]
	if !ok {
		userInfo = &FBattlefieldUserInfo{
			Spots: make([]*FBattlefieldSpot, 0),
			Mates: make(map[cms.FMateNo]*FBattlefieldResult),
		}
		bf.Users[userId] = userInfo
	}

	result, ok := userInfo.Mates[mateNo]
	if !ok {
		result = &FBattlefieldResult{
			ResetCounter:        world.ResetCounter(cms.ResetContentBattlefieldDaily),
			DurationMin:         0,
			RewardedDurationMin: 0,
		}
		userInfo.Mates[mateNo] = result
	}

	result.DurationMin += durationMin
}

func lockedWithdrawMate(clusterId cms.FClusterId, bf *FBattlefield,
	battlefieldZone *FBattlefieldZone, spotIndex int, self bool) (int, *serr.FError) {

	spot, ok := battlefieldZone.Spots[spotIndex]
	if !ok {
		return 0, nil
	}

	if spot.UserId == cms.UserIdInvalid {
		return 0, nil
	}

	// 동료는 하루에 최대 8시간까지만 배치 가능
	durationMin := int(math.Ceil(time.Since(spot.PlaceDt).Minutes()))
	rewardedDurationMin := lockedGetRewardedDurationMin(bf, spot.UserId, spot.MateNo)
	if durationMin > gMaxDurationMin-rewardedDurationMin {
		durationMin = gMaxDurationMin - rewardedDurationMin
	}

	// 보호 시간x2 만큼의 지나기전에 스스로 철수 불가
	if self && durationMin < int(battlefieldZone.Row.ProtectionSec/30) {
		zapper.Warn("Cannot withdraw mate in protection time",
			"ClusterId", clusterId,
			"SpotIndex", spotIndex,
			"UserId", spot.UserId,
			"ZoneNo", battlefieldZone.No,
			"MateNo", spot.MateNo,
			"DurationMin", durationMin,
			"ProtectionSec", battlefieldZone.Row.ProtectionSec)
	}

	// update db and memory
	zapper.Info("[DEBUG] SaveBattlefieldResult - lockedWithdrawMate",
		"ClusterId", clusterId,
		"SpotIndex", spotIndex,
		"UserId", int(spot.UserId),
		"ZoneNo", battlefieldZone.No,
		"MateNo", spot.MateNo,
		"Self", self,
		"RewardedDurationMin", rewardedDurationMin,
		"DurationMin", durationMin)

	rc := world.ResetCounter(cms.ResetContentBattlefieldDaily)
	err := wdb.SaveBattlefieldResult(clusterId, spotIndex, spot.UserId, battlefieldZone.No,
		spot.MateNo, rc, durationMin)
	if err != nil {
		return 0, serr.New(serr.CodeGeneral, err)
	}

	lockedAddDuration(bf, spot.UserId, spot.MateNo, durationMin)

	lockedRemoveSpotFromUser(bf, spot.UserId, spot, clusterId, battlefieldZone, spotIndex)
	spot.UserId = cms.UserIdInvalid

	return durationMin, nil
}

func lockedCheckPlaceMate(bf *FBattlefield, userId cms.FUserId, mateNo cms.FMateNo) *serr.FError {
	user, ok := bf.Users[userId]
	if !ok {
		return nil
	}

	for _, spot := range user.Spots {
		if spot.MateNo == mateNo {
			return serr.New(serr.CodeBattlefieldCannotPlaceMore,
				fmt.Errorf("lockedCheckPlaceMate already placed (userId: %d, mateNo: %d)", userId, mateNo))
		}
	}

	curPlacedCount := len(bf.Users[userId].Spots)
	for _, result := range bf.Users[userId].Mates {
		if result.DurationMin > 0 {
			curPlacedCount++
		}
	}
	if curPlacedCount >= int(cms.BattlefieldMaxPlaceSpotCount) {
		return serr.New(serr.CodeBattlefieldCannotPlaceMore,
			fmt.Errorf("lockedCheckPlaceMate no place (userId: %d, mateNo: %d, curPlacedCount: %d)",
				userId, mateNo, curPlacedCount))
	}

	// 정산이 아직 안된 동료는 배치 불가
	result, ok := bf.Users[userId].Mates[mateNo]
	if ok && result.DurationMin > 0 {
		return serr.New(serr.CodeInvalidParam,
			fmt.Errorf("lockedCheckPlaceMate not rewarded (userId: %d, mateNo: %d)", userId, mateNo))
	}

	// 동료는 하루에 최대 8시간까지만 배치 가능
	if ok {
		// 배치 시점에 reset counter 가 최신이 아닌 경우 RewardedDurationMin 초기화
		rc := world.ResetCounter(cms.ResetContentBattlefieldDaily)
		if result.ResetCounter != rc {
			result.ResetCounter = rc
			result.RewardedDurationMin = 0
		}
		if lockedGetRewardedDurationMin(bf, userId, mateNo) >= gMaxDurationMin {
			return serr.New(serr.CodeBattlefieldCannotPlaceMore,
				fmt.Errorf("lockedCheckPlaceMate no time (userId: %d, mateNo: %d)", userId, mateNo))
		}
	}

	return nil
}

func lockedAddSpotFromUser(bf *FBattlefield, spot *FBattlefieldSpot) {
	userInfo, ok := bf.Users[spot.UserId]
	if !ok {
		userInfo = &FBattlefieldUserInfo{
			Spots: make([]*FBattlefieldSpot, 0),
			Mates: make(map[cms.FMateNo]*FBattlefieldResult),
		}
	}
	userInfo.Spots = append(userInfo.Spots, spot)
	bf.Users[spot.UserId] = userInfo
}

func lockedRemoveSpotFromUser(bf *FBattlefield, userId cms.FUserId, spot *FBattlefieldSpot,
	clusterId cms.FClusterId, battlefieldZone *FBattlefieldZone, spotIndex int) {

	userInfo, ok := bf.Users[userId]
	if !ok || len(userInfo.Spots) == 0 {
		zapper.Error("User not found in battlefield",
			"ClusterId", clusterId,
			"SlotIndex", spotIndex,
			"UserId", userId,
			"ZoneNo", battlefieldZone.No)
		return
	}

	for i, s := range userInfo.Spots {
		if s == spot {
			lastIdx := len(userInfo.Spots) - 1
			userInfo.Spots[i] = userInfo.Spots[lastIdx]
			userInfo.Spots = userInfo.Spots[:lastIdx]

			bf.Users[userId] = userInfo
			return
		}
	}

	// 못 찾은 경우
	zapper.Error("User spot slice did not contain current spot",
		"ClusterId", clusterId,
		"SlotIndex", spotIndex,
		"UserId", userId,
		"ZoneNo", battlefieldZone.No)
}

// battlefield 함수에서 호출할 경우 최상단에서 호출해야 됨
func CheckDailyReset() *serr.FError {
	gMutex.Lock()
	defer gMutex.Unlock()

	curRc := world.ResetCounter(cms.ResetContentBattlefieldDaily)
	if gSettledDailyResetCounter == curRc {
		return nil
	}

	for clusterId, battlefield := range gBattlefieldByCluster {
		for _, zone := range battlefield.Zones {
			for slotIndex, spot := range zone.Spots {
				if spot.UserId == cms.UserIdInvalid {
					continue
				}

				// 동료는 하루에 최대 8시간까지만 배치 가능
				oldRewardedDurationMin := 0
				userInfo, ok := battlefield.Users[spot.UserId]
				if ok {
					result, ok := userInfo.Mates[spot.MateNo]
					if ok && result.ResetCounter == curRc-1 {
						oldRewardedDurationMin = result.RewardedDurationMin
					}
				}

				duration := int(math.Ceil(time.Since(spot.PlaceDt).Minutes()))
				if duration > gMaxDurationMin-oldRewardedDurationMin {
					duration = gMaxDurationMin - oldRewardedDurationMin
				}

				if duration <= 0 {
					zapper.Error("CheckDailyReset: invalid duration",
						"ClusterId", clusterId,
						"SlotIndex", slotIndex,
						"UserId", spot.UserId,
						"ZoneNo", zone.No,
						"MateNo", spot.MateNo,
						"Duration", duration)
					continue
				}

				zapper.Info("[DEBUG] SaveBattlefieldResult - lockedWithdrawMate",
					"ClusterId", clusterId,
					"SpotIndex", slotIndex,
					"UserId", int(spot.UserId),
					"ZoneNo", zone.No,
					"MateNo", spot.MateNo,
					"Duration", duration,
					"OldRewardedDurationMin", oldRewardedDurationMin)

				if err := wdb.SaveBattlefieldResult(clusterId, slotIndex, spot.UserId, zone.No,
					spot.MateNo, curRc-1, duration); err != nil {
					zapper.Error("InsertBattlefieldResult failed",
						"Error", err,
						"UserId", spot.UserId,
						"ZoneNo", zone.No,
						"MateNo", spot.MateNo,
						"Duration", duration)
				}
			}
		}
	}

	gBattlefieldByCluster = make(map[cms.FClusterId]*FBattlefield)

	lockedLoadBattlefieldResults()

	err := wredis.HSet(wredis.GBattlefieldDailyResetSettleKey, wredis.GResetCounterField, curRc)
	if err != nil {
		return serr.New(serr.CodeGeneral, err)
	}
	gSettledDailyResetCounter = curRc
	zapper.Info("Battlefield daily reset settled", "ResetCounter", curRc)

	return nil
}

func addHistory(clusterId cms.FClusterId, zoneNo cms.FBattlefieldZoneNo, attackerUserId cms.FUserId,
	defenderUserId cms.FUserId, bWin bool) error {

	attackerUserName, attackerServerId, err := wredis.GetHeroNameAndServerId(attackerUserId)
	if err != nil {
		zapper.Error("Failed to get attacker hero info",
			"Error", err,
			"UserId", attackerUserId,
			"attackerUserName", attackerUserName,
			"attackerServerId", attackerServerId,
			"ZoneNo", zoneNo)
		return nil
	}
	defenderUserName, defenderServerId, err := wredis.GetHeroNameAndServerId(defenderUserId)
	if err != nil {
		zapper.Error("Failed to get defender hero info",
			"Error", err,
			"UserId", defenderUserId,
			"defenderUserName", defenderUserName,
			"defenderServerId", defenderServerId,
			"ZoneNo", zoneNo)
		return nil
	}

	attackerGuildName := ""
	defenderGuildName := ""

	attackerGuild := guild.GetGuildByUser(attackerUserId)
	if attackerGuild != nil {
		attackerGuildName = attackerGuild.Name
	}
	defenderGuild := guild.GetGuildByUser(defenderUserId)
	if defenderGuild != nil {
		defenderGuildName = defenderGuild.Name
	}

	return wredis.AddBattlefieldHistory(clusterId, zoneNo,
		attackerUserId, attackerUserName, attackerServerId, attackerGuildName,
		defenderUserId, defenderUserName, defenderServerId, defenderGuildName,
		bWin, cms.FI64Id(time.Now().Unix()))
}

func getBattlefield(clusterId cms.FClusterId) *FBattlefield {
	gMutex.Lock()
	defer gMutex.Unlock()
	ret, ok := gBattlefieldByCluster[clusterId]
	if !ok {
		return lockedAddBattlefield(clusterId)
	}
	return ret
}

// gMutex 잠금 상태에서 호출해야 됨
func lockedAddBattlefield(clusterId cms.FClusterId) *FBattlefield {
	ret := &FBattlefield{
		ClusterId: clusterId,
		Zones:     make(map[cms.FBattlefieldZoneNo]*FBattlefieldZone),
		Users:     make(map[cms.FUserId]*FBattlefieldUserInfo),
	}

	for _, row := range cms.BattlefieldZoneArr {
		zone := &FBattlefieldZone{
			No:    row.No,
			Row:   row,
			Spots: make(map[int]*FBattlefieldSpot),
		}

		ret.Zones[row.No] = zone
	}

	gBattlefieldByCluster[clusterId] = ret
	return ret
}

// gMutex 잠금 상태에서 호출해야 됨
func lockedLoadBattlefieldResults() *serr.FError {
	dbBattlefieldResults, err := wdb.GetAllBattlefieldResults()
	if err != nil {
		return serr.New(serr.CodeGeneral, err)
	}

	curRc := world.ResetCounter(cms.ResetContentBattlefieldDaily)
	for _, result := range dbBattlefieldResults {
		bf, ok := gBattlefieldByCluster[result.ClusterId]
		if !ok {
			lockedAddBattlefield(result.ClusterId)
			bf = gBattlefieldByCluster[result.ClusterId]
		}

		userInfo, ok := bf.Users[result.UserId]
		if !ok {
			userInfo = &FBattlefieldUserInfo{
				Spots: make([]*FBattlefieldSpot, 0),
				Mates: make(map[cms.FMateNo]*FBattlefieldResult),
			}
			bf.Users[result.UserId] = userInfo
		}

		rewardedDurationMin := 0
		if result.ResetCounter == curRc {
			rewardedDurationMin = result.RewardedDurationMin
		}
		userInfo.Mates[result.MateNo] = &FBattlefieldResult{
			ResetCounter:        result.ResetCounter,
			DurationMin:         int(result.DurationMin),
			RewardedDurationMin: rewardedDurationMin,
		}
	}

	return nil
}

// 오픈 시간 체크
func isBattlefieldClosedNow(now time.Time) bool {
	hour := now.Hour()

	beginHour := gconf.ResetCycleHour
	endHour := beginHour + int(cms.BattlefieldOpeningHour)

	if endHour < 24 {
		return hour >= beginHour && hour < endHour
	}

	return hour >= beginHour || hour < endHour-24
}
*/
