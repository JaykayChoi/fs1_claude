package admin

import (
	"context"
	"encoding/json"
	"errors"
	"fs1/common/zapper"
	"net/http"
	"net/http/httptest"
	"os"
	"testing"
	"time"

	"github.com/gin-gonic/gin"
)

func TestMain(m *testing.M) {
	// /admin/allKick 가 zapper.Warn 호출 — globals 안 깨지게 noop init.
	zapper.InitForTest()
	gin.SetMode(gin.TestMode)
	os.Exit(m.Run())
}

// newEngine — deps=nil 인 경로 (test default). /readyz 가 ping 검사 skip.
func newEngine() *gin.Engine {
	engine := gin.New()
	Route(engine, nil)
	return engine
}

// newEngineWithDeps — /readyz 가 ping 의존을 실제로 호출하는 경로.
func newEngineWithDeps(deps *FDeps) *gin.Engine {
	engine := gin.New()
	Route(engine, deps)
	return engine
}

func TestHealthz_ReturnsOk(t *testing.T) {
	engine := newEngine()
	req := httptest.NewRequest(http.MethodGet, "/healthz", nil)
	w := httptest.NewRecorder()
	engine.ServeHTTP(w, req)

	if w.Code != http.StatusOK {
		t.Errorf("status=%d, want %d", w.Code, http.StatusOK)
	}
	var body map[string]any
	if err := json.Unmarshal(w.Body.Bytes(), &body); err != nil {
		t.Fatalf("body unmarshal: %v", err)
	}
	if ok, _ := body["ok"].(bool); !ok {
		t.Errorf("body.ok = %v, want true", body["ok"])
	}
	if svc, _ := body["service"].(string); svc != "realmd" {
		t.Errorf("body.service = %v, want realmd", body["service"])
	}
}

func TestAllKick_StubReturnsNotImplemented(t *testing.T) {
	// Phase H stub — 501. 실 구현 land 시 이 테스트가 fail 하면서 update 트리거.
	engine := newEngine()
	req := httptest.NewRequest(http.MethodPost, "/admin/allKick", nil)
	w := httptest.NewRecorder()
	engine.ServeHTTP(w, req)

	if w.Code != http.StatusNotImplemented {
		t.Errorf("status=%d, want %d (stub)", w.Code, http.StatusNotImplemented)
	}
	var body map[string]any
	if err := json.Unmarshal(w.Body.Bytes(), &body); err != nil {
		t.Fatalf("body unmarshal: %v", err)
	}
	if errStr, _ := body["error"].(string); errStr != "not implemented" {
		t.Errorf("body.error = %v, want 'not implemented'", body["error"])
	}
}

func TestHealthz_RejectsPost(t *testing.T) {
	// /healthz 는 GET 전용. gin 의 default 가 HandleMethodNotAllowed=false 라
	// POST 는 404 반환 (405 아님). 후속에서 router 가 명시적으로 405 옵션을
	// 켜면 이 assertion 도 405 로 변경.
	engine := newEngine()
	req := httptest.NewRequest(http.MethodPost, "/healthz", nil)
	w := httptest.NewRecorder()
	engine.ServeHTTP(w, req)

	if w.Code != http.StatusNotFound {
		t.Errorf("status=%d, want %d (gin HandleMethodNotAllowed=false)",
			w.Code, http.StatusNotFound)
	}
}

func TestReadyz_NoDeps_ReturnsOkSkipped(t *testing.T) {
	// deps=nil → 항상 200 + checks=skipped (test/local 환경 호환).
	engine := newEngine()
	req := httptest.NewRequest(http.MethodGet, "/readyz", nil)
	w := httptest.NewRecorder()
	engine.ServeHTTP(w, req)

	if w.Code != http.StatusOK {
		t.Errorf("status=%d, want %d", w.Code, http.StatusOK)
	}
	var body map[string]any
	_ = json.Unmarshal(w.Body.Bytes(), &body)
	if checks, _ := body["checks"].(string); checks != "skipped" {
		t.Errorf("body.checks = %v, want skipped", body["checks"])
	}
}

