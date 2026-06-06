package mainquest

import (
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world/witem"
	"fs1/lobbyd/world/wmainquest"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

// handleReward claims the reward for the current completed main quest and
// advances the quest chain to the next step.
//
// Write API flow (see GO_RULE.md):
//  1. Parse + validate packet
//  2. Get session; require MainQuest to be loaded (CodeInvalidState if nil)
//  3. Check completion condition via wmainquest.CanReward
//  4. Build item diff via wmainquest.ApplyReward (mutates mq in place)
//  5. Validate item diff (overflow / capacity checks)
//  6. Save to DB: items first (lock order: items < main_quests per GO_RULE.md)
//  7. Save quest state to DB: SaveMainQuestReward
//  8. Apply item diff to in-memory inventory (memory mirrors DB)
//  9. Respond
//
// The client must call mainquest/status before reward to ensure the store is
// populated; otherwise CodeInvalidState is returned.
func handleReward(c *gin.Context) {
	// Step 1: parse packet (no fields required beyond the route itself)
	packet := &c2l.FMainQuestReward{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	// Step 2: session + store guard
	s := session.Default(c)

	mq := s.Store().MainQuest
	if mq == nil {
		// Client must call mainquest/status first so the store is populated.
		rtutil.JsonSerr(c, serr.CodeInvalidState)
		return
	}

	// Step 3: check completion condition
	if err := wmainquest.CanReward(s, mq); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidState, err)
		return
	}

	// Step 4: build item diff + advance quest state in memory
	itemDiff, protoDiff, nextNo, err := wmainquest.ApplyReward(s, mq)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	// Step 5: validate item diff (overflow, capacity, unique-item rules)
	if serErr := witem.ValidateDiff(c, s, itemDiff); serErr != nil {
		// ValidateDiff writes the error response itself; just return.
		return
	}

	// Step 6: save items to DB (items table — comes before main_quests in lock order)
	if err := wdb.SaveInventory(s.UserId(), itemDiff); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	// Step 7: save quest state (main_quests table — after items)
	if err := wdb.SaveMainQuestReward(s.UserId(), nextNo); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeGeneral, err)
		return
	}

	// Step 8: apply item diff to in-memory inventory so subsequent calls see
	// the updated state without reloading from DB.
	witem.ApplyToInventory(s, itemDiff)
	// mq is already mutated by ApplyReward (Rewarded=true, MainQuestNo=nextNo, Count=0).

	// Step 9: respond
	c.JSON(http.StatusOK, &l2c.FMainQuestReward{
		Rewarded: true,
		ItemDiff: protoDiff,
	})
}
