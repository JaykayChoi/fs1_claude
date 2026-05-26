package hub

import (
	"context"
	"fs1/cms"
	"fs1/pushd/gconf"
	"net/http"
	"net/http/httptest"
	"testing"
	"time"

	"github.com/gin-gonic/gin"
)

// newTestGinContext creates a gin.Context with a cancellable request context.
// cancel() simulates client disconnect (c.Done() fires).
func newTestGinContext(cancel context.CancelFunc) (*gin.Context, context.CancelFunc) {
	w := httptest.NewRecorder()
	ctx, cf := context.WithCancel(context.Background())
	if cancel != nil {
		cf = cancel
	}
	req, _ := http.NewRequestWithContext(ctx, "POST", "/fetch", nil)
	c, _ := gin.CreateTestContext(w)
	c.Request = req
	return c, cf
}

// TestGetMessages_ImmediateWakeup — push a message BEFORE GetMessages, verify
// it returns immediately without waiting for timeout.
func TestGetMessages_ImmediateWakeup(t *testing.T) {
	s := NewFPushSession(cms.FUserId(1), "test", 1, cms.GuildIdInvalid)
	s.OnConnected()

	// Long timeout — message is already buffered so it should return instantly.
	origInterval := gconf.ChatSvcConfig.FetchIntervalInSec
	gconf.ChatSvcConfig.FetchIntervalInSec = 30
	defer func() { gconf.ChatSvcConfig.FetchIntervalInSec = origInterval }()

	// Push a message before calling GetMessages.
	msg := NewChatMessage(cms.ChatEventTypeSystemMsg, cms.ChatCategoryTypeSystem, 0, "hello", cms.UserIdInvalid, "sys")
	s.PushMessageToBuffer(msg)

	c, _ := newTestGinContext(nil)

	start := time.Now()
	messages := s.GetMessages(c)
	elapsed := time.Since(start)

	if len(messages) != 1 {
		t.Fatalf("expected 1 message, got %d", len(messages))
	}
	if messages[0].Payload != "hello" {
		t.Fatalf("payload = %q, want %q", messages[0].Payload, "hello")
	}
	// Should return almost instantly (well under 1 second).
	if elapsed > 500*time.Millisecond {
		t.Fatalf("GetMessages took %v — expected immediate return", elapsed)
	}
}

// TestGetMessages_SignalWakeup — call GetMessages first, then push a message
// from another goroutine. Verify it wakes up immediately via the notify channel.
func TestGetMessages_SignalWakeup(t *testing.T) {
	s := NewFPushSession(cms.FUserId(2), "test", 2, cms.GuildIdInvalid)
	s.OnConnected()

	// Long timeout so the signal fires before timer.
	origInterval := gconf.ChatSvcConfig.FetchIntervalInSec
	gconf.ChatSvcConfig.FetchIntervalInSec = 30
	defer func() { gconf.ChatSvcConfig.FetchIntervalInSec = origInterval }()

	c, _ := newTestGinContext(nil)

	// Push a message after a short delay — GetMessages should be waiting.
	go func() {
		time.Sleep(50 * time.Millisecond)
		msg := NewGameMessage(cms.GameEventTypeNewMail, "NewMail:{}")
		s.PushMessageToBuffer(msg)
	}()

	start := time.Now()
	messages := s.GetMessages(c)
	elapsed := time.Since(start)

	if len(messages) != 1 {
		t.Fatalf("expected 1 message, got %d", len(messages))
	}
	if messages[0].Category != cms.PushdCategoryGame {
		t.Fatalf("category = %d, want %d (Game)", messages[0].Category, cms.PushdCategoryGame)
	}
	// Should wake up within ~100ms (50ms delay + margin), not full timeout.
	if elapsed > 1*time.Second {
		t.Fatalf("GetMessages took %v — signal wakeup failed", elapsed)
	}
}

// TestGetMessages_Timeout — no messages pushed, verify GetMessages returns
// FetchTimeout control event after the poll interval.
func TestGetMessages_Timeout(t *testing.T) {
	s := NewFPushSession(cms.FUserId(3), "test", 3, cms.GuildIdInvalid)
	s.OnConnected()

	c, _ := newTestGinContext(nil)

	// Use a very short fetch interval for the test. Temporarily override gconf.
	// GetMessages reads gconf.ChatSvcConfig.FetchIntervalInSec.
	origInterval := gconf.ChatSvcConfig.FetchIntervalInSec
	gconf.ChatSvcConfig.FetchIntervalInSec = 1 // 1 second timeout
	defer func() { gconf.ChatSvcConfig.FetchIntervalInSec = origInterval }()

	start := time.Now()
	messages := s.GetMessages(c)
	elapsed := time.Since(start)

	if len(messages) != 1 {
		t.Fatalf("expected 1 control message, got %d", len(messages))
	}
	if messages[0].Category != cms.PushdCategoryControl {
		t.Fatalf("category = %d, want %d (Control)", messages[0].Category, cms.PushdCategoryControl)
	}
	if messages[0].SubType != int8(cms.ControlEventTypeFetchTimeout) {
		t.Fatalf("subtype = %d, want %d (FetchTimeout)", messages[0].SubType, cms.ControlEventTypeFetchTimeout)
	}
	// Should take ~1 second (the configured interval).
	if elapsed < 800*time.Millisecond || elapsed > 3*time.Second {
		t.Fatalf("GetMessages took %v — expected ~1s timeout", elapsed)
	}
}

// TestGetMessages_ClientDisconnect — cancel the gin context mid-poll, verify
// GetMessages returns FetchCanceled immediately.
func TestGetMessages_ClientDisconnect(t *testing.T) {
	s := NewFPushSession(cms.FUserId(4), "test", 4, cms.GuildIdInvalid)
	s.OnConnected()

	c, cancel := newTestGinContext(nil)

	origInterval := gconf.ChatSvcConfig.FetchIntervalInSec
	gconf.ChatSvcConfig.FetchIntervalInSec = 30 // long timeout — cancel should fire first
	defer func() { gconf.ChatSvcConfig.FetchIntervalInSec = origInterval }()

	// Cancel the request context after a short delay.
	go func() {
		time.Sleep(50 * time.Millisecond)
		cancel()
	}()

	start := time.Now()
	messages := s.GetMessages(c)
	elapsed := time.Since(start)

	if len(messages) != 1 {
		t.Fatalf("expected 1 control message, got %d", len(messages))
	}
	if messages[0].Category != cms.PushdCategoryControl {
		t.Fatalf("category = %d, want %d (Control)", messages[0].Category, cms.PushdCategoryControl)
	}
	if messages[0].SubType != int8(cms.ControlEventTypeFetchCanceled) {
		t.Fatalf("subtype = %d, want %d (FetchCanceled)", messages[0].SubType, cms.ControlEventTypeFetchCanceled)
	}
	// Should return quickly after cancel (~50ms + margin), not the 30s timeout.
	if elapsed > 1*time.Second {
		t.Fatalf("GetMessages took %v — cancel should have fired within ~100ms", elapsed)
	}
}
