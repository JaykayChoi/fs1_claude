package wmail

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"database/sql"
	"errors"
	"fmt"
	"fs1/cms"
	"fs1/common/container"
	"fs1/common/num"
	"fs1/common/sqflake"
	"fs1/common/timeop"
	"fs1/common/zapper"
	"fs1/lobbyd/gconf"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"
	"fs1/proto/co"
	"time"
)

var gIdGen *sqflake.FGen
var gEpochTime time.Time

func Init() {
	gIdGen = sqflake.NewGen(gconf.SqflakeNodeId)
	gEpochTime = time.Date(sqflake.SqEpochYear, sqflake.SqEpochMonth, sqflake.SqEpochDay,
		int(sqflake.SqEpochHour), 0, 0, 0, time.UTC)
}

func GenId() cms.FMailId {
	return cms.FMailId(gIdGen.Next())
}

func ToProtoMails(src *genv.FMailbox) []co.FMail {
	ret := make([]co.FMail, 0, num.Min(int(cms.MailboxSize), src.Mails.Len()))

	// from oldest to newest
	for elem := src.Mails.Front(); elem != nil; elem = elem.Next() {
		val := elem.Value
		if len(ret) >= int(cms.MailboxSize) {
			break
		}
		if val.State != cms.MailStateDeleted {
			ret = append(ret, val.FMail)
		}
	}
	return ret
}

// sendStartTime: use time.Now() to make it effective immediately
// sendExpireTime: use timeop.ReasonableEndDate() to make it forever
func SendGmMailWithTextNo(
	userId cms.FUserId,
	headerTextNo, bodyTextNo cms.FTextNo,
	items []co.FStackDropItem,
	sendStartTime, sendExpireTime time.Time) error {

	if userId.IsInvalid() {
		return errors.New("gm mail: invalid user id")
	}

	if headerTextNo.IsInvalid() || cms.Text[headerTextNo] == nil {
		return fmt.Errorf("gm mail: invalid text no: header %d", headerTextNo)
	}

	if bodyTextNo.IsInvalid() || cms.Text[bodyTextNo] == nil {
		return fmt.Errorf("gm mail: invalid text no: body %d", bodyTextNo)
	}

	return sendGmMail(userId, []co.FLocalText{}, []co.FLocalText{},
		headerTextNo, bodyTextNo, items, sendStartTime, sendExpireTime)
}

func SendGmMailWithLocalText(
	userId cms.FUserId,
	headerTexts, bodyTexts []co.FLocalText,
	items []co.FStackDropItem,
	sendStartTime, sendExpireTime time.Time) error {

	if userId.IsInvalid() {
		return errors.New("gm mail: invalid user id")
	}

	if err := validateLocalTexts(headerTexts); err != nil {
		return fmt.Errorf("gm mail: invalid header texts: %w", err)
	}

	if err := validateLocalTexts(bodyTexts); err != nil {
		return fmt.Errorf("gm mail: invalid body texts: %w", err)
	}

	return sendGmMail(userId, headerTexts, bodyTexts, cms.TextNoInvalid,
		cms.TextNoInvalid, items, sendStartTime, sendExpireTime)
}

func BroadcastGmMailWithTextNo(
	headerTextNo, bodyTextNo cms.FTextNo,
	items []co.FStackDropItem,
	sendStartTime, sendExpireTime time.Time) error {

	if headerTextNo.IsInvalid() || cms.Text[headerTextNo] == nil {
		return fmt.Errorf("gm mail: invalid text no: header %d", headerTextNo)
	}

	if bodyTextNo.IsInvalid() || cms.Text[bodyTextNo] == nil {
		return fmt.Errorf("gm mail: invalid text no: body %d", bodyTextNo)
	}

	return sendGmMail(cms.UserIdInvalid, []co.FLocalText{}, []co.FLocalText{},
		headerTextNo, bodyTextNo, items, sendStartTime, sendExpireTime)
}

func BroadcastGmMailWithLocalText(
	headerTexts, bodyTexts []co.FLocalText,
	items []co.FStackDropItem,
	sendStartTime, sendExpireTime time.Time) error {

	if err := validateLocalTexts(headerTexts); err != nil {
		return fmt.Errorf("gm mail: invalid header texts: %w", err)
	}

	if err := validateLocalTexts(bodyTexts); err != nil {
		return fmt.Errorf("gm mail: invalid body texts: %w", err)
	}

	return sendGmMail(cms.UserIdInvalid, headerTexts, bodyTexts, cms.TextNoInvalid,
		cms.TextNoInvalid, items, sendStartTime, sendExpireTime)
}

