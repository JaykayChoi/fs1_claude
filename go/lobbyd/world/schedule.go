package world

import (
	"fs1/cms"
	"fs1/common/zapper"
	"sync"
	"sync/atomic"
	"time"
)

type FResetContent struct {
	Content              cms.EResetContent
	ResetTime            time.Time
	ResetCounter         atomic.Int32
	ResetCycle           cms.EResetCycle
	IsCreated            bool
	NextResetTimeForOnce time.Time
}

// const resetTimeMarginInterval = 5 * time.Minute

// var gResetWg sync.WaitGroup
// var gResetQuitCh chan struct{}
var gResetContents [cms.ResetContentMax]*FResetContent

var gServerResetContents = make(map[cms.FServerId]map[cms.EResetContent]*FResetContent)

// var gNextDailyResetTime time.Time
var gRWMutex sync.RWMutex

func ResetCounter(content cms.EResetContent) int {
	return int(gResetContents[content].ResetCounter.Load())
}

func ServerResetCounter(serverId cms.FServerId, content cms.EResetContent) int {
	gRWMutex.RLock()
	contents, ok := gServerResetContents[serverId]
	gRWMutex.RUnlock()

	if !ok {
		gRWMutex.Lock()
		if err := initServerResetContents(serverId); err != nil {
			zapper.Error("initServerResetContents failed", "ServerId", serverId, "Error", err)
			gRWMutex.Unlock()
			return 0
		}

		contents = gServerResetContents[serverId]
		gRWMutex.Unlock()
	}

	if rc, exists := contents[content]; exists {
		return int(rc.ResetCounter.Load())
	} else {
		zapper.Error("Server reset content not found", "ServerId", serverId, "Content", content)
		return 0
	}
}

// func IncResetCounter(content cms.EResetContent) error {
// 	rc := gResetContents[content]
// 	dbEntry := toDbResetContent(rc)
// 	dbEntry.ResetCounter = int(rc.ResetCounter.Load()) + 1
// 	if err := wdb.UpdateResetContent(dbEntry); err != nil {
// 		return err
// 	}

// 	gResetContents[content].ResetCounter.Add(1)
// 	return nil
// }

// func IncServerResetCounter(serverId cms.FServerId, content cms.EResetContent) error {
// 	gRWMutex.RLock()
// 	contents, ok := gServerResetContents[serverId]
// 	gRWMutex.RUnlock()
// 	if !ok {
// 		return fmt.Errorf("server reset contents not initialized for server %v", serverId)
// 	}

// 	rc, exists := contents[content]
// 	if !exists {
// 		return fmt.Errorf("server reset content not found for server %v, content %v", serverId, content)
// 	}
// 	dbEntry := toDbResetContent(rc)
// 	dbEntry.ResetCounter = int(rc.ResetCounter.Load()) + 1
// 	if err := wdb.UpdateServerResetContent(serverId, dbEntry); err != nil {
// 		return err
// 	}

// 	rc.ResetCounter.Add(1)
// 	return nil
// }

// func initResetContents() error {
// 	gResetQuitCh = make(chan struct{})

// 	for e := cms.EResetContent(0); e < cms.ResetContentMax; e++ {
// 		if cms.IsServerResetContent(e) {
// 			continue
// 		}

// 		dbEntry, err := wdb.GetResetContent(e)
// 		if err == nil {
// 			gResetContents[e] = fromDbResetContent(dbEntry)
// 			continue
// 		}

// 		if !errors.Is(err, sql.ErrNoRows) {
// 			return err
// 		}

// 		dbEntry = &wdb.FResetContent{
// 			Content:      e,
// 			ResetTime:    time.Now(),
// 			ResetCounter: 1,
// 		}

// 		err = wdb.InsertResetContent(dbEntry)
// 		if err != nil {
// 			return err
// 		}
// 		gResetContents[e] = fromDbResetContent(dbEntry)
// 		gResetContents[e].IsCreated = true
// 	}

// 	now := initNextDailyResetTime()

