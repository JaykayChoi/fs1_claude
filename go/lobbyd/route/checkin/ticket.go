package checkin

/*
import (
	"fmt"
	"fs1/cms"
	"fs1/common/timeop"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world/witem"
	"fs1/lobbyd/world/wticket"

	"github.com/gin-gonic/gin"
)

type fItemTicketStatusYard struct {
	// input
	c       *gin.Context
	s       *session.FSession
	checkIn *genv.FCheckIn
	inven   *genv.FInven
	hero    *genv.FUser

	// output
	itemDiff *genv.FItemDiff
	dbResets []*wdb.FResetItemTicket // reset or created tickets
}

func checkAndResetAdTickets(userId cms.FUserId, myCheckIn *genv.FCheckIn, myHero *genv.FUser) error {
	for _, ticket := range myCheckIn.AdTickets {
		dbReset := wticket.PrepareResetAd(ticket, &myHero.ContentStat)
		if dbReset == nil {
			continue
		}

		if !ticket.IsLoaded {
			return fmt.Errorf("reset needed ticket should be loaded: %d", ticket.Row.No)
		}

		if err := wdb.ResetAdTicket(userId, dbReset); err != nil {
			return err
		}

		wticket.ApplyResetAd(ticket, dbReset)
	}

	return nil
}

func checkAndResetItemTickets(yard *fItemTicketStatusYard) error {
	yard.itemDiff = genv.NewItemDiff()
	yard.dbResets = make([]*wdb.FResetItemTicket, 0)

	if err := resetExistingItemTickets(yard); err != nil {
		return err
	}

	if err := createNewItemTickets(yard); err != nil {
		return err
	}

	if len(yard.dbResets) == 0 {
		return nil
	}

	if err := wdb.CheckInItemTickets(yard.s.UserId(), yard.dbResets, yard.itemDiff); err != nil {
		return err
	}

	witem.ApplyToInventory(yard.s, yard.itemDiff)

	for _, dbReset := range yard.dbResets {
		ticket := yard.checkIn.MapByItemTicket[dbReset.Row.No]
		if ticket == nil {
			ticket := &genv.FItemTicket{
				FCoreTicket: genv.FCoreTicket{
					Row:          dbReset.Row,
					ResetCounter: dbReset.ResetCounter,
					ResetTime:    dbReset.ResetTime,
				},
			}
			ticket.SetMaxAmountBoostByValue(dbReset.MaxAmountBoost)
			ticket.SetDurationBoostByValue(dbReset.DurationBoost)
			if err := setItemOfItemTicket(ticket, yard.inven); err != nil {
				return err
			}
			yard.checkIn.MapByItemTicket[ticket.Row.No] = ticket
		} else {
			wticket.ApplyResetItem(ticket, dbReset)
		}
	}

	return nil
}

func resetExistingItemTickets(yard *fItemTicketStatusYard) error {
	for _, ticket := range yard.checkIn.MapByItemTicket {
		if err := setItemOfItemTicket(ticket, yard.inven); err != nil {
			return err
		}

		dbReset := wticket.PrepareResetItem(ticket,
			yard.c, yard.s, &yard.s.Store().User.ContentStat, yard.itemDiff)
		if dbReset == nil {
			continue
		}

		yard.dbResets = append(yard.dbResets, dbReset)
	}

	return nil
}

func createNewItemTickets(yard *fItemTicketStatusYard) error {
	for _, row := range cms.ItemTicketRows {
		ticket := yard.checkIn.MapByItemTicket[row.No]
		if ticket != nil {
			continue
		}

		resetCounter := 0
		if row.ContentTicketType == cms.ContentTicketTypeItemReset {
			resetCounter = wticket.GetResetCounter(row)
		}

		dbReset := &wdb.FResetItemTicket{
			Row:          row,
			ResetCounter: resetCounter,
			ResetTime:    timeop.UnixSecNow(),
		}

		yard.dbResets = append(yard.dbResets, dbReset)

		// process the case where the ticket item is already in inventory
		maxAmountBoost := genv.GetTicketContentStatEffect(&yard.hero.ContentStat, row.MaxAmountBoost)

		ticketItem := witem.GetStackable(yard.inven, row.TicketItemNo)
		if ticketItem == nil {
			amount := int(row.MaxTicketAmount) + maxAmountBoost
			witem.IncItemGroupToDiff(yard.s, &genv.FItem{
				Row:    row.TicketItemNoRow,
				Amount: amount,
			}, yard.itemDiff)
			continue
		}

		amount := int(row.MaxTicketAmount) + maxAmountBoost - ticketItem.Amount
		if amount <= 0 {
			continue
		}

		witem.IncItemGroupToDiff(yard.s, &genv.FItem{
			Row:    row.TicketItemNoRow,
			Amount: amount,
		}, yard.itemDiff)
	}

	if err := witem.ValidateOptionalDiff(yard.c, yard.s, yard.itemDiff); err != nil {
		return err
	}

	return nil
}

func setItemOfItemTicket(ticket *genv.FItemTicket, myInven *genv.FInven) error {
	ticket.Item = witem.GetStackable(myInven, ticket.Row.TicketItemNo)
	if ticket.Item == nil {
		return fmt.Errorf("ticket no %d linked item is not found: item no %d", ticket.Row.No,
			ticket.Row.TicketItemNo)
	}

	return nil
}
*/
