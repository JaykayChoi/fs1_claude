// Package wredis — service registry, Pub/Sub helpers, and connection wrapper
// for FS1's Redis-backed coordination layer. Used by gatewayd, lobbyd, pushd,
// and realmd.
//
// Walking-skeleton scope (Phase A0): minimal connect + Register/ListLive only.
// Phase A full will add Sentinel, nodeId slot lease, Lua eviction, Pub/Sub.
//
// Note on package location: this lives under common/ (shared infrastructure)
// rather than lobbyd/wredis/ (which holds dormant game-logic Redis code from
// the previous project). Putting infrastructure in common/ avoids cross-binary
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
}

var (
	gClient redis.UniversalClient
	gMu     sync.RWMutex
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