// 	for e, rc := range gResetContents {
// 		if cms.IsServerResetContent(cms.EResetContent(e)) {
// 			continue
// 		}
// 		if err := initResetContentAfterLoad(rc, now); err != nil {
// 			return err
// 		}
// 	}

// 	scheduleResetContent()

// 	zapper.Info("Initialized reset contents", "ResetHour", gconf.ResetCycleHour,
// 		"ResetWeekday", gconf.ResetCycleWeekday, "ResetDay", gconf.ResetCycleDay,
// 		"NextDailyResetTime", gNextDailyResetTime)

// 	return nil
// }

func initServerResetContents(serverId cms.FServerId) error {
	// TODO 구현부 주석 해제해야 됨
	// if _, ok := gServerResetContents[serverId]; ok {
	// 	return nil
	// }

	// gServerResetContents[serverId] = make(map[cms.EResetContent]*FResetContent)

	// for e := cms.EResetContent(0); e < cms.ResetContentMax; e++ {
	// 	if !cms.IsServerResetContent(e) {
	// 		continue
	// 	}

	// 	dbEntry, err := wdb.GetServerResetContent(serverId, e)
	// 	if err == nil {
	// 		gServerResetContents[serverId][e] = fromDbResetContent(dbEntry)
	// 		continue
	// 	}

	// 	if !errors.Is(err, sql.ErrNoRows) {
	// 		return err
	// 	}

	// 	dbEntry = &wdb.FResetContent{
	// 		Content:      e,
	// 		ResetTime:    time.Now(),
	// 		ResetCounter: 1,
	// 	}

	// 	err = wdb.InsertServerResetContent(serverId, dbEntry)
	// 	if err != nil {
	// 		return err
	// 	}
	// 	gServerResetContents[serverId][e] = fromDbResetContent(dbEntry)
	// 	gServerResetContents[serverId][e].IsCreated = true
	// }

	// now := time.Now()
	// for e, rc := range gServerResetContents[serverId] {
	// 	if !cms.IsServerResetContent(cms.EResetContent(e)) {
	// 		continue
	// 	}
	// 	if err := initServerResetContentAfterLoad(rc, serverId, now); err != nil {
	// 		return err
	// 	}
	// }

	// zapper.Info("Initialized server reset contents",
	// 	"ServerId", int(serverId),
	// 	"ResetHour", gconf.ResetCycleHour,
	// 	"ResetWeekday", gconf.ResetCycleWeekday,
	// 	"ResetDay", gconf.ResetCycleDay,
	// 	"NextDailyResetTime", gNextDailyResetTime)

	return nil
}

// func shutdownResetContents() {
// 	close(gResetQuitCh)
// 	gResetWg.Wait()
// }

// func fromDbResetContent(dbEntry *wdb.FResetContent) *FResetContent {
// 	rc := &FResetContent{
// 		Content:   dbEntry.Content,
// 		ResetTime: dbEntry.ResetTime,
// 	}
// 	rc.ResetCounter.Store(int32(dbEntry.ResetCounter))
// 	return rc
// }

// func toDbResetContent(rc *FResetContent) *wdb.FResetContent {
// 	return &wdb.FResetContent{
// 		Content:      rc.Content,
// 		ResetTime:    rc.ResetTime,
// 		ResetCounter: int(rc.ResetCounter.Load()),
// 	}
// }

// func logResetContent(rc *FResetContent, msg string) {
// 	zapper.Info(msg, "Content", rc.Content, "Recent", rc.ResetTime, "Cycle", rc.ResetCycle.String(),
// 		"Counter", rc.ResetCounter.Load())
// }

// func initResetContentAfterLoad(rc *FResetContent, now time.Time) error {
// 	resetCycle, ok := cms.GetResetCycleByResetContent(rc.Content)
// 	if !ok {
// 		return fmt.Errorf("invalid reset content: %v", rc.Content)
// 	}
// 	rc.ResetCycle = resetCycle

// 	setForOnce(rc, now)

// 	if rc.IsCreated {
// 		logResetContent(rc, "Reset created")
// 		return nil
// 	}

