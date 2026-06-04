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

// queryLastPushdId 는 dev MySQL 에서 account 의 `users.last_pushd_id` 를 직접 조회.
// registerChat 이 pushd ownership 을 DB 에 기록(SetUserLastPushdId)했는지, 그래서
// per-user RPC(SendNewMailNotification 등)가 어느 pushd 로 라우팅되는지를 server
// 외부에서 검증하기 위한 helper. queryLastLobbydId 와 동일 패턴.
//
// account 가 없거나 user row 가 없으면 0 반환(미등록 초기값과 동일).
func queryLastPushdId(t *testing.T, account string) int {
	t.Helper()
	const dsn = "root:sq123$@tcp(localhost:3306)/fs1_game?parseTime=true&loc=Local&clientFoundRows=true&timeout=2s"
	db, err := sql.Open("mysql", dsn)
	if err != nil {
		t.Fatalf("sql.Open: %v", err)
	}
	defer db.Close()
	var nodeId int
	err = db.QueryRow(`
		SELECT u.last_pushd_id
		FROM users u
		JOIN accounts a ON a.account_id = u.account_id
		WHERE a.dev_account = ?
		LIMIT 1
	`, account).Scan(&nodeId)
	if err == sql.ErrNoRows {
		return 0
	}
	if err != nil {
		t.Fatalf("queryLastPushdId(%s): %v", account, err)
	}
	return nodeId
}

// forceUserLastPushdId 는 account 의 user row 의 `last_pushd_id` 를 직접 지정한다.
// sweep 제거 후의 pushd 소유권 lazy self-heal 을 검증할 때, "등록된 적 없는 dead
// pushd 노드를 가리키는 stale 상태" 를 결정적으로 재현하기 위한 helper.
func forceUserLastPushdId(t *testing.T, account string, pushdId int) {
	t.Helper()
	const dsn = "root:sq123$@tcp(localhost:3306)/fs1_game?parseTime=true&loc=Local&clientFoundRows=true&timeout=2s"
	db, err := sql.Open("mysql", dsn)
	if err != nil {
		t.Fatalf("sql.Open: %v", err)
	}
	defer db.Close()
	res, err := db.Exec(`
		UPDATE users u
		JOIN accounts a ON a.account_id = u.account_id
		SET u.last_pushd_id = ?
		WHERE a.dev_account = ?
	`, pushdId, account)
	if err != nil {
		t.Fatalf("forceUserLastPushdId(%s): %v", account, err)
	}
	n, err := res.RowsAffected()
	if err != nil {
		t.Fatalf("forceUserLastPushdId(%s) RowsAffected: %v", account, err)
	}
	if n == 0 {
		t.Fatalf("forceUserLastPushdId(%s): no rows updated — user row missing?", account)
	}
}
