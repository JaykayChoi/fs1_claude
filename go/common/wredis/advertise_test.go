package wredis

import (
	"os"
	"strings"
	"testing"
)

// BindToAdvertise 동작 검증 — bind addr 의 다양한 형태에서 advertise addr 가
// 외부 도달 가능한 형태로 변환되는지.

func TestBindToAdvertise_HostPort_PassesThrough(t *testing.T) {
	cases := []string{
		"localhost:9001",
		"10.0.0.5:9022",
		"pushd-1.internal.example.com:9021",
		"127.0.0.1:9001",
	}
	for _, in := range cases {
		t.Run(in, func(t *testing.T) {
			got := BindToAdvertise(in)
			if got != in {
				t.Errorf("BindToAdvertise(%q) = %q, want pass-through %q", in, got, in)
			}
		})
	}
}

func TestBindToAdvertise_PortOnly_PrependsHostname(t *testing.T) {
	got := BindToAdvertise(":9001")
	if !strings.HasSuffix(got, ":9001") {
		t.Errorf("got %q, want suffix :9001", got)
	}
	if strings.HasPrefix(got, ":") {
		t.Errorf("got %q, want hostname prepended (not bare :9001)", got)
	}

	// hostname 비교 (정상 환경에서는 os.Hostname() 와 일치 / 실패 시 'localhost').
	host, err := os.Hostname()
	if err != nil || host == "" {
		if got != "localhost:9001" {
			t.Errorf("got %q, want localhost:9001 fallback", got)
		}
	} else {
		want := host + ":9001"
		if got != want {
			t.Errorf("got %q, want %q (os hostname + :9001)", got, want)
		}
	}
}

func TestBindToAdvertise_EmptyString_PassesThrough(t *testing.T) {
	// 빈 문자열은 ":port" 와 다름 — 그대로 통과.
	if got := BindToAdvertise(""); got != "" {
		t.Errorf("BindToAdvertise(\"\") = %q, want \"\"", got)
	}
}