// 	switch rc.ResetCycle {
// 	case cms.ResetCycleDaily:
// 		return catchUpDailyResetContent(rc, now)
// 	case cms.ResetCycleWeekly:
// 		return catchUpWeeklyResetContent(rc, now)
// 	case cms.ResetCycleMonthly:
// 		return catchUpMonthlyResetContent(rc, now)
// 	case cms.ResetCycleOnce:
// 		return catchUpOnceResetContent(rc, now)
// 	default:
// 		return fmt.Errorf("invalid reset cycle %v: %v", rc.Content, rc.ResetCycle)
// 	}
// }

// func initServerResetContentAfterLoad(rc *FResetContent, serverId cms.FServerId, now time.Time) error {
// 	resetCycle, ok := cms.GetResetCycleByResetContent(rc.Content)
// 	if !ok {
// 		return fmt.Errorf("invalid reset content: %v", rc.Content)
// 	}
// 	rc.ResetCycle = resetCycle

// 	_, bIsFestival := cms.MapResetContentToFestivalType(rc.Content)
// 	if bIsFestival {
// 		setFestivalNextResetTime(rc, serverId)
// 	} else {
// 		zapper.Error("Invalid server reset content for once cycle",
// 			"Content", rc.Content, "ServerId", serverId)
// 		return fmt.Errorf("invalid server reset content: %v", rc.Content)
// 	}

// 	if rc.IsCreated {
// 		logResetContent(rc, "Reset created")
// 		return nil
// 	}

// 	switch rc.ResetCycle {
// 	case cms.ResetCycleOnce:
// 		return catchUpOnceServerResetContent(serverId, rc, now)
// 	default:
// 		return fmt.Errorf("invalid reset cycle %v: %v", rc.Content, rc.ResetCycle)
// 	}
// }

// func initNextDailyResetTime() time.Time {
// 	now := time.Now()
// 	today := timeop.TimeAtHour(now, gconf.ResetCycleHour)

// 	if now.Before(today) {
// 		gNextDailyResetTime = today
// 		return now
// 	}

// 	tomorrow := today.AddDate(0, 0, 1)
// 	gNextDailyResetTime = tomorrow
// 	return now
// }

// func catchUpDailyResetContent(rc *FResetContent, now time.Time) error {
// 	today := timeop.TimeAtHour(now, gconf.ResetCycleHour)
// 	yesterday := today.AddDate(0, 0, -1)

// 	// missed yesterday
// 	if rc.ResetTime.Before(yesterday) {
// 		rc.ResetTime = now
// 		rc.ResetCounter.Add(1)
// 		logResetContent(rc, "Reset now to catch up yesterday")
// 		return wdb.UpdateResetContent(toDbResetContent(rc))
// 	}

// 	if now.Before(today) {
// 		// today to do
// 		logResetContent(rc, "Reset scheduled today")
// 		return nil
// 	}

// 	// today passed

// 	// missed today
// 	if rc.ResetTime.Before(today) {
// 		rc.ResetTime = now
// 		rc.ResetCounter.Add(1)
// 		logResetContent(rc, "Reset now to catch up today")
// 		return wdb.UpdateResetContent(toDbResetContent(rc))
// 	}

// 	// today done
// 	logResetContent(rc, "Reset scheduled tomorrow")
// 	return nil
// }

// func catchUpWeeklyResetContent(rc *FResetContent, now time.Time) error {
// 	today := timeop.TimeAtHour(now, gconf.ResetCycleHour)
// 	yesterday := today.AddDate(0, 0, -1)

// 	// check only for today and yesterday

// 	if yesterday.Weekday() == gconf.ResetCycleWeekday {
// 		// missed yesterday
// 		if rc.ResetTime.Before(yesterday) {
// 			rc.ResetTime = now
// 			rc.ResetCounter.Add(1)
// 			logResetContent(rc, "Reset now to catch up yesterday")
// 			return wdb.UpdateResetContent(toDbResetContent(rc))
// 		}

// 		logResetContent(rc, "Reset scheduled after 6 days")
// 		return nil
// 	}

