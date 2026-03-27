package wdb

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"fs1/cms"
	"time"
)

type FResetContent struct {
	Content      cms.EResetContent
	ResetTime    time.Time
	ResetCounter int
}

func GetResetContent(content cms.EResetContent) (*FResetContent, error) {
	const query string = `
	SELECT reset_dt, reset_counter FROM reset_contents WHERE content_name = ?
	`

	rc := &FResetContent{
		Content: content,
	}

	err := gDbe.QueryRow(query, content.String()).Scan(&rc.ResetTime, &rc.ResetCounter)
	if err != nil {
		return nil, err
	}

	return rc, nil
}

func GetServerResetContent(serverId cms.FServerId, content cms.EResetContent) (*FResetContent, error) {
	const query string = `
	SELECT reset_dt, reset_counter FROM server_reset_contents WHERE server_id = ? AND content_name = ?
	`

	rc := &FResetContent{
		Content: content,
	}

	err := gDbe.QueryRow(query, serverId, content.String()).Scan(&rc.ResetTime, &rc.ResetCounter)
	if err != nil {
		return nil, err
	}

	return rc, nil
}

func InsertResetContent(rc *FResetContent) error {
	const query string = `
	INSERT INTO reset_contents(content_name, reset_dt, reset_counter) VALUES (?, ?, ?)
	`

	return gDbe.ModifySingle(query, rc.Content.String(), rc.ResetTime, rc.ResetCounter)
}

func InsertServerResetContent(serverId cms.FServerId, rc *FResetContent) error {
	const query string = `
	INSERT INTO server_reset_contents(server_id, content_name, reset_dt, reset_counter) VALUES (?, ?, ?, ?)
	`

	return gDbe.ModifySingle(query, serverId, rc.Content.String(), rc.ResetTime, rc.ResetCounter)
}

func UpdateResetContent(rc *FResetContent) error {
	const query string = `
	UPDATE reset_contents SET reset_dt = ?, reset_counter = ?, updated_dt = CURRENT_TIMESTAMP()
		WHERE content_name = ?
	`

	return gDbe.ModifySingle(query, rc.ResetTime, rc.ResetCounter, rc.Content.String())
}

func UpdateServerResetContent(serverId cms.FServerId, rc *FResetContent) error {
	const query string = `
	UPDATE server_reset_contents SET reset_dt = ?, reset_counter = ?, updated_dt = CURRENT_TIMESTAMP()
		WHERE server_id = ? AND content_name = ?
	`

	return gDbe.ModifySingle(query, rc.ResetTime, rc.ResetCounter, serverId, rc.Content.String())
}
*/
