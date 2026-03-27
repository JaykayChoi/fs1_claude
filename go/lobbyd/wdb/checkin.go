package wdb

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"database/sql"
	"fmt"
	"fs1/cms"
	"fs1/common/dbe"
	"fs1/common/zapper"
	"fs1/lobbyd/gconf"
	"fs1/lobbyd/genv"
	"time"
)

type FResetOnlineCheckIns struct {
	UserId       cms.FUserId
	OnlineCount  int
	CheckInTime  time.Time
	AffectedRows int
}

type FRewardOnlineCheckIn struct {
	UserId    cms.FUserId
	Online    *genv.FOnlineCheckIn
	ItemDiff  *genv.FItemDiff
	TrackDiff *genv.FTrackDiff
}

type FRewardOnOfflineAd struct {
	UserId    cms.FUserId
	ItemDiff  *genv.FItemDiff
	Consume   *FConsumeAdTicket
	TrackDiff *genv.FTrackDiff
}

type FRewardRoulette struct {
	UserId   cms.FUserId
	ItemDiff *genv.FItemDiff
	Roulette *genv.FRoulette
	Consume  *FConsumeItemTicket
}

type FResetTickets struct {
	ResetAdTickets   []*FResetAdTicket
	ResetItemTickets []*FResetItemTicket
}

type FResetAdTicket struct {
	Row          *cms.FContentTicketRow
	ResetCounter int
	ResetTime    time.Time

	MaxAmountBoost int
}

type FResetItemTicket struct {
	Row          *cms.FContentTicketRow
	ResetCounter int
	ResetTime    time.Time

	MaxAmountBoost int
	DurationBoost  int
}

type FConsumeAdTicket struct {
	Row          *cms.FContentTicketRow
	Amount       int
	ConsumedTime time.Time
	ResetCounter int
	ResetTime    time.Time
	IsLoaded     bool

	MaxAmountBoost int
}

type FConsumeItemTicket struct {
	Row          *cms.FContentTicketRow
	ConsumedTime time.Time
	ResetCounter int
	ResetTime    time.Time

	MaxAmountBoost int
	DurationBoost  int
}

func GetCheckIn(userId cms.FUserId) (*genv.FCheckIn, error) {
	myCheckIn := genv.NewCheckIn()

	if err := getAdTickets(userId, myCheckIn); err != nil {
		return nil, err
	}

	if err := getItemTickets(userId, myCheckIn); err != nil {
		return nil, err
	}

	if err := getDailyCheckIns(userId, myCheckIn); err != nil {
		return nil, err
	}

	if err := getOnlineCheckIns(userId, myCheckIn); err != nil {
		return nil, err
	}

	if err := getRoulettes(userId, myCheckIn); err != nil {
		return nil, err
	}

	return myCheckIn, nil
}

func GetRankingCheckIn(serverId cms.FServerId, userId cms.FUserId, myCheckIn *genv.FCheckIn) error {
	if err := getRankingRewardsToCheckIn(userId, myCheckIn); err != nil {
		return err
	}

	return getRankCandiToCheckIn(serverId, userId, myCheckIn)
}

func InsertDailyCheckIn(userId cms.FUserId, daily *genv.FDailyCheckIn) error {
	const query string = `
	INSERT INTO daily_check_ins (user_id, pack_no, reset_counter)
	VALUES (?, ?, ?)
	`

	return gDbe.ModifySingle(query, userId, daily.Row.No, daily.ResetCounter)
}

func ResetDailyCheckIn(userId cms.FUserId,
	day *genv.FDailyCheckIn, row *cms.FDailyRewardPackRow,
	resetCounter, checkInStep, rewardedStep int) error {

	const query1 string = `
	UPDATE daily_check_ins SET reset_counter = ?, check_in_step = ?, rewarded_step = ?,
	  updated_dt = CURRENT_TIMESTAMP()
	WHERE user_id = ? AND pack_no = ?
	`

	const query2 string = `
	UPDATE daily_check_ins SET pack_no = ?, reset_counter = ?, check_in_step = ?, rewarded_step = ?,
	  updated_dt = CURRENT_TIMESTAMP()
	WHERE user_id = ? AND pack_no = ?
	`

	if day.Row.Index == row.Index {
		return gDbe.ModifySingle(query1, resetCounter, checkInStep, rewardedStep, userId, day.Row.No)
	}

	return gDbe.ModifySingle(query2, row.No, resetCounter, checkInStep, rewardedStep,
		userId, day.Row.No)
}