// 	if today.Weekday() == gconf.ResetCycleWeekday {
// 		if now.Before(today) {
// 			// today to do
// 			logResetContent(rc, "Reset scheduled today")
// 			return nil
// 		}

// 		// today passed

// 		// missed today
// 		if rc.ResetTime.Before(today) {
// 			rc.ResetTime = now
// 			rc.ResetCounter.Add(1)
// 			logResetContent(rc, "Reset now to catch up today")
// 			return wdb.UpdateResetContent(toDbResetContent(rc))
// 		}

// 		// today done
// 		logResetContent(rc, "Reset scheduled next week")
// 		return nil
// 	}

// 	days := int(gconf.ResetCycleWeekday-today.Weekday()+7) % 7
// 	logResetContent(rc, "Reset scheduled after "+strconv.Itoa(days)+" days")
// 	return nil
// }

// func catchUpMonthlyResetContent(rc *FResetContent, now time.Time) error {
// 	today := timeop.TimeAtHour(now, gconf.ResetCycleHour)
// 	yesterday := today.AddDate(0, 0, -1)

// 	// check only for today and yesterday

// 	if yesterday.Day() == gconf.ResetCycleDay {
// 		// missed yesterday
// 		if rc.ResetTime.Before(yesterday) {
// 			rc.ResetTime = now
// 			rc.ResetCounter.Add(1)
// 			logResetContent(rc, "Reset now to catch up yesterday")
// 			return wdb.UpdateResetContent(toDbResetContent(rc))
// 		}

// 		nextDay := yesterday.AddDate(0, 1, 0)
// 		days := int(nextDay.Sub(today).Hours() / 24)
// 		logResetContent(rc, "Reset scheduled after "+strconv.Itoa(days)+" days")
// 		return nil
// 	}

// 	if today.Day() == gconf.ResetCycleDay {
// 		if now.Before(today) {
// 			// today to do
// 			logResetContent(rc, "Reset scheduled today")
// 			return nil
// 		}

// 		// today passed

// 		// missed today
// 		if rc.ResetTime.Before(today) {
// 			rc.ResetTime = now
// 			rc.ResetCounter.Add(1)
// 			logResetContent(rc, "Reset now to catch up today")
// 			return wdb.UpdateResetContent(toDbResetContent(rc))
// 		}

// 		// today done
// 		logResetContent(rc, "Reset scheduled next month")
// 		return nil
// 	}

// 	if today.Day() < gconf.ResetCycleDay {
// 		days := gconf.ResetCycleDay - today.Day()
// 		logResetContent(rc, "Reset scheduled after "+strconv.Itoa(days)+" days")
// 		return nil
// 	}

// 	thisMonth := timeop.TimeAtDay(today, gconf.ResetCycleDay, gconf.ResetCycleHour)
// 	nextDay := thisMonth.AddDate(0, 1, 0)
// 	days := int(nextDay.Sub(today).Hours() / 24)
// 	logResetContent(rc, "Reset scheduled after "+strconv.Itoa(days)+" days")

// 	return nil
// }

// func catchUpOnceResetContent(rc *FResetContent, now time.Time) error {
// 	targetResetTime := rc.NextResetTimeForOnce
// 	lastResetTime := rc.ResetTime

// 	if targetResetTime.Equal(timeop.ReasonableEndDate) {
// 		// 유효하지 않은 스퀘줄
// 		return nil
// 	}

// 	if now.Before(targetResetTime) {
// 		// 아직 리셋 시간이 아님
// 		return nil
// 	}

// 	if lastResetTime.Equal(targetResetTime) || targetResetTime.Before(lastResetTime) {
// 		// 이미 리셋됨
// 		return nil
// 	}

// 	// 리셋을 놓친 경우
// 	rc.ResetTime = now
// 	rc.ResetCounter.Add(1)
// 	logResetContent(rc, "Reset now to catch up")
// 	return wdb.UpdateResetContent(toDbResetContent(rc))
// }

