package webreq

import (
	"bytes"
	"errors"
	"fmt"
	"io"
	"net/http"
	"os/exec"
	"runtime"
	"strings"
	"time"
)

// gReqClient bounds every Req call with a total request timeout so a hung peer
// can never block a caller indefinitely (the zero-value default client has no
// timeout at all).
const reqMaxBodyBytes int64 = 10 << 20 // 10 MiB

var gReqClient = &http.Client{Timeout: 30 * time.Second}

func Req(method string, url string, body []byte, headers map[string]string) ([]byte, error) {
	// NewReader (not NewBuffer) for a read-only request body — it also lets
	// net/http populate req.GetBody so the body can be replayed on a redirect /
	// HTTP-2 retry.
	req, err := http.NewRequest(method, url, bytes.NewReader(body))
	if err != nil {
		return nil, err
	}

	// Set (not Add): the caller-supplied value is the final value for each header.
	for k, v := range headers {
		req.Header.Set(k, v)
	}

	resp, err := gReqClient.Do(req)
	if err != nil {
		return nil, err
	}
	defer resp.Body.Close()

	// Read at most reqMaxBodyBytes+1 so an oversize body is DETECTED, not silently
	// truncated and returned as if complete. The +1 is what distinguishes "exactly
	// at the cap" from "over the cap".
	body, err = io.ReadAll(io.LimitReader(resp.Body, reqMaxBodyBytes+1))
	if err != nil {
		return nil, err
	}
	if int64(len(body)) > reqMaxBodyBytes {
		return nil, errors.New("http response body too large")
	}

	// Accept any 2xx as success (201/204/etc. are valid for non-GET calls).
	// Surface the actual status code so a non-2xx is diagnosable.
	if resp.StatusCode < 200 || resp.StatusCode >= 300 {
		return nil, fmt.Errorf("http status code is not 2xx: %d", resp.StatusCode)
	}

	return body, nil
}

// openBrowser opens the specified URL in the default browser of the user.
func OpenBrowser(url string) error {
	var cmd string
	var args []string

	switch runtime.GOOS {
	case "windows":
		cmd = "rundll32"
		args = []string{"url.dll,FileProtocolHandler", url}
	case "darwin":
		cmd = "open"
		args = []string{url}
	default:
		if isWSL() {
			cmd = "cmd.exe"
			args = []string{"/c", "start", url}
		} else {
			cmd = "xdg-open"
			args = []string{url}
		}
	}

	return exec.Command(cmd, args...).Start()
}

// isWSL checks if the Go program is running inside Windows Subsystem for Linux
func isWSL() bool {
	releaseData, err := exec.Command("uname", "-r").Output()
	if err != nil {
		return false
	}
	return strings.Contains(strings.ToLower(string(releaseData)), "microsoft")
}
