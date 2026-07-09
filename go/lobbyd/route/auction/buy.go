package auction

import (
	"fs1/cms"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world/wauction"
	"fs1/lobbyd/world/witem"
	"fs1/lobbyd/world/wmail"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

// handleBuy implements POST /auction/buy: pay the listing price in Gold and receive the
// escrowed product AS A MAIL ATTACHMENT (MailNoAuctionBuy) — one transaction whose guard
// is the conditional DELETE of the active row (wdb/auction.go header).
//
// Item delivery is mail-borne BY DESIGN: the auction never grants into the itemstore, so
// acquisition semantics — storage-capacity gate, GetItem accumulation, users.level Part D
// — run entirely in the mail receive path (route/mail/mail_receive.go). A full warehouse
// therefore never blocks a purchase; the mail holds the product until it fits.
//
// The listing is read with a PLAIN SELECT (no lock) before the tx: reading stale data is
// safe because the conditional DELETE re-validates at commit — the loser's tx rolls back
// whole. Requires no seller board (any user may buy); the SELLER's in-memory board goes
// stale on our commit, which is safe for the same reason (their write APIs re-validate
// against the DB) and self-corrects on their next /auction/status.
//
// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/LocalAuctionBackend.cs#BuyAsync — change both sides
func handleBuy(c *gin.Context) {
	packet := &c2l.FAuctionBuy{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := session.Default(c)

	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return
	}

	p, err := wdb.LoadAuction(packet.Id)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeAuctionLoadFailed, err)
		return
	}
	if p == nil {
		// Not an active listing. Distinguish "sold and archived" (drop the stale browse
		// entry so it stops being offered) from "never existed / cancelled".
		sale, saleErr := wdb.LoadAuctionSale(packet.Id)
		if saleErr != nil {
			rtutil.JsonSerrWithError(c, serr.CodeAuctionLoadFailed, saleErr)
			return
		}
		if sale != nil && sale.ServerId == s.ServerId() {
			removeFromIndex(c, sale.Id, sale.ServerId, sale.ProductCategory)
			rtutil.JsonSerr(c, serr.CodeAuctionAlreadySold)
			return
		}
		rtutil.JsonSerr(c, serr.CodeAuctionNotFound)
		return
	}
	// The marketplace is per server: a listing from another server does not exist for this
	// session (defense against crafted ids — the browse index never shows them).
	if p.ServerId != s.ServerId() {
		rtutil.JsonSerr(c, serr.CodeAuctionNotFound)
		return
	}

	// Self-purchase is BLOCKED on the go server: with a single internal currency it has no
	// legitimate purpose (net loss of fee+commission), so it is rejected outright.
	// SERVER-PARITY (INTENTIONAL DIVERGENCE): the localbackend ALLOWS self-purchase — it is a
	// single-user build, so blocking it would make buy/receiveProceeds untestable there.
	// Recorded in LOCALBACKEND_NO_COUNTERPART.md (의도적 분기).
	if p.SellerUserId == s.UserId() {
		rtutil.JsonSerr(c, serr.CodeAuctionCannotBuyOwn)
		return
	}

	now := nowFn()
	if p.CreateTime.After(now) {
		// Still inside the activation cooldown — hidden from browse, not yet buyable.
		rtutil.JsonSerr(c, serr.CodeAuctionNotBuyableYet)
		return
	}
	if p.ExpirationTime.Before(now) {
		removeFromIndex(c, p.Id, p.ServerId, p.ProductCategory)
		rtutil.JsonSerr(c, serr.CodeAuctionExpired)
		return
	}

	// The price deduct is the ONLY inventory change in this tx (the product rides the mail).
	itemDiff := genv.NewItemDiff()
	witem.SpendCurrency(s.Store().Inven, cms.ItemNoGold, int(p.Price), itemDiff)
	if err := witem.ValidateDiff(c, s, itemDiff); err != nil {
		rtutil.JsonSerrFull(c, err) // insufficient Gold → CodeInsufficientItem
		return
	}

	// The delivery mail — the escrowed product (unique state included) as an attachment.
	attachment, err := wauction.AttachmentFromProduct(p)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeUnavailable, err)
		return
	}
	mail := wmail.CreateMail(cms.MailNoAuctionBuy, "", "", 0, attachment, false)

	// Save from a COPY; the live row was a plain read and stays untouched (mutate-after-commit).
	sold := *p
	sold.State = cms.AuctionStateSold
	sold.BuyerUserId = s.UserId()
	sold.TransactionTime = now

	if err := wdb.SaveAuctionBuy(s.UserId(), itemDiff, mail, &sold); err != nil {
		rtutil.JsonSerr(c, classifyGuardError(packet.Id, serr.CodeAuctionSaveFailed))
		return
	}

	// Memory mirror (API flow step 5): the Gold deduct, and the new mail IF the mailbox is
	// loaded (it is lazy — an unloaded mailbox picks the row up on its next mail/status).
	witem.ApplyToInventory(s, itemDiff)
	if mailbox := s.Store().Mailbox; mailbox != nil {
		mailbox.Mails[mail.Id] = mail
	}
	wmail.NotifyNewMail(s.UserId(), 1)
	removeFromIndex(c, sold.Id, sold.ServerId, sold.ProductCategory)
	recordSalePrice(c, &sold, now)

	out := &l2c.FAuctionBuy{
		Product:  wauction.ToProtoAuctionProduct(&sold),
		ItemDiff: witem.ItemDiffToProtoItems(s, itemDiff),
		Mail:     wmail.ToProtoMail(mail),
	}
	c.JSON(http.StatusOK, out)
}
