package friend

import "fs1/cms"

// type FFriend struct {
// 	*wdb.FFriend
// }

// var gMutex sync.Mutex
// var gMapByInviteeUser map[cms.FUserId]*FFriend
// var gMapByInviteeAccount map[cms.FAccountId]*FFriend
// var gMapByInvitorUser map[cms.FUserId][]*FFriend
// var gMapByInvitorAccount map[cms.FAccountId][]*FFriend

func Init() error {
	// zapper.Info("Loading friends")

	// genv.GFriendLvUp = LvUp

	// dbFriends, err := wdb.GetFriends()
	// if err != nil {
	// 	return fmt.Errorf("cannot get friends: %w", err)
	// }

	// gMapByInviteeUser = make(map[cms.FUserId]*FFriend)
	// gMapByInviteeAccount = make(map[cms.FAccountId]*FFriend)
	// gMapByInvitorUser = make(map[cms.FUserId][]*FFriend)
	// gMapByInvitorAccount = make(map[cms.FAccountId][]*FFriend)

	// for _, dbFriend := range dbFriends {
	// 	friend := &FFriend{FFriend: dbFriend}
	// 	lockedAddFriend(friend)
	// }

	// zapper.Info("Loaded friends", "Count", len(dbFriends))

	return nil
}

// func Accept(s *session.FSession,
// 	invitorUserId cms.FUserId, invitorAccountId cms.FAccountId) *serr.FError {

// 	inviteeUserId := s.UserId()
// 	inviteeAccountId := s.AccountId()

// 	if inviteeAccountId == invitorAccountId {
// 		return serr.New(serr.CodeCannotInviteSameAccount, nil)
// 	}

// 	if time.Since(s.AccountCreatedTime()) > cms.FriendAcceptExpire {
// 		return serr.New(serr.CodeContentTimeout, nil)
// 	}

// 	friend := &FFriend{
// 		FFriend: &wdb.FFriend{
// 			UserId:           inviteeUserId,
// 			AccountId:        inviteeAccountId,
// 			Lv:               int(s.Store().Hero.LvRow.Lv),
// 			InvitorUserId:    invitorUserId,
// 			InvitorAccountId: invitorAccountId,
// 		},
// 	}

// 	gMutex.Lock()
// 	defer gMutex.Unlock()

// 	if lockedHasInvitor(inviteeAccountId) {
// 		return serr.New(serr.CodeAlreadyDone, nil)
// 	}

// 	if srr := lockedCheckInvitor(inviteeAccountId, invitorAccountId); srr != nil {
// 		return srr
// 	}

// 	if err := wdb.CreateFriend(friend.FFriend); err != nil {
// 		return serr.New(serr.CodeGeneral, err)
// 	}

// 	lockedAddFriend(friend)

// 	return nil
// }

// func LvUp(userId cms.FUserId, newLv int) {
// 	gMutex.Lock()
// 	defer gMutex.Unlock()

// 	friend, exists := gMapByInviteeUser[userId]
// 	if !exists {
// 		return
// 	}

// 	friend.Lv = newLv
// }

// func GetInvitorFriends(invitorAccount cms.FAccountId) []co.FFriend {
// 	gMutex.Lock()
// 	defer gMutex.Unlock()

// 	friends, exists := gMapByInvitorAccount[invitorAccount]
// 	if !exists {
// 		return nil
// 	}

// 	protoFriends := make([]co.FFriend, 0, len(friends))
// 	for _, friend := range friends {
// 		protoFriends = append(protoFriends, co.FFriend{
// 			UserId: friend.UserId,
// 			Lv:     int32(friend.Lv),
// 		})
// 	}

// 	return protoFriends
// }

func GetInvitorUserIdOfInvitee(inviteeUserId cms.FUserId) cms.FUserId {
	// gMutex.Lock()
	// defer gMutex.Unlock()

	// friend, exists := gMapByInviteeUser[inviteeUserId]
	// if !exists {
	// 	return cms.UserIdInvalid
	// }

	// return friend.InvitorUserId

	return cms.UserIdInvalid
}

// func lockedHasInvitor(accountId cms.FAccountId) bool {
// 	_, exists := gMapByInviteeAccount[accountId]
// 	return exists
// }

// func lockedCheckInvitor(inviteeAccountId, invitorAccountId cms.FAccountId) *serr.FError {
// 	invitorFriends, exists := gMapByInvitorAccount[invitorAccountId]
// 	if !exists {
// 		return nil
// 	}

// 	if len(invitorFriends) >= int(cms.FriendRow.MaxFriends) {
// 		return serr.New(serr.CodeInvitorFull, nil)
// 	}

// 	for _, friend := range invitorFriends {
// 		if friend.InvitorAccountId == inviteeAccountId {
// 			return serr.New(serr.CodeCannotInviteEachOther, nil)
// 		}
// 	}

// 	return nil
// }

// func lockedAddFriend(friend *FFriend) {
// 	gMapByInviteeUser[friend.UserId] = friend
// 	gMapByInviteeAccount[friend.AccountId] = friend

// 	gMapByInvitorUser[friend.InvitorUserId] = append(
// 		gMapByInvitorUser[friend.InvitorUserId], friend)
// 	gMapByInvitorAccount[friend.InvitorAccountId] = append(
// 		gMapByInvitorAccount[friend.InvitorAccountId], friend)
// }
