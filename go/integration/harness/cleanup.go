//go:build integration

package harness

import (
	"context"
	"database/sql"
	"fmt"
	"strings"
	"testing"
	"time"

	"github.com/redis/go-redis/v9"
)

// IntegrationAccountPrefix — 통합 테스트에서 만든 dev_account 는 모두 이 prefix
// 로 시작. cleanup 이 production / dev 운영자가 만든 account 와 정확히 구분
// 가능하도록 명시 prefix.
const IntegrationAccountPrefix = "it-"

// CleanupTestData — test 시작/종료 시 dev MySQL + dev Redis 의 이전 통합 테스트
// 잔재를 정리. 격리 안 하면:
//   - `accounts` / `users` row 가 누적 → A2 의 ListLive count assertion 깨짐
//   - wredis `live:lobbyd:*` stale entry → 시나리오 간 cache poisoning
//
// 본 helper 는 idempotent. New() 가 시작 시 자동 호출.
//
// 안전성: account 는 `IntegrationAccountPrefix` 로 시작하는 row 만 삭제. wredis
// 는 `live:lobbyd:*` / `live:pushd:*` / `live:pushd-notify:*` keys 만. 운영
// 환경에서 실수로 돌리지 않도록 build tag 로 격리.
func CleanupTestData() error {
	if err := cleanupMySQL(); err != nil {
		return fmt.Errorf("mysql cleanup: %w", err)
	}
	if err := cleanupRedis(); err != nil {
		return fmt.Errorf("redis cleanup: %w", err)
	}
	return nil
}

func cleanupMySQL() error {
	const dsn = "root:sq123$@tcp(localhost:3306)/fs1_game?parseTime=true&loc=Local&clientFoundRows=true&timeout=2s"
	db, err := sql.Open("mysql", dsn)
	if err != nil {
		return err
	}
	defer db.Close()
	ctx, cancel := context.WithTimeout(context.Background(), 5*time.Second)
	defer cancel()

	// account_id 들을 먼저 모은다 — users / nicknames / dev_accounts 등 FK 가
	// 걸린 모든 table 에서 같은 account_id 를 지워야 하므로 정확한 set 필요.
	rows, err := db.QueryContext(ctx,
		"SELECT account_id FROM accounts WHERE dev_account LIKE ?",
		IntegrationAccountPrefix+"%")
	if err != nil {
		return err
	}
	defer rows.Close()
	var ids []any
	for rows.Next() {
		var id int64
		if err := rows.Scan(&id); err != nil {
			return err
		}
		ids = append(ids, id)
	}
	if err := rows.Err(); err != nil {
		return err
	}
	if len(ids) == 0 {
		return nil
	}

	// 순서: users (last_lobbyd_id 관련 row) → accounts.
	// nicknames 도 dev account 시 자동 발급되므로 정리 — accounts 에 onDelete
	// cascade 가 없는 경우 대비. lobbyd_locking_order 와 별개로 cleanup 은
	// transaction 없이 best-effort (각 DELETE 가 실패해도 다른 단계 진행).
	placeholders := strings.Repeat("?,", len(ids))
	placeholders = placeholders[:len(placeholders)-1] // trailing comma

	deletes := []string{
		"DELETE FROM users WHERE account_id IN (" + placeholders + ")",
		"DELETE FROM nicknames WHERE account_id IN (" + placeholders + ")",
		"DELETE FROM accounts WHERE account_id IN (" + placeholders + ")",
	}
	for _, stmt := range deletes {
		if _, err := db.ExecContext(ctx, stmt, ids...); err != nil {
			// nicknames table 이 없는 경우 등 — best-effort 로 무시.
			// users / accounts 의 실패만 fatal.
			if strings.Contains(stmt, "nicknames") {
				continue
			}
			return fmt.Errorf("exec %q: %w", stmt, err)
		}
	}
	return nil
}

func cleanupRedis() error {
	c := redis.NewClient(&redis.Options{
		Addr:        "localhost:6379",
		DialTimeout: 2 * time.Second,
	})
	defer c.Close()
	ctx, cancel := context.WithTimeout(context.Background(), 5*time.Second)
	defer cancel()

	patterns := []string{"live:lobbyd:*", "live:pushd:*", "live:pushd-notify:*"}
	for _, pat := range patterns {
		var cursor uint64
		for {
			keys, next, err := c.Scan(ctx, cursor, pat, 100).Result()
			if err != nil {
				return fmt.Errorf("scan %s: %w", pat, err)
			}
			if len(keys) > 0 {
				if err := c.Del(ctx, keys...).Err(); err != nil {
					return fmt.Errorf("del %v: %w", keys, err)
				}
			}
			if next == 0 {
				break
			}
			cursor = next
		}
	}
	return nil
}

// MustCleanupTestData 는 testing 에서 즉시 사용 — failure 면 t.Fatalf.
func MustCleanupTestData(t *testing.T) {
	t.Helper()
	if err := CleanupTestData(); err != nil {
		t.Fatalf("cleanup test data: %v", err)
	}
}
