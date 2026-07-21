// Package guild implements the guild lifecycle route handlers (create / join / approve / reject /
// leave / kick / transfer-master / appoint-vice / remove-vice / disband / status / members /
// search). One file per operation, mirroring route/mail. All handlers require an authenticated
// session (registered under the /secure group) and call session.Default(c).
//
// Type seam (co vs genv): the whole guild domain speaks proto co.* structs. wdb/guild.go reads
// return co.FGuild / []co.FGuildMember, the l2c responses carry the same co types, and
// wguild.RoleOf was adapted to take []co.FGuildMember — so no co↔genv mapping is needed at any
// call site. genv.FUser (the in-memory store user) does NOT carry the guild_id pointer (only the
// wdb.FUser DB DTO does, and it is not threaded into the store at login), so a caller's current
// guild is resolved from the DB via wdb.LoadGuildByUser — the membership source of truth — rather
// than from the session store.
//
// Unexpected DB read/write errors map to serr.CodeUnavailable (there is no CodeGuildLoadFailed /
// CodeGuildSaveFailed code — the auction buy handler likewise uses CodeUnavailable for a save
// failure). Routine, recoverable rejections use the specific CodeGuild* toast codes (GO_RULE.md).
//
// Guild chat (chat:guild:{guildId}) is client<->pushd driven, NOT a lobbyd responsibility — these
// handlers make NO pushd call for chat. The client subscribes/unsubscribes the guild chat channel
// itself against pushd: it calls pushd's handleJoinGuildChannel after entering a guild
// (create/join/approve) and handleLeaveGuildChannel on exit (leave/kick/disband), driven off the
// membership state it learns from these guild API responses. Login-time subscription: user/
// register_chat resolves the caller's current guild via wdb.LoadGuildByUser and passes its id to
// notifier.RegisterUser, and pushd's handleRegister subscribes the session to chat:guild:{gid}
// when that id is valid. So lobbyd's chat-related duty is (a) keeping users.guild_id correct —
// every membership mutation does so in its tx — and (b) sending the resolved guild id at
// register_chat; the dormant notifier.JoinGuildChannel/LeaveGuildChannel RPCs are intentionally
// NOT wired here.
// Go-only: chat is on the STEAM_BUILD_MODE excluded-features list (pushd + chat), so there is NO
// LocalGuildChatBackend twin — the one guild component (with push notifications) that ships without
// a localbackend mirror.
package guild

import (
	"fs1/cms"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/wdb"
	"fs1/lobbyd/world/wguild"
	"fs1/proto/co"
	"fs1/serr"

	"github.com/gin-gonic/gin"
)

// Route registers all guild API endpoints under the secure group. Requires authenticated
// session — every handler calls session.Default(c).
func Route(secure *gin.RouterGroup) {
	secure.POST("/guild/create", handleCreate)
	secure.POST("/guild/join", handleJoin)
	secure.POST("/guild/approve", handleApprove)
	secure.POST("/guild/reject", handleReject)
	secure.POST("/guild/leave", handleLeave)
	secure.POST("/guild/kick", handleKick)
	secure.POST("/guild/transferMaster", handleTransferMaster)
	secure.POST("/guild/appointVice", handleAppointVice)
	secure.POST("/guild/removeVice", handleRemoveVice)
	secure.POST("/guild/disband", handleDisband)
	secure.POST("/guild/status", handleStatus)
	secure.POST("/guild/members", handleMembers)
	secure.POST("/guild/applicants", handleApplicants)
	secure.POST("/guild/noticesGet", handleNoticesGet)
	secure.POST("/guild/noticesMarkRead", handleNoticesMarkRead)
	secure.POST("/guild/search", handleSearch)
	secure.POST("/guild/setEmblem", handleSetEmblem)
	secure.POST("/guild/setNotice", handleSetNotice)
	secure.POST("/guild/storageGet", handleStorageGet)
	secure.POST("/guild/storageDeposit", handleStorageDeposit)
	secure.POST("/guild/storageWithdraw", handleStorageWithdraw)
}

// buildGuildResult reloads a guild + its member set for a response, stamping the derived
// MemberCount (co.FGuild.MemberCount is not a stored column — LoadGuild leaves it 0). Returns
// (nil, nil, nil) when the guild no longer exists (e.g. disbanded concurrently) so the caller can
// decide how to respond. Used by every handler that echoes the post-mutation guild state.
func buildGuildResult(guildId cms.FGuildId) (*co.FGuild, []co.FGuildMember, error) {
	guild, err := wdb.LoadGuild(guildId)
	if err != nil {
		return nil, nil, err
	}
	if guild == nil {
		return nil, nil, nil
	}
	members, err := wdb.LoadGuildMembers(guildId)
	if err != nil {
		return nil, nil, err
	}
	guild.MemberCount = int32(len(members))
	return guild, members, nil
}

// resolveCallerGuild loads the guild the caller currently belongs to (membership truth =
// guild_members, joined via users.guild_id), its member set, and the caller's role within it.
// guild == nil means the caller is in no guild — management handlers map that to
// CodeGuildNotMember. The returned members already carry the stamped MemberCount on guild.
func resolveCallerGuild(userId cms.FUserId) (guild *co.FGuild, members []co.FGuildMember, role cms.EGuildRole, err error) {
	guild, err = wdb.LoadGuildByUser(userId)
	if err != nil {
		return nil, nil, 0, err
	}
	if guild == nil {
		return nil, nil, 0, nil
	}
	members, err = wdb.LoadGuildMembers(guild.GuildId)
	if err != nil {
		return nil, nil, 0, err
	}
	guild.MemberCount = int32(len(members))
	// LoadGuildByUser matched a guild_members row for this user, so RoleOf finds them; the
	// returned role is authoritative for the permission gates.
	role, _ = wguild.RoleOf(members, userId)
	return guild, members, role, nil
}

// containsUser reports whether userId appears in a member list (co.FGuildMember). Used to validate
// a management op's target is actually a member (kick / transfer / vice).
func containsUser(list []co.FGuildMember, userId cms.FUserId) bool {
	for i := range list {
		if list[i].UserId == userId {
			return true
		}
	}
	return false
}

// containsApplicant reports whether userId appears in a pending-applicant list (co.FGuildApplicant,
// B2). Used by approve / reject to validate the target is actually a pending applicant.
func containsApplicant(list []co.FGuildApplicant, userId cms.FUserId) bool {
	for i := range list {
		if list[i].UserId == userId {
			return true
		}
	}
	return false
}

// guildItemsContain reports whether itemNo already occupies a vault slot (a top-up, which needs
// no new slot). Used by the deposit capacity gate.
func guildItemsContain(items []co.FGuildItem, itemNo cms.FItemNo) bool {
	for i := range items {
		if items[i].ItemNo == itemNo {
			return true
		}
	}
	return false
}

// guildItemsAmount returns the vault's current stock of itemNo (0 if absent). Used by the
// withdraw stock gate to emit the specific CodeGuildStorageInsufficient toast before the tx.
func guildItemsAmount(items []co.FGuildItem, itemNo cms.FItemNo) int64 {
	for i := range items {
		if items[i].ItemNo == itemNo {
			return items[i].Amount
		}
	}
	return 0
}

// bindGuild decodes the request body into packet and, on failure, emits CodeInvalidParam and
// returns false (the handler must return immediately). Centralizes the identical bind+reject
// boilerplate every guild handler opens with.
func bindGuild(c *gin.Context, packet any) bool {
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return false
	}
	return true
}