func RewardDailyCheckIn(userId cms.FUserId,
	day *genv.FDailyCheckIn, itemDiff *genv.FItemDiff) error {

	const query string = `
	UPDATE daily_check_ins SET rewarded_step = ?, updated_dt = CURRENT_TIMESTAMP()
	WHERE user_id = ? AND pack_no = ?
	`

	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	saveInventoryBatch(userId, itemDiff, batch)

	batch.ModifySingle(query, day.CheckInStep, userId, day.Row.No)

	return batch.End()
}

func InsertOnlineCheckIn(userId cms.FUserId, online *genv.FOnlineCheckIn) error {
	const query string = `
	INSERT INTO online_check_ins (user_id, pack_no, check_in_dt, reward_seed)
	VALUES (?, ?, ?, ?)
	`

	return gDbe.ModifySingle(query, userId, online.Row.No, online.CheckInTime,
		online.RewardRng.State())
}

func ResetOnlineCheckIns(reset *FResetOnlineCheckIns) error {
	const query string = `
	UPDATE online_check_ins SET check_in_dt = ?, reward_count = reward_count + ?,
		updated_dt = CURRENT_TIMESTAMP()
	WHERE user_id = ?
	`

	return gDbe.ModifyN(reset.AffectedRows, query,
		reset.CheckInTime, reset.OnlineCount, reset.UserId)
}

func ResetOnlineCheckInWithOfflineReward(reset *FResetOnlineCheckIns,
	itemDiff *genv.FItemDiff, trackDiff *genv.FTrackDiff) error {

	const query string = `
	UPDATE online_check_ins SET check_in_dt = ?, reward_count = reward_count + ?,
		updated_dt = CURRENT_TIMESTAMP()
	WHERE user_id = ?
	`

	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	saveInventoryBatch(reset.UserId, itemDiff, batch)
	saveTrackDiffBatch(reset.UserId, trackDiff, batch)

	batch.ModifyN(reset.AffectedRows, query,
		reset.CheckInTime, reset.OnlineCount, reset.UserId)

	return batch.End()
}

func RewardOnlineCheckIn(reward *FRewardOnlineCheckIn) error {

	const query string = `
	UPDATE online_check_ins SET reward_seed = ?, reward_count = 0,
		updated_dt = CURRENT_TIMESTAMP()
	WHERE user_id = ? AND pack_no = ?
	`

	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	saveInventoryBatch(reward.UserId, reward.ItemDiff, batch)
	saveTrackDiffBatch(reward.UserId, reward.TrackDiff, batch)

	batch.ModifySingle(query, reward.Online.RewardRng.State(), reward.UserId, reward.Online.Row.No)

	return batch.End()
}

func RewardOnOfflineAd(reward *FRewardOnOfflineAd) error {
	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	saveInventoryBatch(reward.UserId, reward.ItemDiff, batch)
	saveTrackDiffBatch(reward.UserId, reward.TrackDiff, batch)
	consumeAdTicketBatch(reward.UserId, reward.Consume, batch)

	return batch.End()
}

func ResetAdTicket(userId cms.FUserId, reset *FResetAdTicket) error {
	const query string = `
	UPDATE ad_tickets SET amount = ?, reset_counter = ?, reset_dt = ?
	WHERE user_id = ? AND ticket_no = ?
	`

	return gDbe.ModifySingle(query, reset.Row.MaxTicketAmount,
		reset.ResetCounter, reset.ResetTime, userId, reset.Row.No)
}

func CheckInItemTickets(userId cms.FUserId,
	resets []*FResetItemTicket, itemDiff *genv.FItemDiff) error {

	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	saveInventoryBatch(userId, itemDiff, batch)
	resetItemTicketsBatch(userId, resets, batch)

	return batch.End()
}

func RewardRoulette(reward *FRewardRoulette) error {
	batch, err := gDbe.NewBatch()
	if err != nil {
		return err
	}

	saveInventoryBatch(reward.UserId, reward.ItemDiff, batch)
	consumeItemTicketBatch(reward.UserId, reward.Consume, batch)

	if reward.Roulette != nil {
		const query string = `
		INSERT INTO
			roulettes (user_id, pack_no, reset_counter, try_count)
		VALUES
			(?, ?, ?, ?)
		ON DUPLICATE KEY UPDATE
			reset_counter = VALUES(reset_counter),
			try_count = VALUES(try_count),
			updated_dt = CURRENT_TIMESTAMP()
		`

		batch.ModifyN(1, query,
			reward.UserId, reward.Roulette.Row.No,
			reward.Roulette.ResetCounter, reward.Roulette.TryCount+1)
	}

	return batch.End()
}

