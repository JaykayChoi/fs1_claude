package wdb

import (
	"errors"
	"fs1/cms"
)

// Phase F1: lobbyd/pushd 노드 위치 추적 (users.last_lobbyd_id / last_pushd_id).
//
// 두 가지 용도:
//   1. Cross-lobbyd dup-login 감지 — CompareAndSwapUserLastLobbydId 가 atomic
//      WHERE-predicate UPDATE 로 race-free 한 claim. SELECT FOR UPDATE +
//      gDbe.NewBatch() 트랜잭션 대신 단일 UPDATE 의 optimistic CAS 사용.
//      InnoDB 의 row-level lock 이 같은 row 의 동시 UPDATE 를 serialize.
//   2. GM kick — last_lobbyd_id 로 user 가 어느 lobbyd 에 있는지 조회 →
//      Redis registry 에서 addr 획득 → 그 lobbyd 의 internal kick API 호출.
//
// 값 의미:
//   0 = offline (또는 evicted 노드의 cleanup 완료)
//   >0 = 현재 그 nodeId 의 lobbyd 가 해당 user 의 session 보유 (또는 보유 중이었음)

// GetUserLoginState 는 CAS-based login claim 의 Step A.
// 현재 last_lobbyd_id (prev) 와 user_id 를 읽어, 호출자가 그 값을 기준으로
// CompareAndSwapUserLastLobbydId 를 호출하도록 한다. row-lock 안 함.
func GetUserLoginState(accountId cms.FAccountId, serverId cms.FServerId) (
	userId cms.FUserId, prevNodeId int, err error,
) {
	const query string = `
	SELECT user_id, last_lobbyd_id
	FROM users
	WHERE account_id = ? AND server_id = ?
	`
	err = gDbe.QueryRow(query, accountId, serverId).Scan(&userId, &prevNodeId)
	return
}

// CompareAndSwapUserLastLobbydId 가 atomic 한 ownership 클레임을 시도한다.
//
// 단일 UPDATE 의 WHERE-predicate 에 expectedPrev 를 넣어 lost-update 방어 —
// 두 동시 호출이 같은 row 를 노릴 때, InnoDB 의 row lock 이 직렬화하고
// 두 번째 호출의 WHERE 가 false 가 되어 rows-affected = 0 으로 반환.
//
// 격리 수준 의존성: 이 CAS 동작은 MySQL InnoDB 의 default REPEATABLE READ +
// row-level lock (X lock on UPDATE) 가정에 기반. 운영 yml 의 transaction
// isolation 을 READ UNCOMMITTED 로 낮추거나 별도 storage engine 으로 바꾸면
// lost-update 가능성. Phase J 통합 테스트가 N goroutine 으로 동일 row 의 CAS
// race 를 돌려 정확히 1 winner 가 나오는지 검증해야 함 (SESSION_TODO).
//
// returns:
//   won = true  → 1 row updated. 이 호출자가 claim 획득. expectedPrev != newNodeId
//                 일 때만 dup-kick 필요 여부 판단.
//   won = false → 0 row updated. 동시에 다른 호출자가 last_lobbyd_id 변경.
//                 caller 는 GetUserLoginState 로 prev 재조회 후 retry.
//   err != nil  → SQL 오류. caller 가 retry/abort 결정.
func CompareAndSwapUserLastLobbydId(
	accountId cms.FAccountId, serverId cms.FServerId,
	expectedPrev int, newNodeId int,
) (won bool, err error) {
	const query string = `
	UPDATE users
	SET last_lobbyd_id = ?, updated_dt = CURRENT_TIMESTAMP()
	WHERE account_id = ? AND server_id = ? AND last_lobbyd_id = ?
	`
	rowsAffected, err := gDbe.Modify(query, newNodeId, accountId, serverId, expectedPrev)
	if err != nil {
		return false, err
	}
	return rowsAffected == 1, nil
}

// ClearUserLastLobbydId — 로그아웃/expire 경로. 값을 0 으로 무조건 set.
//
// DEPRECATED at call sites: cross-lobbyd take-over race 가 있어 직접 호출 금지.
// 새 코드는 ClearUserLastLobbydIdIfOwner 사용. 이 함수는 backward-compat 차원에서
// 유지되며, "정말로 owner 와 무관하게 0 으로 reset 해야 한다" 가 명시적인 경우
// (예: GM 운영 강제 reset) 에만 사용.
func ClearUserLastLobbydId(accountId cms.FAccountId, serverId cms.FServerId) error {
	const query string = `
	UPDATE users
	SET last_lobbyd_id = 0, updated_dt = CURRENT_TIMESTAMP()
	WHERE account_id = ? AND server_id = ?
	`
	_, err := gDbe.Modify(query, accountId, serverId)
	return err
}

