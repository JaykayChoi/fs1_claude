//go:build integration

package integration

import (
	"database/sql"
	"testing"

	_ "github.com/go-sql-driver/mysql"
)

// queryLastLobbydId 는 dev MySQL 에서 account 의 `users.last_lobbyd_id` 를 직접
// 조회. integration 테스트가 ownership CAS 결과를 검증할 때 server 외부에서
// "DB 가 실제로 어떤 상태냐" 를 확인하기 위한 helper.
//
// account 가 없거나 user row 가 없으면 0 반환 (CAS 초기값과 동일하게 처리).
//
// dev DSN 은 harness/prereq.go 와 일치 — 같은 docker-compose MySQL.
func queryLastLobbydId(t *testing.T, account string) int {
	t.Helper()
	const dsn = "root:sq123$@tcp(localhost:3306)/fs1_game?parseTime=true&loc=Local&clientFoundRows=true&timeout=2s"
	db, err := sql.Open("mysql", dsn)
	if err != nil {
		t.Fatalf("sql.Open: %v", err)
	}
	defer db.Close()
	// accounts → users 한 hop. accounts.dev_account 가 kaiju 의 account 문자열.
	var nodeId int
	err = db.QueryRow(`
		SELECT u.last_lobbyd_id
		FROM users u
		JOIN accounts a ON a.account_id = u.account_id
		WHERE a.dev_account = ?
		LIMIT 1
	`, account).Scan(&nodeId)
	if err == sql.ErrNoRows {
		return 0
	}
	if err != nil {
		t.Fatalf("queryLastLobbydId(%s): %v", account, err)
	}
	return nodeId
}
