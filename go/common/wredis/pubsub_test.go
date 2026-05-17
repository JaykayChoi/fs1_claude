package wredis

import (
	"context"
	"testing"
	"time"
)

// pubsub.go 의 channel-name 빌더 + Publish/Subscribe wrapper 동작 단위 테스트.
//
// miniredis 는 Pub/Sub 을 지원하지만 timing-sensitive 라 Receive 에 timeout 적용.
// Subscribe 의 confirmation drain (pubsub.go:81-84) 가 정상 동작하는지도 검증.

func TestChannelNameBuilders(t *testing.T) {
	cases := []struct {
		got, want string
	}{
		{ChannelLobbydKick, "lobbyd:kick"},
		{ChannelKickConfirmed(42), "kick:confirmed:42"},
		{ChannelNotifyUser(1234), "notify:user:1234"},
		{ChannelChatGuild(99), "chat:guild:99"},
		{ChannelChatGlobalServer(7), "chat:global:server:7"},
		{ChannelSystem(7), "system:server:7"},
	}
	for _, tc := range cases {
		if tc.got != tc.want {
			t.Errorf("got %q, want %q", tc.got, tc.want)
		}
	}
}

func TestPublish_NotInit(t *testing.T) {
	Close()
	if err := Publish("x", "y"); err == nil {
		t.Error("Publish before Init should error")
	}
}

func TestSubscribe_NotInit(t *testing.T) {
	Close()
	if _, err := Subscribe("x"); err == nil {
		t.Error("Subscribe before Init should error")
	}
}

func TestPublishCount_ZeroWhenNoSubscribers(t *testing.T) {
	setupRegistryTest(t) // reuses Init helper

	n, err := PublishCount("orphan:channel", "hi")
	if err != nil {
		t.Fatalf("PublishCount: %v", err)
	}
	if n != 0 {
		t.Errorf("PublishCount=%d, want 0 (no subscriber)", n)
	}
}

func TestPubSub_RoundTrip(t *testing.T) {
	setupRegistryTest(t)

	ps, err := Subscribe("test:channel")
	if err != nil {
		t.Fatalf("Subscribe: %v", err)
	}
	defer ps.Close()

	// miniredis Pub/Sub: Subscribe 는 동기 처리되지만 Publish 가 listener 에 도달
	// 하기까지 약간의 yield 필요. 충분히 짧은 timeout 으로 가드.
	if _, err := PublishCount("test:channel", `{"msg":"hello"}`); err != nil {
		t.Fatalf("PublishCount: %v", err)
	}

	ctx, cancel := context.WithTimeout(context.Background(), 2*time.Second)
	defer cancel()

	msg, err := ps.ReceiveMessage(ctx)
	if err != nil {
		t.Fatalf("ReceiveMessage: %v", err)
	}
	if msg.Channel != "test:channel" {
		t.Errorf("Channel=%q, want test:channel", msg.Channel)
	}
	if msg.Payload != `{"msg":"hello"}` {
		t.Errorf("Payload=%q", msg.Payload)
	}
}

func TestPubSub_MultipleChannels(t *testing.T) {
	setupRegistryTest(t)

	ps, err := Subscribe("ch:a", "ch:b")
	if err != nil {
		t.Fatalf("Subscribe: %v", err)
	}
	defer ps.Close()

	// 두 채널 모두에 publish — receive 가 두 메시지 모두 받아야 함.
	if err := Publish("ch:a", "from-a"); err != nil {
		t.Fatalf("Publish ch:a: %v", err)
	}
	if err := Publish("ch:b", "from-b"); err != nil {
		t.Fatalf("Publish ch:b: %v", err)
	}

	ctx, cancel := context.WithTimeout(context.Background(), 2*time.Second)
	defer cancel()

	gotA, gotB := false, false
	for range 2 {
		msg, err := ps.ReceiveMessage(ctx)
		if err != nil {
			t.Fatalf("ReceiveMessage: %v", err)
		}
		switch msg.Channel {
		case "ch:a":
			gotA = true
			if msg.Payload != "from-a" {
				t.Errorf("ch:a payload = %q", msg.Payload)
			}
		case "ch:b":
			gotB = true
			if msg.Payload != "from-b" {
				t.Errorf("ch:b payload = %q", msg.Payload)
			}
		default:
			t.Errorf("unexpected channel: %s", msg.Channel)
		}
	}
	if !gotA {
		t.Error("missing message from ch:a")
	}
	if !gotB {
		t.Error("missing message from ch:b")
	}
}
