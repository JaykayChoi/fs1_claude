package friend

import "fs1/cms"

func Init() error {
	// FS1: friend DB 로드/genv.GFriendLvUp 연결 미구현
	return nil
}

func GetInvitorUserIdOfInvitee(inviteeUserId cms.FUserId) cms.FUserId {
	// FS1: friend 조회 미구현
	return cms.UserIdInvalid
}
