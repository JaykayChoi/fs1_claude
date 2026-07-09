package auction

import (
	"fs1/cms"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world/wauction"
	"fs1/proto/c2l"
	"fs1/proto/co"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

// handleQueryProducts implements POST /auction/queryProducts: browse the server's
// marketplace board — category + sort policy + 1-based page (AuctionProductsPerPage per
// page). Served from the Redis ZSET index (wauction/index.go; MySQL rebuild on empty);
// the requester's own listings are included (reference-faithful).
//
// last_page semantics (ported from the reference): 0 = the page came back full, more may
// exist; >0 = the last page number (set when the requested page is past the end — then it
// is ceil(total/perPage) — or when this page is partial — then it is the page itself).
//
// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/LocalAuctionBackend.cs#QueryProductsAsync — change both sides
func handleQueryProducts(c *gin.Context) {
	packet := &c2l.FAuctionQueryProducts{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := session.Default(c)

	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return
	}

	if !cms.IsValidAuctionCategory(int32(packet.Category)) ||
		!cms.IsValidAuctionSortPolicy(int32(packet.SortPolicy)) ||
		packet.Page < 1 ||
		// Over-cap product_nos can only be a crafted packet: the client builds the filter
		// from CMS goods-name matches and QueryProductNosMax is invariant-tested to exceed
		// the goods row count (wauction.QueryProductNosMax).
		len(packet.ProductNos) > wauction.QueryProductNosMax {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}

	serverId := s.ServerId()
	products, err := wauction.QueryProducts(c, serverId, packet.Category, packet.SortPolicy,
		func() ([]*genv.FAuctionProduct, error) { return wdb.LoadListedAuctions(serverId) })
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeAuctionLoadFailed, err)
		return
	}

	// Name-search filter (uwo queryProducts' shipCmsId param, generalized to a set): keep
	// only the requested product_nos. Applied BEFORE the page slice so page numbers and
	// last_page describe the FILTERED result set — the client pages within its search.
	if len(packet.ProductNos) > 0 {
		wanted := make(map[cms.FItemNo]bool, len(packet.ProductNos))
		for _, no := range packet.ProductNos {
			wanted[no] = true
		}
		filtered := make([]*genv.FAuctionProduct, 0, len(products))
		for _, p := range products {
			if wanted[p.ProductNo] {
				filtered = append(filtered, p)
			}
		}
		products = filtered
	}

	perPage := int(cms.AuctionProductsPerPage)
	page := int(packet.Page)
	start := (page - 1) * perPage
	end := min(start+perPage, len(products))

	var pageProducts []*genv.FAuctionProduct
	if start < len(products) {
		pageProducts = products[start:end]
	}

	var lastPage int32
	if len(pageProducts) == 0 {
		lastPage = int32((len(products) + perPage - 1) / perPage)
	} else if len(pageProducts) < perPage {
		lastPage = int32(page)
	}

	out := &l2c.FAuctionQueryProducts{
		Products: make([]co.FAuctionProduct, 0, len(pageProducts)),
		LastPage: lastPage,
	}
	for _, p := range pageProducts {
		out.Products = append(out.Products, wauction.ToProtoAuctionProduct(p))
	}
	c.JSON(http.StatusOK, out)
}