// func catchUpOnceServerResetContent(serverId cms.FServerId, rc *FResetContent, now time.Time) error {
// 	targetResetTime := rc.NextResetTimeForOnce
// 	lastResetTime := rc.ResetTime

// 	if targetResetTime.Equal(timeop.ReasonableEndDate) {
// 		// 유효하지 않은 스퀘줄
// 		return nil
// 	}

// 	if now.Before(targetResetTime) {
// 		// 아직 리셋 시간이 아님
// 		return nil
// 	}

// 	if lastResetTime.Equal(targetResetTime) || targetResetTime.Before(lastResetTime) {
// 		// 이미 리셋됨
// 		return nil
// 	}

// 	// 리셋을 놓친 경우
// 	rc.ResetTime = now
// 	rc.ResetCounter.Add(1)
// 	logResetContent(rc, "Server reset now to catch up")
// 	return wdb.UpdateServerResetContent(serverId, toDbResetContent(rc))
// }

// func updateResetContentDaily(rc *FResetContent) {
// 	if !shouldResetContentDaily(rc) {
// 		return
// 	}

// 	dbEntry := newDbResetContentToUpdate(rc)
// 	err := wdb.UpdateResetContent(dbEntry)
// 	if err != nil {
// 		zapper.Error("Failed to update reset content", "Content", rc.Content, "Error", err)
// 		return
// 	}

// 	applyResetContentDaily(rc)
// }

// func updateServerResetContentDaily(rc *FResetContent, serverId cms.FServerId) {
// 	if !shouldResetContentDaily(rc) {
// 		return
// 	}

// 	dbEntry := newDbResetContentToUpdate(rc)
// 	err := wdb.UpdateServerResetContent(serverId, dbEntry)
// 	if err != nil {
// 		zapper.Error("Failed to update server reset content", "Content", rc.Content, "Error", err)
// 		return
// 	}

// 	applyResetContentDaily(rc)
// }

// func shouldResetContentDaily(rc *FResetContent) bool {
// 	switch rc.ResetCycle {
// 	case cms.ResetCycleWeekly:
// 		if gNextDailyResetTime.Weekday() != gconf.ResetCycleWeekday {
// 			return false
// 		}
// 	case cms.ResetCycleMonthly:
// 		if gNextDailyResetTime.Day() != gconf.ResetCycleDay {
// 			return false
// 		}
// 	case cms.ResetCycleOnce:
// 		if gNextDailyResetTime.Before(rc.NextResetTimeForOnce) {
// 			return false
// 		}
// 	}

// 	return true
// }

// func newDbResetContentToUpdate(rc *FResetContent) *wdb.FResetContent {
// 	dbEntry := toDbResetContent(rc)
// 	dbEntry.ResetCounter = int(rc.ResetCounter.Load()) + 1
// 	dbEntry.ResetTime = gNextDailyResetTime
// 	return dbEntry
// }

// func applyResetContentDaily(rc *FResetContent) {
// 	if rc.ResetCycle == cms.ResetCycleOnce {
// 		rc.NextResetTimeForOnce = timeop.ReasonableEndDate
// 	}

// 	rc.ResetTime = gNextDailyResetTime
// 	rc.ResetCounter.Add(1)

// 	logResetContent(rc, "Reset updated")
// }

// func setForOnce(rc *FResetContent, _ time.Time) {
// 	if rc.ResetCycle != cms.ResetCycleOnce {
// 		return
// 	}

// 	if rc.Content == cms.ResetContentEvent1 || rc.Content == cms.ResetContentEvent2 {
// 		var eventTemplatePack *cms.FEventTemplatePackRow
// 		for _, row := range cms.EventTemplatePackArr {
// 			if row.ResetContent != rc.Content {
// 				continue
// 			}
// 			if row.ExpireDate.Before(rc.ResetTime) {
// 				continue
// 			}
// 			if eventTemplatePack == nil {
// 				eventTemplatePack = row
// 			} else {
// 				if row.ExpireDate.Before(eventTemplatePack.ExpireDate) {
// 					eventTemplatePack = row
// 				}
// 			}
// 		}