func PrepareSystemMails(userId cms.FUserId,
	mailbox *genv.FMailbox) ([]*wdb.FMailToSave, bool) {

	curTime := time.Now()
	reqMails := make([]*wdb.FMailToSave, 0)
	curActiveMailCnt := int(GetActiveMailCnt(mailbox))
	room := gconf.MailConfig.Capacity - curActiveMailCnt

	for _, row := range cms.Mail {
		if room <= 0 {
			break
		}

		if curTime.Before(row.MailSendDate) || curTime.After(row.MailSendExpireDate) {
			continue
		}
		if mailbox != nil && isSentMail(mailbox, row, curTime) {
			continue
		}

		dbMail := &wdb.FMailToSave{
			MailId:   GenId(),
			Origin:   cms.MailOriginSystem,
			OriginNo: int(row.No),
			SentTime: curTime,
			MailRow:  row,
		}
		reqMails = append(reqMails, dbMail)
		room--
	}

	// 클라가 더 읽을 메일 있을 경우 true로 설정
	moreMailsAvailable := curActiveMailCnt+len(reqMails) > int(cms.MailboxSize)

	return reqMails, moreMailsAvailable
}

// ignores capacity
func PrepareShopMail(userId cms.FUserId,
	mailbox *genv.FMailbox, shopRow *cms.FShopRow, buyCount int) *wdb.FMailToSave {

	return &wdb.FMailToSave{
		MailId:     GenId(),
		Origin:     cms.MailOriginShop,
		OriginNo:   int(shopRow.No),
		OriginData: buyCount,
		SentTime:   time.Now(),
		ShopRow:    shopRow,
	}
}

// ignores capacity
func PrepareRankingMail(userId cms.FUserId, mailbox *genv.FMailbox,
	reward *genv.FRankingReward) *wdb.FMailToSave {

	sentTime := timeop.TimeAtHour(reward.RewardedTime, gconf.ResetCycleHour)

	return &wdb.FMailToSave{
		MailId:           GenId(),
		Origin:           cms.MailOriginRanking,
		OriginNo:         int(reward.RewardRow.No),
		SentTime:         sentTime,
		RankingRewardRow: reward.RewardRow,
	}
}

func LoadMailbox(userId cms.FUserId) (*genv.FMailbox, error) {
	mailbox := genv.NewMailbox()

	if err := wdb.GetMails(userId, mailbox); err != nil {
		if errors.Is(err, sql.ErrNoRows) {
			return mailbox, nil
		}
		return nil, err
	}

	for elem := mailbox.Mails.Front(); elem != nil; elem = elem.Next() {
		mail := elem.Value
		fillClientData(mail)
		AddToMailbox(mailbox, mail)
	}

	return mailbox, nil
}

func ApplyToMailbox(mailbox *genv.FMailbox, dbMail *wdb.FMailToSave) {
	mail := toMailEx(dbMail)
	AddToMailbox(mailbox, mail)
}

func AddToMailbox(mailbox *genv.FMailbox, mail *genv.FMailEx) {
	// Add to Mails
	mailbox.Mails.Set(mail.MailId, mail)

	if mail.MailRow == nil {
		return
	}

	// Add latest sent time
	t1, ok := mailbox.SentTimes[mail.MailRow.No]
	if !ok {
		mailbox.SentTimes[mail.MailRow.No] = mail.SentTime
	} else {
		// 디비 쿼리에서 정렬은 되어 있으나 만약을 위해 조건을 검사
		if mail.SentTime.After(t1) {
			mailbox.SentTimes[mail.MailRow.No] = mail.SentTime
		}
	}
}

func GetActiveMailCnt(mailbox *genv.FMailbox) int32 {
	cnt := int32(0)
	for elem := mailbox.Mails.Front(); elem != nil; elem = elem.Next() {
		mail := elem.Value
		if mail.State != cms.MailStateDeleted {
			cnt++
		}
	}
	return cnt
}

func RefreshGmMails(s *session.FSession) (bool, error) {
	userId := s.UserId()
	mailbox := s.Store().Mailbox
	lastBroadcastMailId := s.UserLastBroadcastMailId()

	mailbox.GmMails = nil

	var err error
	var gmMails []*genv.FGmMail

	if gmMails, err = wdb.GetGmMails(userId, lastBroadcastMailId); err != nil {
		return false, err
	}

	hasGmMail := false

	for _, gmMail := range gmMails {
		if gmMail.LoadErr != nil {
			setGmMailError(s, gmMail)
			continue
		}

		if err := validateGmMail(gmMail); err != nil {
			zapper.Error("Invalid GM mail", "UserId", int(userId), "MailId", gmMail.Id, "Error", err)
			setGmMailError(s, gmMail)
			continue
		}

		var sentTime time.Time
		if gmMail.IsBroadcast {
			sentTime = time.Now()
		} else {
			sentTime = gmMail.SentTime
		}

		dbMail := &wdb.FMailToSave{
			MailId:   GenId(),
			Origin:   cms.MailOriginGm,
			OriginNo: gmMail.Id,
			SentTime: sentTime,
			GmMail:   gmMail,
		}

		if err := wdb.MailGmMail(userId, dbMail); err != nil {
			return false, err
		}

		mailbox.GmMails = append(mailbox.GmMails, gmMail)
		ApplyToMailbox(mailbox, dbMail)

		if gmMail.IsBroadcast {
			s.SetUserLastBroadcastMailId(gmMail.Id)
		}

		hasGmMail = true
	}

	return hasGmMail, nil
}