// ClearUserLastLobbydIdIfOwner — CAS-WHERE-self clear. expectedNodeId 가 현재
// last_lobbyd_id 와 일치할 때만 0 으로 reset. 그 외 (이미 다른 lobbyd 가 take-
// over 했거나 0 인 경우) 는 0-row UPDATE → no-op.
//
// 이 패턴이 옵션 C 의 메커니즘 안전망: prev lobbyd 의 늦은 logout 이 새 owner
// 의 ownership 을 덮어쓰는 race 를 차단. 정책 layer (session.go 의 reason 분기)
// 와 함께 defense in depth.
//
// 반환되는 cleared 는 "내가 owner 였고 0 으로 reset 했다" 의미 — 모니터링용.
func ClearUserLastLobbydIdIfOwner(
	accountId cms.FAccountId, serverId cms.FServerId, expectedNodeId int,
) (cleared bool, err error) {
	if expectedNodeId == 0 {
		// expectedNodeId=0 인 호출은 의미가 없음 (이미 0 이라는 가정으로 0 으로
		// reset 하려는 것). 명시적으로 reject 하여 호출자 버그 노출.
		return false, errors.New("ClearUserLastLobbydIdIfOwner: expectedNodeId 0 not allowed")
	}
	const query string = `
	UPDATE users
	SET last_lobbyd_id = 0, updated_dt = CURRENT_TIMESTAMP()
	WHERE account_id = ? AND server_id = ? AND last_lobbyd_id = ?
	`
	rowsAffected, err := gDbe.Modify(query, accountId, serverId, expectedNodeId)
	if err != nil {
		return false, err
	}
	return rowsAffected == 1, nil
}

// SetUserLastPushdId — registerChat 핸들러가 사용. notifier.RegisterUser 성공 후 호출.
// Phase G2 의 compensation rollback 패턴: 실패 시 caller 가 UnregisterUserDirect 로 pushd 측 cleanup.
func SetUserLastPushdId(accountId cms.FAccountId, serverId cms.FServerId, pushdNodeId int) error {
	const query string = `
	UPDATE users
	SET last_pushd_id = ?, updated_dt = CURRENT_TIMESTAMP()
	WHERE account_id = ? AND server_id = ?
	`
	_, err := gDbe.Modify(query, pushdNodeId, accountId, serverId)
	return err
}

// ClearUserLastPushdId — 무조건 0 으로 reset. ClearUserLastLobbydId 와 동일하게
// DEPRECATED at call sites: 새 코드는 ClearUserLastPushdIdIfOwner 사용.
func ClearUserLastPushdId(accountId cms.FAccountId, serverId cms.FServerId) error {
	const query string = `
	UPDATE users
	SET last_pushd_id = 0, updated_dt = CURRENT_TIMESTAMP()
	WHERE account_id = ? AND server_id = ?
	`
	_, err := gDbe.Modify(query, accountId, serverId)
	return err
}

// ClearUserLastPushdIdIfOwner — CAS-WHERE-self clear. ClearUserLastLobbydIdIfOwner
// 의 pushd mirror. notifier.UnregisterUser 가 RPC 성공 후 자기가 알고 있는
// pushdNodeId 와 DB 가 일치할 때만 reset — 그 사이 새 registerChat 이 다른 pushd
// 로 take-over 했으면 no-op.
func ClearUserLastPushdIdIfOwner(
	accountId cms.FAccountId, serverId cms.FServerId, expectedNodeId int,
) (cleared bool, err error) {
	if expectedNodeId == 0 {
		return false, errors.New("ClearUserLastPushdIdIfOwner: expectedNodeId 0 not allowed")
	}
	const query string = `
	UPDATE users
	SET last_pushd_id = 0, updated_dt = CURRENT_TIMESTAMP()
	WHERE account_id = ? AND server_id = ? AND last_pushd_id = ?
	`
	rowsAffected, err := gDbe.Modify(query, accountId, serverId, expectedNodeId)
	if err != nil {
		return false, err
	}
	return rowsAffected == 1, nil
}

