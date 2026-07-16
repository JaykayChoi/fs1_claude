//go:build integration

package harness

import (
	"context"
	"database/sql"
	"fmt"
	"strings"
	"testing"
	"time"

	_ "github.com/go-sql-driver/mysql"
	"github.com/redis/go-redis/v9"
)

// IntegrationAccountPrefix — 통합 테스트에서 만든 dev_account 는 모두 이 prefix
// 로 시작. cleanup 이 production / dev 운영자가 만든 account 와 정확히 구분
// 가능하도록 명시 prefix.
const IntegrationAccountPrefix = "it-"

// devDSN — integration 테스트의 dev MySQL connection string. 모든 cleanup
// helper 가 단일 truth 사용. credential 변경 (운영자 password rotate 등) 시 본
// 한 곳만 갱신.
//
// 안전: build tag `integration` 으로 격리. dev `localhost:3306` 만 대상.
const devDSN = "root:sq123$@tcp(localhost:3306)/fs1_game?parseTime=true&loc=Local&clientFoundRows=true&timeout=2s"

// CleanupTestData — test 시작/종료 시 dev MySQL + dev Redis 의 이전 통합 테스트
// 잔재를 정리. 격리 안 하면:
//   - `accounts` / `users` row 가 누적 → A2 의 ListLive count assertion 깨짐
//   - wredis `live:lobbyd:*` stale entry → 시나리오 간 cache poisoning
//
// 본 helper 는 idempotent. New() 가 시작 시 자동 호출.
//
// 안전성: account 는 `IntegrationAccountPrefix` 로 시작하는 row 만 삭제. wredis
// 는 cleanupRedis 의 `patterns` 슬라이스가 매칭하는 키만 (FS1-CLEANUP marker —
// 현재 키 집합은 그 슬라이스 참조). 운영 환경에서 실수로 돌리지 않도록 build tag 로 격리.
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
	db, err := sql.Open("mysql", devDSN)
	if err != nil {
		return err
	}
	defer db.Close()
	ctx, cancel := context.WithTimeout(context.Background(), 5*time.Second)
	defer cancel()

	// account_id + user_id 들을 먼저 모은다 — schema 의 user-FK 테이블 (items,
	// vaults, facilities, crews, fleets) 가 user_id 로 묶여서 별도 IN list 필요.
	rows, err := db.QueryContext(ctx, `
		SELECT a.account_id, COALESCE(u.user_id, 0)
		FROM accounts a
		LEFT JOIN users u ON u.account_id = a.account_id
		WHERE a.dev_account LIKE ?`,
		IntegrationAccountPrefix+"%")
	if err != nil {
		return err
	}
	defer rows.Close()
	var accountIds, userIds []any
	for rows.Next() {
		var accountId, userId int64
		if err := rows.Scan(&accountId, &userId); err != nil {
			return err
		}
		accountIds = append(accountIds, accountId)
		if userId != 0 {
			userIds = append(userIds, userId)
		}
	}
	if err := rows.Err(); err != nil {
		return err
	}
	if len(accountIds) == 0 {
		return nil
	}
	return deleteTestRows(ctx, db, accountIds, userIds)
}

