//go:build integration

package harness

import (
	"bytes"
	"encoding/json"
	"fmt"
	"io"
	"net/http"
)

// FetchServerURLFromGateway 는 gatewayd `/endpoint/status` POST 응답에서
// `e2c.FStatus.ServerUrl` (lobbyd URL) 을 추출.
//
// Platform / Version 선택:
//   - Platform="Bot" — `cms.ClientPlatformBot` 으로 mapping 되어 selector 의
//     `default` 분기 (Etc redirect) 로 떨어짐. iOS/AOS 처럼 store review/regional
//     분기에 안 걸리므로 Live URL 가는 경로 단순.
//   - Version="99.0.0" — 방어적으로 매우 큰 값. selector 의 review/required/
//     recommended 매핑은 stub `gm_version.json` 의 Etc.Review/Required/Recommended
//     에 의존하는데, 운영자가 그 값을 어떻게 편집하든 (예: review=99.x 로 set 해서
//     review build 흉내) 매칭 안 되도록 일부러 unreachable 값. 그러면
//     `IsUpdateNeededVersion` 가 false 반환 → Live 분기 유지.
//
// 반환값:
//   - 정상 시 `http://hostname:port` (gatewayd 가 prepend 한 형태)
//   - empty ServerUrl 응답 (registry 비어있음 / wredis 장애 fallback static URL
//     도 빈 값이면) 시 명시적 error
//   - HTTP non-200 또는 JSON parse 실패 시 명시적 error
func FetchServerURLFromGateway(hc *http.Client, statusURL string) (string, error) {
	reqBody, _ := json.Marshal(map[string]any{
		"Platform": "Bot",
		"Version":  "99.0.0",
	})
	resp, err := hc.Post(statusURL, "application/json", bytes.NewReader(reqBody))
	if err != nil {
		return "", err
	}
	defer resp.Body.Close()
	if resp.StatusCode != http.StatusOK {
		body, _ := io.ReadAll(resp.Body)
		return "", fmt.Errorf("status=%d body=%s", resp.StatusCode, string(body))
	}
	var payload struct {
		ServerUrl string `json:"ServerUrl"`
	}
	body, _ := io.ReadAll(resp.Body)
	if err := json.Unmarshal(body, &payload); err != nil {
		return "", fmt.Errorf("parse body %q: %w", string(body), err)
	}
	if payload.ServerUrl == "" {
		return "", fmt.Errorf("empty ServerUrl (registry not yet populated?): %s", string(body))
	}
	return payload.ServerUrl, nil
}