func isSentMail(mailbox *genv.FMailbox, row *cms.FMailRow, curTime time.Time) bool {
	sentTime, ok := mailbox.SentTimes[row.No]
	if !ok {
		return false
	}

	if !row.DailyRefresh {
		return true
	}

	return isSameSentTime(curTime, sentTime)
}

func isSameSentTime(t1 time.Time, t2 time.Time) bool {
	t1Mod := getTimeModifiedByResetCycle(t1)
	t2Mod := getTimeModifiedByResetCycle(t2)

	return t1Mod.Year() == t2Mod.Year() && t1Mod.YearDay() == t2Mod.YearDay()
}

func getTimeModifiedByResetCycle(t time.Time) time.Time {
	if t.Hour() < gconf.ResetCycleHour {
		return t.AddDate(0, 0, -1)
	}
	return t
}

func toMailEx(dbMail *wdb.FMailToSave) *genv.FMailEx {
	ret := &genv.FMailEx{
		FMail: co.FMail{
			MailId: dbMail.MailId,
			State:  cms.MailStateCreated,
		},
		Origin:           dbMail.Origin,
		OriginData:       dbMail.OriginData,
		MailRow:          dbMail.MailRow,
		ShopRow:          dbMail.ShopRow,
		RankingRewardRow: dbMail.RankingRewardRow,
		GmMail:           dbMail.GmMail,
		SentTime:         dbMail.SentTime,
	}

	fillClientData(ret)

	return ret
}

func fillClientData(mail *genv.FMailEx) {
	switch mail.Origin {
	case cms.MailOriginSystem:
		fillClientDataForSystemMail(mail)
	case cms.MailOriginShop:
		fillClientDataForShop(mail)
	case cms.MailOriginRanking:
		fillClientDataForRanking(mail)
	case cms.MailOriginGm:
		fillClientDataForGm(mail)
	}

	mail.RewardedUs = cms.FI64Id(mail.RewardedTime.Unix())
	mail.FMail.AttachedItems = container.TransformSlice(mail.AttachedItems,
		func(item *gconf.FItem) co.FStackDropItem {
			return co.FStackDropItem{
				No:     item.Row.No,
				Amount: cms.FI64Id(item.Amount),
			}
		})
}

func fillClientDataForSystemMail(mail *genv.FMailEx) {
	row := mail.MailRow
	mail.HeaderTextNo = row.MailTitleTextNo
	mail.BodyTextNo = row.MailDescTextNo
	mail.AttachedItems = getAttachmentsForSystemMail(row)
	if row.DailyRefresh {
		mail.SentUs = cms.FI64Id(mail.SentTime.Unix())
	} else {
		mail.SentUs = cms.FI64Id(row.MailSendDate.Unix())
	}
}

func fillClientDataForShop(mail *genv.FMailEx) {
	row := mail.ShopRow.ShopGoodsPackNoRow
	mail.HeaderTextNo = row.MailTitleTextNo
	mail.BodyTextNo = row.MailDescTextNo
	mail.AttachedItems = getAttachmentsForShop(row, mail.OriginData)
	mail.SentUs = cms.FI64Id(mail.SentTime.Unix())
}

func fillClientDataForRanking(mail *genv.FMailEx) {
	row := mail.RankingRewardRow
	mail.HeaderTextNo = row.MailTitleTextNo
	mail.BodyTextNo = row.MailDescTextNo
	mail.AttachedItems = getAttachmentsForRanking(row)
	mail.SentUs = cms.FI64Id(mail.SentTime.Unix())
}

func fillClientDataForGm(mail *genv.FMailEx) {
	if mail.GmMail.UseTextNo {
		mail.HeaderTextNo = mail.GmMail.HeaderTextRow.No
		mail.BodyTextNo = mail.GmMail.BodyTextRow.No
	} else {
		mail.HeaderLocalTexts = mail.GmMail.HeaderTexts
		mail.BodyLocalTexts = mail.GmMail.BodyTexts
	}
	mail.AttachedItems = getAttachmentsForGm(mail.GmMail)
	mail.SentUs = cms.FI64Id(mail.SentTime.Unix())
}