// GetUserLastPushdId — notifier 가 push RPC 보낼 target nodeId 결정에 사용.
// 0 반환 시 "online 상태로 등록된 pushd 없음" — caller 는 no-op 또는 fresh pick.
// 행이 없는 경우 (account/server 조합 없음) 도 0 + sql.ErrNoRows.
func GetUserLastPushdId(accountId cms.FAccountId, serverId cms.FServerId) (int, error) {
	const query string = `
	SELECT last_pushd_id
	FROM users
	WHERE account_id = ? AND server_id = ?
	`
	var nodeId int
	if err := gDbe.QueryRow(query, accountId, serverId).Scan(&nodeId); err != nil {
		return 0, err
	}
	return nodeId, nil
}

// ClearLastLobbydIdForNode — realmd 의 stale entry cleanup.
// nodeId 가 evict 되면 그 노드를 가리키던 모든 user 의 last_lobbyd_id 를 0 으로.
//
// 안전성: WHERE last_lobbyd_id = ? predicate 가 이미 0 인 row 를 매치 안 함 →
// 동시에 다른 노드 (다른 nodeId) 가 로그인한 user 의 행은 건드리지 않음.
// realmd 가 N번 노드 evict 신호 받았는데 그 사이 다른 노드가 user 를
// 클레임했다면 CAS-friendly idempotent 동작.
//
// returns rowsAffected — 운영 모니터링용 (몇 명이 evict 의 영향 받았는지).
func ClearLastLobbydIdForNode(nodeId int) (int64, error) {
	if nodeId == 0 {
		// 의도 보호: 0 → 0 update 가 전체 row 를 휩쓸어 갈 위험은 없지만 (WHERE = 0
		// AND set = 0 은 no-op), 호출 자체가 잘못된 의미. 명시적 reject.
		return 0, errors.New("ClearLastLobbydIdForNode: nodeId 0 not allowed")
	}
	const query string = `
	UPDATE users
	SET last_lobbyd_id = 0, updated_dt = CURRENT_TIMESTAMP()
	WHERE last_lobbyd_id = ?
	`
	return gDbe.Modify(query, nodeId)
}

// ClearLastPushdIdForNode — realmd 의 pushd evict cleanup. ClearLastLobbydIdForNode 의 mirror.
func ClearLastPushdIdForNode(nodeId int) (int64, error) {
	if nodeId == 0 {
		return 0, errors.New("ClearLastPushdIdForNode: nodeId 0 not allowed")
	}
	const query string = `
	UPDATE users
	SET last_pushd_id = 0, updated_dt = CURRENT_TIMESTAMP()
	WHERE last_pushd_id = ?
	`
	return gDbe.Modify(query, nodeId)
}

// GetDistinctNonZeroLastLobbydIds 가 users 테이블 안의 distinct last_lobbyd_id
// (0 제외) 를 반환. realmd 의 health-check 가 사용:
//   1. 이 함수로 "DB 에 살아있는 ownership" 가진 nodeId 들 수집
//   2. 각 nodeId 가 wredis registry 에 fresh entry 인지 검사
//   3. 등록 안 된 nodeId 면 ClearLastLobbydIdForNode 로 일괄 정리
//
// idx_users_last_lobbyd_id 가 있어 DISTINCT 도 효율적 (loose index scan 등).
func GetDistinctNonZeroLastLobbydIds() ([]int, error) {
	const query string = `
	SELECT DISTINCT last_lobbyd_id
	FROM users
	WHERE last_lobbyd_id != 0
	`
	rows, err := gDbe.Query(query)
	if err != nil {
		return nil, err
	}
	defer rows.Close()
	out := []int{}
	for rows.Next() {
		var id int
		if err := rows.Scan(&id); err != nil {
			return nil, err
		}
		out = append(out, id)
	}
	return out, rows.Err()
}

// GetDistinctNonZeroLastPushdIds — GetDistinctNonZeroLastLobbydIds 의 pushd mirror.
func GetDistinctNonZeroLastPushdIds() ([]int, error) {
	const query string = `
	SELECT DISTINCT last_pushd_id
	FROM users
	WHERE last_pushd_id != 0
	`
	rows, err := gDbe.Query(query)
	if err != nil {
		return nil, err
	}
	defer rows.Close()
	out := []int{}
	for rows.Next() {
		var id int
		if err := rows.Scan(&id); err != nil {
			return nil, err
		}
		out = append(out, id)
	}
	return out, rows.Err()
}
