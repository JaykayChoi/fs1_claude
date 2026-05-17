//go:build integration

package harness

import (
	"context"
	"database/sql"
	"fmt"
	"time"

	_ "github.com/go-sql-driver/mysql"
	"github.com/redis/go-redis/v9"
)

// CheckPrereqs verifies that the external services the harness depends on are
// reachable. Fails fast with a clear error so test runtime isn't wasted on a
// hanging connect.
//
// 의도적으로 docker-compose 를 띄우는 책임은 가지지 않는다 — CI/dev 환경 모두
// 외부에서 띄우고 본 함수로 확인만 한다.
func CheckPrereqs() error {
	if err := pingRedis(); err != nil {
		return fmt.Errorf("redis prereq: %w (start tools/docker/docker-compose.yml?)", err)
	}
	if err := pingMySQL(); err != nil {
		return fmt.Errorf("mysql prereq: %w (start tools/docker/docker-compose.yml and run migrations?)", err)
	}
	return nil
}

func pingRedis() error {
	c := redis.NewClient(&redis.Options{
		Addr:        "localhost:6379",
		DialTimeout: 2 * time.Second,
	})
	defer c.Close()
	ctx, cancel := context.WithTimeout(context.Background(), 2*time.Second)
	defer cancel()
	return c.Ping(ctx).Err()
}

func pingMySQL() error {
	// 비밀번호는 tools/docker/docker-compose.yml 의 root credentials.
	// yml 의 `$$` 는 env var escape — actual password 는 `sq123$`. lobbyd
	// default.yml 의 datasource 와 일치.
	// integration 테스트는 local dev 환경 전제이므로 hardcode 허용.
	dsn := "root:sq123$@tcp(localhost:3306)/fs1_game?parseTime=true&loc=Local&clientFoundRows=true&timeout=2s"
	db, err := sql.Open("mysql", dsn)
	if err != nil {
		return err
	}
	defer db.Close()
	ctx, cancel := context.WithTimeout(context.Background(), 2*time.Second)
	defer cancel()
	return db.PingContext(ctx)
}
