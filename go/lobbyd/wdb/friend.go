package wdb

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import "fs1/cms"

type FFriend struct {
	UserId           cms.FUserId
	AccountId        cms.FAccountId
	Lv               int
	InvitorUserId    cms.FUserId
	InvitorAccountId cms.FAccountId
}

func GetFriends() ([]*FFriend, error) {
	const query = `
	SELECT f.user_id, f.account_id, h.lv, f.invitor_user_id, f.invitor_account_id
	FROM
		friends f
	JOIN
		heroes h ON f.user_id = h.user_id
	`

	rows, err := gDbe.Query(query)

	if err != nil {
		return nil, err
	}
	defer rows.Close()

	friends := make([]*FFriend, 0)

	for rows.Next() {
		friend := &FFriend{}
		err = rows.Scan(&friend.UserId, &friend.AccountId, &friend.Lv,
			&friend.InvitorUserId, &friend.InvitorAccountId)
		if err != nil {
			return nil, err
		}

		friends = append(friends, friend)
	}

	return friends, rows.Err()
}

func CreateFriend(friend *FFriend) error {
	const query = `
	INSERT INTO friends (user_id, account_id, invitor_user_id, invitor_account_id)
		VALUES (?, ?, ?, ?)
	`

	return gDbe.ModifySingle(query, friend.UserId, friend.AccountId,
		friend.InvitorUserId, friend.InvitorAccountId)
}
*/