// deleteTestRows — user-FK 테이블들 DELETE.
//
// FS1-CLEANUP: 본 list 는 `.claude/rules/MYSQL_SCHEMA.md` 의 user/account-FK 테이블 전체.
// **schema 변경 시 본 list 도 함께 갱신.** 누락 시 cleanup 가 orphan row 남김.
// 신규 user-FK 테이블 추가 시:
//
//	1. MYSQL_SCHEMA.md 의 새 테이블 entry 확인
//	2. 본 함수의 byUserId 또는 byAccountId list 에 한 줄 추가
//	3. `go/lobbyd/wdb_test.go` 의 `removeTestAccount` 도 같이 갱신
//	4. `.claude/rules/GO_TEST_POLICY.md` 의 cleanup invariant 참고
//
// 운영 환경 안전: dev_account LIKE 'it-%' 필터링된 row 만 대상. operator 가 만든
// account 와 절대 안 부딪침. build tag `integration` 으로 격리도.
func deleteTestRows(ctx context.Context, db *sql.DB, accountIds, userIds []any) error {
	// guard: 빈 list 면 `IN ()` 같은 invalid SQL 생성 회피. caller 가 이미 검사
	// 하지만 helper 차원에서 defensive.
	if len(accountIds) == 0 {
		return nil
	}
	// account_id 로 FK 잡힌 테이블.
	byAccountId := []string{
		"DELETE FROM apple_accounts WHERE account_id IN (%s)",
		"DELETE FROM google_accounts WHERE account_id IN (%s)",
		"DELETE FROM guests WHERE account_id IN (%s)",
		"DELETE FROM users WHERE account_id IN (%s)",
		"DELETE FROM accounts WHERE account_id IN (%s)", // 마지막 — FK target.
	}
	// user_id 로 FK 잡힌 테이블 (users 보다 먼저 정리).
	byUserId := []string{
		"DELETE FROM vaults WHERE user_id IN (%s)",
		"DELETE FROM items WHERE user_id IN (%s)",
		"DELETE FROM nicknames WHERE user_id IN (%s)",
		"DELETE FROM facilities WHERE user_id IN (%s)",
		"DELETE FROM crews WHERE user_id IN (%s)",
		"DELETE FROM fleets WHERE user_id IN (%s)",
		"DELETE FROM ships WHERE user_id IN (%s)",
		"DELETE FROM shipyards WHERE user_id IN (%s)",
		"DELETE FROM mails WHERE user_id IN (%s)",
		"DELETE FROM mail_pendings WHERE user_id IN (%s)",
		"DELETE FROM main_quests WHERE user_id IN (%s)",
		"DELETE FROM play_tracks WHERE user_id IN (%s)",
		"DELETE FROM ports WHERE user_id IN (%s)",
		"DELETE FROM crew_unhired_records WHERE user_id IN (%s)",
		// auctions/auction_sales 는 global 테이블 (PK=id) — test user 가 판 매물은
		// seller_user_id 로 걸린다. (test user 간 거래만 발생하므로 buyer 축 정리는 불필요.)
		"DELETE FROM auctions WHERE seller_user_id IN (%s)",
		"DELETE FROM auction_sales WHERE seller_user_id IN (%s)",
		// guild tables (FS1-CLEANUP): guild_members/guild_applicants key on user_id, guilds on
		// master_user_id (a userId), and guild_items on guild_id (NOT user_id). guild_items is
		// therefore cleaned through the test user's membership — DELETE by the guild_id the user
		// belongs to (mirrors auctions cleaning by seller_user_id). guild_items MUST run FIRST,
		// while its subquery can still read guild_members; guilds LAST so a disband/leave/transfer
		// on any test master is caught. Each stmt takes the SAME userIds placeholder set.
		"DELETE FROM guild_items WHERE guild_id IN (SELECT guild_id FROM guild_members WHERE user_id IN (%s))",
		"DELETE FROM guild_applicants WHERE user_id IN (%s)",
		"DELETE FROM guild_members WHERE user_id IN (%s)",
		"DELETE FROM guilds WHERE master_user_id IN (%s)",
		// FS1-CLEANUP: friend_help user-FK 테이블. friend_give_daily/friend_daily 는 user_id,
		// facility_help_boosts 는 시설 OWNER 의 user_id 로 정리. wdb_test.go::removeTestAccount 와 sync.
		"DELETE FROM friend_give_daily WHERE user_id IN (%s)",
		"DELETE FROM friend_daily WHERE user_id IN (%s)",
		"DELETE FROM facility_help_boosts WHERE user_id IN (%s)",
	}

	// 순서: user_id 의존 → account_id 의존 (FK chain).
	if len(userIds) > 0 {
		uPh := placeholders(len(userIds))
		for _, tpl := range byUserId {
			stmt := fmt.Sprintf(tpl, uPh)
			if _, err := db.ExecContext(ctx, stmt, userIds...); err != nil {
				// best-effort — 테이블이 아직 schema 에 없을 수 있음 (walking-skeleton).
				continue
			}
		}
	}
	aPh := placeholders(len(accountIds))
	for _, tpl := range byAccountId {
		stmt := fmt.Sprintf(tpl, aPh)
		if _, err := db.ExecContext(ctx, stmt, accountIds...); err != nil {
			// users / accounts 실패는 critical.
			if strings.Contains(stmt, "FROM users") || strings.Contains(stmt, "FROM accounts") {
				return fmt.Errorf("exec %q: %w", stmt, err)
			}
		}
	}
	return nil
}

func placeholders(n int) string {
	if n == 0 {
		return ""
	}
	s := strings.Repeat("?,", n)
	return s[:len(s)-1]
}

