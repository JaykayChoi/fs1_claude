package admin

import (
	"encoding/json"
	"fs1/common/zapper"
	"net/http"
	"net/http/httptest"
	"os"
	"testing"

	"github.com/gin-gonic/gin"
)

func TestMain(m *testing.M) {
	// /admin/allKick 가 zapper.Warn 호출 — globals 안 깨지게 noop init.
	zapper.InitForTest()
	gin.SetMode(gin.TestMode)
	os.Exit(m.Run())
}

func newEngine() *gin.Engine {
	engine := gin.New()
	Route(engine)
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
