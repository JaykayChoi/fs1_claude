package auction

import (
	"fs1/cms"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world/wauction"
	"fs1/lobbyd/world/wmail"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

// handleCancel implements POST /auction/cancel: retrieve my LISTED (expired included)
// listing — the escrowed product returns AS A MAIL ATTACHMENT (MailNoAuctionCancel) and
// the active row is DELETED, in one transaction whose guard is the conditional delete
// (mine + unclaimed; a buy that won the race already moved the row to the archive, so the
// loser matches 0 rows and the mail rolls back → AlreadySold). The listing fee is NOT
// refunded (reference-faithful).
//
// Item delivery is mail-borne BY DESIGN (see handleBuy) — so a full warehouse never
// blocks a cancel (the reference's inven-full rejection is gone), and no acquisition
// semantics run here: storage gate / GetItem / Part D all happen at mail receive.
//
// The board entry is a safe working copy: every field the attachment uses (no/count/
// extra) is immutable after register, and the authoritative state re-check happens in the
// conditional DELETE.
//
// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/LocalAuctionBackend.cs#CancelAsync — change both sides
func handleCancel(c *gin.Context) {
	packet := &c2l.FAuctionCancel{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := session.Default(c)

	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return
	}
	board := ensureBoard(c, s)
	if board == nil {
		return
	}

	p, ok := board.MyProducts[packet.Id]
	if !ok {
		rtutil.JsonSerr(c, serr.CodeAuctionNotFound)
		return
	}
	if p.State != cms.AuctionStateListed {
		rtutil.JsonSerr(c, serr.CodeAuctionAlreadySold)
		return
	}

	// The escrow-return mail — the product (unique state included) as an attachment.
	attachment, err := wauction.AttachmentFromProduct(p)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeUnavailable, err)
		return
	}
	mail := wmail.CreateMail(cms.MailNoAuctionCancel, "", "", 0, attachment, false)

	if err := wdb.SaveAuctionCancel(s.UserId(), mail, packet.Id); err != nil {
		rtutil.JsonSerr(c, classifyGuardError(packet.Id, serr.CodeAuctionSaveFailed))
		return
	}

	// Memory mirror (API flow step 5): drop the board entry, add the mail IF the mailbox
	// is loaded (lazy — an unloaded mailbox picks the row up on its next mail/status).
	delete(board.MyProducts, packet.Id)
	if mailbox := s.Store().Mailbox; mailbox != nil {
		mailbox.Mails[mail.Id] = mail
	}
	wmail.NotifyNewMail(s.UserId(), 1)
	removeFromIndex(c, p.Id, p.ServerId, p.ProductCategory)

	out := &l2c.FAuctionCancel{
		Id:   packet.Id,
		Mail: wmail.ToProtoMail(mail),
	}
	c.JSON(http.StatusOK, out)
}
