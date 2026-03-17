package wdb

import (
	"fs1/cms"
)

func DeleteAccount(accountId cms.FAccountId) error {
	const query string = `
	UPDATE accounts SET deleted_dt = CURRENT_TIMESTAMP() WHERE account_id = ?
	`

	return gDbe.ModifySingle(query, accountId)
}