func RemoveOldItemTicketsAndItems() error {
	const query string = `
	DELETE FROM item_tickets WHERE ticket_no = ? AND version < ?
	`

	const query2 string = `
	DELETE FROM items WHERE item_no = ?
	`

	for _, row := range cms.ItemTicketRows {
		n, err := gDbe.Modify(query, row.No, row.Version)
		if err != nil {
			return err
		}

		if n <= 0 {
			continue
		}

		zapper.Info("Removed old item tickets", "TicketNo", row.No, "Version", row.Version, "Count", n)

		n2, err := gDbe.Modify(query2, row.TicketItemNo)
		if err != nil {
			return err
		}

		if n == n2 {
			zapper.Info("Removed old item tickets items", "ItemNo", row.TicketItemNo, "Count", n2)
		} else {
			return fmt.Errorf("item ticket %d removed count %d does not match item %d removed count %d",
				row.No, n, row.TicketItemNo, n2)
		}
	}

	return nil
}

func getAdTickets(userId cms.FUserId, myCheckIn *genv.FCheckIn) error {
	const query string = `
	SELECT ticket_no, amount, consumed_dt, reset_counter, reset_dt FROM ad_tickets
	WHERE user_id = ?
	`

	rows, err := gDbe.Query(query, userId)
	if err != nil {
		return err
	}
	defer rows.Close()

	for rows.Next() {
		var tn, am, rc int
		var cdt sql.NullTime
		var rdt time.Time
		err := rows.Scan(&tn, &am, &cdt, &rc, &rdt)
		if err != nil {
			return err
		}

		no := cms.FContentTicketNo(tn)
		index, ticketRow := cms.GetAdTicket(no)
		if ticketRow == nil {
			return fmt.Errorf("ad_tickets table has invalid ContentTicketNo: %d", tn)
		}

		ticket := myCheckIn.AdTickets[index]
		ticket.Amount = am
		ticket.ConsumedTime = dbe.ToTime(&cdt)
		ticket.ResetCounter = rc
		ticket.ResetTime = rdt
		ticket.IsLoaded = true
	}

	return rows.Err()
}

func getItemTickets(userId cms.FUserId, myCheckIn *genv.FCheckIn) error {
	const query string = `
	SELECT ticket_no, consumed_dt, reset_counter, reset_dt FROM item_tickets
	WHERE user_id = ?
	`

	rows, err := gDbe.Query(query, userId)
	if err != nil {
		return err
	}
	defer rows.Close()

	for rows.Next() {
		var tn, rc int
		var cdt sql.NullTime
		var rdt time.Time
		err := rows.Scan(&tn, &cdt, &rc, &rdt)
		if err != nil {
			return err
		}

		no := cms.FContentTicketNo(tn)
		ticketRow := cms.GetItemTicket(no)
		if ticketRow == nil {
			return fmt.Errorf("item_tickets table has invalid ContentTicketNo: %d", tn)
		}

		ticket := &genv.FItemTicket{
			FCoreTicket: genv.FCoreTicket{
				Row:          ticketRow,
				ConsumedTime: dbe.ToTime(&cdt),
				ResetCounter: rc,
				ResetTime:    rdt,
			},
		}

		myCheckIn.MapByItemTicket[no] = ticket
	}

	return rows.Err()
}

func getDailyCheckIns(userId cms.FUserId, myCheckIn *genv.FCheckIn) error {
	const query string = `
	SELECT pack_no, reset_counter, check_in_step, rewarded_step FROM daily_check_ins
	WHERE user_id = ?
	`

	rows, err := gDbe.Query(query, userId)
	if err != nil {
		return err
	}
	defer rows.Close()

	for rows.Next() {
		var pn, rc, cis, rs int
		err := rows.Scan(&pn, &rc, &cis, &rs)
		if err != nil {
			return err
		}

		no := cms.FDailyRewardPackNo(pn)
		packRow := cms.DailyRewardPack[no]
		if packRow == nil {
			return fmt.Errorf("daily_check_ins table has invalid DailyRewardPackNo: %d", pn)
		}

		checkIn := &genv.FDailyCheckIn{
			Row:          packRow,
			ResetCounter: rc,
			CheckInStep:  cis,
			RewardedStep: rs,
		}

		myCheckIn.MapByDaily[no] = checkIn
	}

	return rows.Err()
}

