package wdb

import (
	"database/sql"
	"errors"
	"fs1/cms"
	"fs1/lobbyd/genv"
)

// func RegisterNickname(userId cms.FUserId, nickname string, chatProfileImageNo cms.FChatProfileImageNo) error {
// 	query := `
// 	INSERT INTO nicknames (user_id, nickname, nickname_change_count, chat_profile_image_no)
// 		VALUES (?, ?, ?, ?)
// 	`

// 	return gDbe.ModifySingle(query, userId, nickname, 0, chatProfileImageNo)
// }

// func RegisterNicknameAuto(userId cms.FUserId, nickname string, chatProfileImageNo cms.FChatProfileImageNo) error {
// 	query := `
// 	INSERT INTO nicknames (user_id, nickname, nickname_change_count, chat_profile_image_no)
// 		VALUES (?, ?, ?, ?)
// 	`

// 	return gDbe.ModifySingle(query, userId, nickname, 0, chatProfileImageNo)
// }

func RegisterNickname(userId cms.FUserId, nickname string, chatProfileImageNo int32) error {
	query := `
	INSERT INTO nicknames (user_id, nickname, nickname_change_count, chat_profile_image_no)
		VALUES (?, ?, ?, ?)
	`

	return gDbe.ModifySingle(query, userId, nickname, 0, chatProfileImageNo)
}

func RegisterNicknameAuto(userId cms.FUserId, nickname string, chatProfileImageNo int32) error {
	query := `
	INSERT INTO nicknames (user_id, nickname, nickname_change_count, chat_profile_image_no)
		VALUES (?, ?, ?, ?)
	`

	return gDbe.ModifySingle(query, userId, nickname, 0, chatProfileImageNo)
}

// func ChangeNickname(userId cms.FUserId, nickname string, changeCount int, itemDiff *genv.FItemDiff) error {
// 	query := `
// 	UPDATE nicknames SET nickname = ?, nickname_change_count = ?,
// 		updated_dt = CURRENT_TIMESTAMP() WHERE user_id = ?
// 	`

// 	if genv.IsEmptyItemDiff(itemDiff) {
// 		return gDbe.ModifySingle(query, nickname, changeCount, userId)
// 	}

// 	batch, err := gDbe.NewBatch()
// 	if err != nil {
// 		return err
// 	}

// 	batch.ModifySingle(query, nickname, changeCount, userId)

// 	saveInventoryBatch(userId, itemDiff, batch)

// 	return batch.End()
// }

func GetUserIdByNickname(nickname string) cms.FUserId {
	const query string = `
	SELECT user_id FROM nicknames where nickname = ?
	`

	var userId cms.FUserId
	err := gDbe.QueryRow(query, nickname).Scan(&userId)
	if err == nil {
		return userId
	}

	return cms.UserIdInvalid
}

// func ChangeChatProfileImage(userId cms.FUserId, chatProfileImageNo cms.FChatProfileImageNo) error {
// 	query := `
// 	UPDATE nicknames SET chat_profile_image_no = ?, updated_dt = CURRENT_TIMESTAMP() WHERE user_id = ?
// 	`

// 	return gDbe.ModifySingle(query, chatProfileImageNo, userId)
// }

func GetProfile(userId cms.FUserId) (*genv.FUserProfile, error) {
	// const query string = `
	// SELECT nickname, nickname_change_count, chat_profile_image_no FROM nicknames where user_id = ?
	// `

	// nickname := ""
	// nicknameChangeCount := 0
	// chatProfileImageNo := cms.DefaultChatProfileImageRow.No

	// err := gDbe.QueryRow(query, userId).Scan(&nickname, &nicknameChangeCount, &chatProfileImageNo)
	// if err == nil || errors.Is(err, sql.ErrNoRows) {
	// 	return &genv.FUserProfile{
	// 		Name:                nickname,
	// 		NameChangeCount:     nicknameChangeCount,
	// 		ChatProfileImageRow: cms.GetChatProfileImageRow(chatProfileImageNo),
	// 	}, nil
	// } else {
	// 	return nil, err
	// }

	const query string = `
	SELECT nickname, nickname_change_count FROM nicknames where user_id = ?
	`

	nickname := ""
	nicknameChangeCount := 0

	err := gDbe.QueryRow(query, userId).Scan(&nickname, &nicknameChangeCount)
	if err == nil || errors.Is(err, sql.ErrNoRows) {
		return &genv.FUserProfile{
			Name:            nickname,
			NameChangeCount: nicknameChangeCount,
		}, nil
	} else {
		return nil, err
	}
}
