// SERVER-PARITY: FS1/Assets/Scripts/Backend/Local/LocalUserBackend.cs#SetProfileImageAsync — change both sides
package user

import (
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/session"
	"fs1/lobbyd/wdb"
	"fs1/proto/c2l"
	"fs1/proto/l2c"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

// handleProfileSetImage sets the user's profile image to one of their OWNED crews'
// icons (the profile image IS a crew_no). Unlike registerNickname (onboarding, store
// intentionally incomplete), profile edit happens post-login so the store IS complete —
// it is gated on ValidateStoreComplete, like every other post-login mutation.
//
// The profile lives on the user's OWN data (nicknames row), so this is a User-domain
// mutation. It writes ONLY nicknames.chat_profile_image_no — a single-table write, no
// multi-table tx, so there is no lock-order concern.
//
// Flow (GO_RULE API Coding Flow): parse packet → session/store validate → validate crew
// ownership → single DB UPDATE → memory mirror → respond.
//
// INVARIANT: every failure path returns BEFORE any DB write or memory mutation.
func handleProfileSetImage(c *gin.Context) {
	packet := &c2l.FProfileSetImage{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := session.Default(c)

	if !rtutil.ValidateStoreComplete(c, s.Store()) {
		return
	}

	crewNo := packet.CrewNo

	// The profile image must be an OWNED crew — you cannot display an icon for a crew you
	// have not hired. A not-owned crew is a routine, recoverable rejection (specific
	// handle:toast code, NEVER invalid_state, which would close the app).
	owned, err := wdb.OwnsCrew(s.UserId(), crewNo)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeUserLoadFailed, err)
		return
	}
	if !owned {
		rtutil.JsonSerr(c, serr.CodeProfileCrewNotOwned)
		return
	}

	if err := wdb.SaveProfileImage(s.UserId(), crewNo); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeUserSaveFailed, err)
		return
	}

	// Save to memory ONLY after tx success (GO_RULE step 5): mirror the persisted image
	// no into the store so a subsequent read/edit in this session sees the fresh value.
	s.Store().User.ProfileImageNo = int32(crewNo)

	out := &l2c.FProfileSetImage{
		ImageNo: int32(crewNo),
	}
	c.JSON(http.StatusOK, out)
}