func TestReadyz_AllPingsOk_Returns200(t *testing.T) {
	engine := newEngineWithDeps(&FDeps{
		WredisPing: func(ctx context.Context) error { return nil },
		WdbPing:    func(ctx context.Context) error { return nil },
	})
	req := httptest.NewRequest(http.MethodGet, "/readyz", nil)
	w := httptest.NewRecorder()
	engine.ServeHTTP(w, req)

	if w.Code != http.StatusOK {
		t.Errorf("status=%d, want 200", w.Code)
	}
	var body map[string]any
	_ = json.Unmarshal(w.Body.Bytes(), &body)
	if body["wredis"] != "ok" || body["wdb"] != "ok" {
		t.Errorf("wredis=%v / wdb=%v, want both 'ok'", body["wredis"], body["wdb"])
	}
}

func TestReadyz_WredisFail_Returns503(t *testing.T) {
	engine := newEngineWithDeps(&FDeps{
		WredisPing: func(ctx context.Context) error { return errors.New("redis offline") },
		WdbPing:    func(ctx context.Context) error { return nil },
	})
	req := httptest.NewRequest(http.MethodGet, "/readyz", nil)
	w := httptest.NewRecorder()
	engine.ServeHTTP(w, req)

	if w.Code != http.StatusServiceUnavailable {
		t.Errorf("status=%d, want 503 (wredis ping fail → not ready)", w.Code)
	}
	var body map[string]any
	_ = json.Unmarshal(w.Body.Bytes(), &body)
	if ok, _ := body["ok"].(bool); ok {
		t.Errorf("body.ok = true, want false")
	}
}

func TestReadyz_WdbFail_Returns503(t *testing.T) {
	engine := newEngineWithDeps(&FDeps{
		WredisPing: func(ctx context.Context) error { return nil },
		WdbPing:    func(ctx context.Context) error { return errors.New("db unreachable") },
	})
	req := httptest.NewRequest(http.MethodGet, "/readyz", nil)
	w := httptest.NewRecorder()
	engine.ServeHTTP(w, req)

	if w.Code != http.StatusServiceUnavailable {
		t.Errorf("status=%d, want 503 (wdb ping fail → not ready)", w.Code)
	}
}

func TestReadyz_PingStallsPastTimeout_Returns503(t *testing.T) {
	// 500ms ctx timeout 안에서 WdbPing 이 ctx.Err() 로 빠져야 함. 만약 ctx 가
	// wiring 에서 빠지면 (회귀) WdbPing 이 무한 stall → readyz 가 응답 못 함.
	// 이 테스트가 핀: WdbPing 에 ctx.Done() 까지 block 시켜 정상적으로 deadline-
	// exceeded 에러로 빠지는지 확인.
	engine := newEngineWithDeps(&FDeps{
		WredisPing: func(ctx context.Context) error { return nil },
		WdbPing: func(ctx context.Context) error {
			<-ctx.Done()
			return ctx.Err()
		},
	})
	req := httptest.NewRequest(http.MethodGet, "/readyz", nil)
	w := httptest.NewRecorder()

	t0 := time.Now()
	engine.ServeHTTP(w, req)
	dur := time.Since(t0)

	if w.Code != http.StatusServiceUnavailable {
		t.Errorf("status=%d, want 503 (ping deadline exceeded)", w.Code)
	}
	// 500ms timeout + 약간 여유 — 만약 ctx 가 wiring 에서 누락되면 dur 가 timeout
	// 보다 훨씬 길어짐 (테스트 hang) 또는 immediate (ctx 무시) — 둘 다 잡힘.
	if dur < 400*time.Millisecond || dur > 1500*time.Millisecond {
		t.Errorf("dur=%v, want ~500ms (ctx timeout fires)", dur)
	}
}