func getAttachmentsForSystemMail(row *cms.FMailRow) []*gconf.FItem {
	ret := make([]*gconf.FItem, 0)
	if row.MailRewardPackNoRow == nil {
		return ret
	}

	for _, row := range row.MailRewardPackNoRow.MailRewardNoRows {
		ret = append(ret, &gconf.FItem{
			Row:    row.ItemNoRow,
			Amount: int(row.Amount),
		})
	}

	return ret
}

func getAttachmentsForShop(row *cms.FShopGoodsPackRow, buyCount int) []*gconf.FItem {
	ret := make([]*gconf.FItem, 0)

	for _, row := range row.ShopGoodsNoRows {
		ret = append(ret, &gconf.FItem{
			Row:    row.ItemNoRow,
			Amount: int(row.ItemAmount) * buyCount,
		})
	}

	return ret
}

func getAttachmentsForRanking(row *cms.FRankingRewardRow) []*gconf.FItem {
	ret := make([]*gconf.FItem, 0, 3)

	ret = append(ret, &gconf.FItem{Row: row.ItemNoRow, Amount: int(row.Amount)})
	if !row.Item2No.IsInvalid() {
		ret = append(ret, &gconf.FItem{Row: row.Item2NoRow, Amount: int(row.Amount2)})
	}
	if !row.Item3No.IsInvalid() {
		ret = append(ret, &gconf.FItem{Row: row.Item3NoRow, Amount: int(row.Amount3)})
	}

	return ret
}

func getAttachmentsForGm(gmMail *genv.FGmMail) []*gconf.FItem {
	if len(gmMail.ConfItems) > 0 {
		return gmMail.ConfItems
	}

	err := makeGmMailConfItemsFromDbItems(gmMail)
	if err != nil {
		zapper.Error("Failed to convert GM mail items", "MailId", gmMail.Id, "Error", err)
	}

	return gmMail.ConfItems
}

func makeGmMailConfItemsFromDbItems(gmMail *genv.FGmMail) error {
	gmMail.ConfItems = make([]*gconf.FItem, len(gmMail.DbItems))
	for i, item := range gmMail.DbItems {
		gmMail.ConfItems[i] = &gconf.FItem{
			Row:    cms.Item[item.No],
			Amount: int(item.Amount),
		}
		if gmMail.ConfItems[i].Row == nil {
			return fmt.Errorf("invalid item no %d in GM mail", item.No)
		}
	}

	return nil
}

func validateGmMail(gmMail *genv.FGmMail) error {
	if !gmMail.UseTextNo {
		if err := validateLocalTexts(gmMail.HeaderTexts); err != nil {
			return fmt.Errorf("invalid GM mail header: %w", err)
		}

		if err := validateLocalTexts(gmMail.BodyTexts); err != nil {
			return fmt.Errorf("invalid GM mail body: %w", err)
		}
	}

	return makeGmMailConfItemsFromDbItems(gmMail)
}

func validateLocalTexts(localTexts []co.FLocalText) error {
	if len(localTexts) == 0 {
		return errors.New("local texts have no locales")
	}

	koFound := false
	for _, lt := range localTexts {
		if len(lt.Content) == 0 {
			return fmt.Errorf("locale %v has no content", lt.Locale)
		}
		if len(lt.Locale) == 0 {
			return fmt.Errorf("locale is empty")
		}
		if lt.Locale == "ko" {
			koFound = true
		}
	}

	if !koFound {
		return errors.New("ko locale is missing")
	}

	return nil
}

func setGmMailError(s *session.FSession, gmMail *genv.FGmMail) {
	userId := s.UserId()

	if gmMail.IsBroadcast {
		if err := wdb.ChangeGmBroadcastMailMailed(userId, gmMail.Id, cms.GmMailedError); err != nil {
			zapper.Error("Failed to set GM broadcast mail error", "MailId", gmMail.Id, "Error", err)
		} else {
			s.SetUserLastBroadcastMailId(gmMail.Id)
		}
		return
	}

	if err := wdb.ChangeGmMailMailed(userId, gmMail.Id, cms.GmMailedError); err != nil {
		zapper.Error("Failed to set GM mail error", "UserId", int(userId), "MailId", gmMail.Id, "Error", err)
	}
}

func sendGmMail(
	userId cms.FUserId,
	headerTexts, bodyTexts []co.FLocalText,
	headerTextNo, bodyTextNo cms.FTextNo,
	items []co.FStackDropItem,
	sendStartTime, sendExpireTime time.Time) error {

	if len(items) == 0 {
		return errors.New("gm mail: items cannot be empty")
	}

	gmMail := &wdb.FGmMailToSend{
		UserId:         userId,
		HeaderTexts:    headerTexts,
		BodyTexts:      bodyTexts,
		HeaderTextNo:   headerTextNo,
		BodyTextNo:     bodyTextNo,
		Items:          items,
		SendStartTime:  sendStartTime,
		SendExpireTime: sendExpireTime,
	}

	return wdb.SendGmMail(gmMail)
}
*/