// 		if eventTemplatePack != nil {
// 			rc.NextResetTimeForOnce = eventTemplatePack.ExpireDate
// 		} else {
// 			rc.NextResetTimeForOnce = timeop.ReasonableEndDate
// 		}

// 		logResetContent(rc,
// 			fmt.Sprintf("Reset scheduled %s %s by event",
// 				rc.Content.String(),
// 				rc.NextResetTimeForOnce.String()))
// 	} else {
// 		zapper.Error("Invalid reset content for once cycle", "Content", rc.Content)
// 	}
// }

// func setFestivalNextResetTime(rc *FResetContent, serverId cms.FServerId) {
// 	festivalType, bIsFestival := cms.MapResetContentToFestivalType(rc.Content)
// 	if !bIsFestival {
// 		return
// 	}

// 	festivalScheduleRow := cms.FestivalScheduleByType[festivalType]

// 	rankingType, _ := cms.MapFestivalTypeToRankingType(festivalType)
// 	rankingPackRow := cms.RankingPackRowsByType[rankingType]

// 	if festivalScheduleRow != nil && rankingPackRow != nil {
// 		rc.NextResetTimeForOnce =
// 			cms.GetFestivalEndDate(festivalScheduleRow,
// 				int32(server.CalcAge(server.GetServerCreatedDt(serverId), rc.ResetTime)),
// 				gconf.ResetCycleHour, rc.ResetTime)
// 	} else {
// 		rc.NextResetTimeForOnce = timeop.ReasonableEndDate
// 	}

// 	logResetContent(rc,
// 		fmt.Sprintf("Reset scheduled %s %s by time",
// 			rc.Content.String(),
// 			rc.NextResetTimeForOnce.String()))
// }

// func dailyUpdateResetContents() {
// 	for e, rc := range gResetContents {
// 		if cms.IsServerResetContent(cms.EResetContent(e)) {
// 			continue
// 		}
// 		updateResetContentDaily(rc)
// 	}
// }

// func dailyUpdateServerResetContents() {
// 	gRWMutex.RLock()
// 	defer gRWMutex.RUnlock()

// 	for serverId, contents := range gServerResetContents {
// 		for e, rc := range contents {
// 			if !cms.IsServerResetContent(e) {
// 				continue
// 			}
// 			updateServerResetContentDaily(rc, serverId)
// 		}
// 	}
// }

// // 리셋 시간을 재설정하고 스퀘줄을 바로 실행
// func ApplyCheatServerAge(serverId cms.FServerId, ageDiff int) error {
// 	gRWMutex.RLock()
// 	contents, ok := gServerResetContents[serverId]
// 	gRWMutex.RUnlock()

// 	if !ok {
// 		return fmt.Errorf("server reset contents not initialized for server %v", serverId)
// 	}

// 	for e, rc := range contents {
// 		if !cms.IsServerResetContent(e) {
// 			continue
// 		}

// 		rc.NextResetTimeForOnce = rc.NextResetTimeForOnce.AddDate(0, 0, -ageDiff)

// 		logResetContent(rc,
// 			fmt.Sprintf("Reset scheduled %s %s by cheat",
// 				rc.Content.String(),
// 				rc.NextResetTimeForOnce.String()))
// 	}

// 	dailyUpdateServerResetContents()

// 	return nil
// }

// func scheduleResetContent() {
// 	gResetWg.Add(1)

// 	go func() {
// 	WAIT:
// 		for {
// 			durationUntilNextReset := time.Until(gNextDailyResetTime)
// 			if durationUntilNextReset < 0 {
// 				durationUntilNextReset = 0
// 			}

// 			timer := time.NewTimer(durationUntilNextReset)

// 			select {
// 			case <-gResetQuitCh:
// 				timer.Stop()
// 				break WAIT
// 			case <-timer.C:
// 				dailyUpdateResetContents()
// 				dailyUpdateServerResetContents()

// 				gNextDailyResetTime = gNextDailyResetTime.AddDate(0, 0, 1)
// 			}
// 		}

// 		gResetWg.Done()
// 	}()
// }
