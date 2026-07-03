// Package wredis — service registry, Pub/Sub helpers, and connection wrapper
// for FS1's Redis-backed coordination layer. Used by gatewayd, lobbyd, pushd,
// and realmd.
//
// Walking-skeleton scope (Phase A0): minimal connect + Register/ListLive only.
// Phase A full will add Sentinel, nodeId slot lease, Lua eviction, Pub/Sub.
//
// Note on package location: this lives under common/ (shared infrastructure)
// rather than mirroring the dormant game-logic Redis code from the previous
// project (reference/old_japchae/go/lobbyd/wredis/). Putting infrastructure in common/ avoids cross-binary
// imports (gatewayd → lobbyd) and keeps domain concerns separate.
package wredis

import (
	"context"
	"fmt"
	"sync"

	"github.com/redis/go-redis/v9"
)

// FConfig is the runtime config for wredis. Walking-skeleton: single-mode
// Redis only. Phase A full will add Sentinel fields (MasterName, SentinelAddrs).
type FConfig struct {
	Addr     string // host:port, e.g. "localhost:6379"
	Password string
	DB       int

	// HeartbeatFailThreshold — consecutive heartbeat write failures 가 이 값에
	// 도달하면 Register 가 반환한 FRegistration.FailSignal 채널이 닫힘. 0 (zero
	// value) 은 disabled — 어떤 실패 수에도 signal close 안 함. lobbyd 가 graceful
	// self-shutdown 트리거용으로 사용 (3 권장); pushd/gatewayd 는 보통 0 유지.
	// 성공이 한 번이라도 들어오면 counter 0 으로 reset (3-strikes-in-a-row).
	HeartbeatFailThreshold int
}

var (
	gClient                 redis.UniversalClient
	gMu                     sync.RWMutex
	gHeartbeatFailThreshold int // Init 에서 cfg 로부터 캡처 — Register 가 사용.
)

// Init opens the Redis connection and verifies it via PING. Must be called
// once at process startup before any other wredis function.
func Init(cfg *FConfig) error {
	if cfg == nil || cfg.Addr == "" {
		return fmt.Errorf("wredis: config Addr is required")
	}

	client := redis.NewClient(&redis.Options{
		Addr:     cfg.Addr,
		Password: cfg.Password,
		DB:       cfg.DB,
	})

	ctx := context.Background()
	if err := client.Ping(ctx).Err(); err != nil {
		_ = client.Close()
		return fmt.Errorf("wredis: ping %s: %w", cfg.Addr, err)
	}

	gMu.Lock()
	gClient = client
	gHeartbeatFailThreshold = cfg.HeartbeatFailThreshold
	gMu.Unlock()

	// Caller logs success. Package stays free of zapper dependency so tests
	// can run without full app.Init (which initializes zapper.gIdGen).
	return nil
}

// Client returns the underlying Redis client. Returns nil if Init was not called.
// Other wredis functions use this internally; callers usually don't need it.
func Client() redis.UniversalClient {
	gMu.RLock()
	defer gMu.RUnlock()
	return gClient
}

// Close shuts down the Redis connection. Safe to call multiple times or before Init.
func Close() error {
	gMu.Lock()
	defer gMu.Unlock()
	if gClient == nil {
		return nil
	}
	err := gClient.Close()
	gClient = nil
	return err
}

// Ping verifies the Redis connection. Returns error if Init was not called or
// the underlying client cannot reach Redis. Caller (e.g. realmd `/readyz` deep
// health endpoint) decides how to surface the failure.
func Ping(ctx context.Context) error {
	gMu.RLock()
	client := gClient
	gMu.RUnlock()
	if client == nil {
		return fmt.Errorf("wredis: Init not called")
	}
	return client.Ping(ctx).Err()
}