// RemoveKaijuFromDb — load test / 통합 test 의 봇 cleanup. `lobbyd_test` 의
// `removeKaijuFromDb` 와 같은 의미를 통합 환경에서 제공.
//
// 사용:
//
//	k, err := harness.PrepareDevToPlay(baseURL)
//	if err != nil { ... }
//	defer harness.RemoveKaijuFromDb(t, k)   // ← 본 메서드
//
// 실패 시 `t.Logf` 로 surface — silent swallow 방지 (failure 가 누적되어 다음
// MustCleanupTestData 가 5s timeout 에 걸리는 silent regression 회피). 최종
// fallback 은 다음 test 시작의 prefix 매칭 cleanup. interface 는 numeric
// getter (`int`) 만 사용 — `cms` package 의존 안 함.
func RemoveKaijuFromDb(t *testing.T, k interface {
	NumAccountId() int
	NumUserId() int
}) {
	t.Helper()
	db, err := sql.Open("mysql", devDSN)
	if err != nil {
		t.Logf("RemoveKaijuFromDb: sql.Open failed (skipping per-bot cleanup, fallback to MustCleanupTestData): %v", err)
		return
	}
	defer db.Close()
	ctx, cancel := context.WithTimeout(context.Background(), 3*time.Second)
	defer cancel()
	accountIds := []any{int64(k.NumAccountId())}
	var userIds []any
	if uid := int64(k.NumUserId()); uid != 0 {
		userIds = append(userIds, uid)
	}
	if err := deleteTestRows(ctx, db, accountIds, userIds); err != nil {
		t.Logf("RemoveKaijuFromDb: deleteTestRows account=%d user=%d failed (fallback to MustCleanupTestData next run): %v",
			k.NumAccountId(), k.NumUserId(), err)
	}
}

func cleanupRedis() error {
	c := redis.NewClient(&redis.Options{
		Addr:        "localhost:6379",
		DialTimeout: 2 * time.Second,
	})
	defer c.Close()
	ctx, cancel := context.WithTimeout(context.Background(), 5*time.Second)
	defer cancel()

	// FS1-CLEANUP: trade 시세 percent hashes (tradePricePercents:*), per-port 총독 tax
	// hashes (tradeTaxPermille:*), per-port commerce-level hashes (townCommerce:*), the
	// per-user buyableCount restock-window state (tradeBought:* — phase 3), the per-(port) active
	// market-event hashes (tradeEvents:* — phase 5), the per-(user) personal-investment
	// accumulator hashes (townInvestAccum:*), and the per-server mean-reversion +
	// commerce-exp-decay last-advanced stamps (tradePricePercentLastAdvanced,
	// townExpDecayLastAdvanced) are id-namespaced and persist across runs (no TTL); drain them so
	// a dev Redis does not accumulate stale state and a leftover stamp does not make the next run's
	// first cron fire run a huge catch-up. The mean reversion job writes tradePricePercents:* +
	// tradePricePercentLastAdvanced and reads townCommerce:* (phase 2); buy.go writes tradeBought:*
	// (phase 3); the schedule's event cycle writes tradeEvents:* (phase 5); the town invest seam
	// writes townCommerce:* + townInvestAccum:* and the decay cron writes townCommerce:* +
	// townExpDecayLastAdvanced (town domain). realmd:jobLease:* are the scheduler's per-fire
	// double-run leases — TTL'd, but a lease left by a killed realmd (crash scenarios use
	// KillNow) would make the next run's first fires skip for up to the TTL, so drain them too.
	// auction:* 은 거래소 browse index (auction:products:{id} hash + auction:scores:{serverId}:...
	// zset, wauction/index.go) — TTL 없이 남으므로 함께 drain (MySQL rebuild 로 언제든 재구성됨).
	// 같은 프리픽스가 시세 day 버킷(auction:salePrices:{serverId}:..., wauction/saleprice.go —
	// TTL 있음)도 함께 drain 한다.
	patterns := []string{"live:lobbyd:*", "live:pushd:*", "live:pushd-notify:*", "tradePricePercents:*", "tradePricePercentLastAdvanced", "tradeTaxPermille:*", "townCommerce:*", "tradeBought:*", "tradeEvents:*", "townInvestAccum:*", "townExpDecayLastAdvanced", "realmd:jobLease:*", "auction:*"}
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