func getOnlineCheckIns(userId cms.FUserId, myCheckIn *genv.FCheckIn) error {
	const query string = `
	SELECT pack_no, check_in_dt, reward_seed, reward_count FROM online_check_ins
	WHERE user_id = ?
	`

	rows, err := gDbe.Query(query, userId)
	if err != nil {
		return err
	}
	defer rows.Close()

	for rows.Next() {
		var pn, rc int
		var seed []byte
		var cit time.Time
		err := rows.Scan(&pn, &cit, &seed, &rc)
		if err != nil {
			return err
		}

		no := cms.FTimeRewardPackNo(pn)
		packRow := cms.TimeRewardPack[no]
		if packRow == nil || packRow.TimeRewardType != cms.TimeRewardTypeOnline {
			return fmt.Errorf("online_check_ins table has invalid TimeRewardPackNo: %d", pn)
		}

		checkIn := &genv.FOnlineCheckIn{
			Row:         packRow,
			CheckInTime: cit,
			RewardRng:   dbe.NewRng(seed),
			RewardCount: rc,
			AccItems:    make(map[cms.FItemNo]*gconf.FItem),
		}

		myCheckIn.MapByOnline[no] = checkIn
	}

	return rows.Err()
}

func getRoulettes(userId cms.FUserId, myCheckIn *genv.FCheckIn) error {
	const query string = `
	SELECT pack_no, reset_counter, try_count FROM roulettes
	WHERE user_id = ?
	`

	rows, err := gDbe.Query(query, userId)
	if err != nil {
		return err
	}
	defer rows.Close()

	for rows.Next() {
		var pn, rc, tc int
		err := rows.Scan(&pn, &rc, &tc)
		if err != nil {
			return err
		}

		no := cms.FRoulettePackNo(pn)
		packRow := cms.RoulettePack[no]
		if packRow == nil {
			zapper.Warn("Roulettes table has invalid RoulettePackNo", "UserId", int(userId), "RoulettePackNo", pn)
			continue
		}

		roulette := &genv.FRoulette{
			Row:          packRow,
			ResetCounter: rc,
			TryCount:     tc,
		}

		myCheckIn.Roulettes[no] = roulette
	}

	return rows.Err()
}

func resetAdTicketsBatch(userId cms.FUserId, adResets []*FResetAdTicket, batch dbe.IBatch) {
	const query string = `
	UPDATE ad_tickets SET amount = ?, reset_counter = ?, reset_dt = ?
	WHERE user_id = ? AND ticket_no = ?
	`

	for _, adReset := range adResets {
		// adReset의 부스트 필드에는 limit를 사용해 clamp된 값이 들어 있다.
		amount := adReset.Row.MaxTicketAmount + int32(adReset.MaxAmountBoost)
		batch.ModifySingle(query, amount,
			adReset.ResetCounter, adReset.ResetTime, userId, adReset.Row.No)
	}
}

func resetItemTicketsBatch(userId cms.FUserId, itemResets []*FResetItemTicket,
	batch dbe.IBatch) {

	if len(itemResets) < 1 {
		return
	}

	builder := dbe.NewInsUpdBuilder("item_tickets",
		[]string{"user_id", "ticket_no", "version", "reset_counter", "reset_dt"})

	for _, reset := range itemResets {
		builder.AddValues(userId, reset.Row.No, reset.Row.Version, reset.ResetCounter, reset.ResetTime)
	}

	builder.AddUpdate("version = VALUES(version)")
	builder.AddUpdate("reset_counter = VALUES(reset_counter)")
	builder.AddUpdate("reset_dt = VALUES(reset_dt)")

	query, vals := builder.Build()
	batch.ModifyN(builder.RowCount(), query, vals...)
}

func consumeAdTicketBatch(userId cms.FUserId, consume *FConsumeAdTicket, batch dbe.IBatch) {

	const update string = `
	UPDATE ad_tickets SET amount = ?, consumed_dt = ?, reset_counter = ?, reset_dt = ?
	WHERE user_id = ? AND ticket_no = ?
	`

	if consume.IsLoaded {
		batch.ModifySingle(update, consume.Amount, consume.ConsumedTime,
			consume.ResetCounter, consume.ResetTime, userId, consume.Row.No)
		return
	}

	const insert string = `
	INSERT INTO ad_tickets (user_id, ticket_no, amount, consumed_dt, reset_counter, reset_dt)
	VALUES (?, ?, ?, ?, ?, ?)
	`

	batch.ModifySingle(insert, userId, consume.Row.No, consume.Amount, consume.ConsumedTime,
		consume.ResetCounter, consume.ResetTime)
}

func consumeItemTicketBatch(userId cms.FUserId, consume *FConsumeItemTicket,
	batch dbe.IBatch) {

	const update string = `
	UPDATE item_tickets SET consumed_dt = ?, reset_counter = ?, reset_dt = ?
	WHERE user_id = ? AND ticket_no = ?
	`

	batch.ModifySingle(update, consume.ConsumedTime,
		consume.ResetCounter, consume.ResetTime, userId, consume.Row.No)
}
*/
