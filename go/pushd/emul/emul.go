package emul

import (
	"bufio"
	"bytes"
	"compress/gzip"
	"encoding/json"
	"fmt"
	"io"
	"fs1/cms"
	"fs1/common/zapper"
	"fs1/proto/co"
	"fs1/serr"
	"net/http"
)

type IHttpClient interface {
	Do(svcName string, req *http.Request) (*http.Response, error)
	DoStream(svcName string, req *http.Request) *bufio.Reader
}

type FConfig struct {
	SvcName    string
	BaseUrl    string
	HttpClient IHttpClient
}

type FLastRes struct {
	Err        error
	StatusCode int
	PError     *co.FError
	Body       []byte
}

type FEmulSession struct {
	UserId   cms.FUserId
	UserName string
	SessonId uint64
}

type FEmulClient struct {
	// Http
	BaseUrl    string
	HttpClient IHttpClient
	SvcName    string
	Header     map[string]string
	// Output
	LastRes FLastRes
}

func (s *FEmulSession) Id() uint64 {
	return uint64(s.SessonId)
}

var CommonHeader map[string]string = map[string]string{
	"Content-Type":    "application/json",
	"Accept-Encoding": "gzip",
}

func (this *FEmulClient) ContinueOnNoError(nextFn func()) {
	if this.GetLastErr() == nil {
		nextFn()
	}
}

func (this *FEmulClient) GetLastErr() error {
	return this.LastRes.Err
}

func (this *FEmulClient) GetLastStatusCode() int {
	return this.LastRes.StatusCode
}

func (this *FEmulClient) GetLastSerr() serr.ECodeType {
	if this.LastRes.PError == nil {
		return serr.CodeNoError
	}

	return this.LastRes.PError.Info.Code
}

func (this *FEmulClient) Request(path string, packet any, handler func() error) {
	this.clearRes()

	out, err := json.Marshal(packet)
	if err != nil {
		this.setError(err)
		return
	}

	req, err := http.NewRequest("POST", this.BaseUrl+path, bytes.NewBuffer(out))
	if err != nil {
		this.setError(err)
		return
	}

	for k, v := range this.Header {
		req.Header.Set(k, v)
	}

	resp, err := this.HttpClient.Do(this.SvcName, req)
	procError(&this.LastRes, resp, err)

	if this.GetLastErr() != nil {
		return
	}

	if handler != nil {
		if err := handler(); err != nil {
			this.setError(fmt.Errorf("%s handler error: %w", path, err))
		}
	}
}

func (this *FEmulClient) RequestThreadSafe(path string, packet any, handler func([]byte) error) error {
	out, err := json.Marshal(packet)
	if err != nil {
		return err
	}

	req, err := http.NewRequest("POST", this.BaseUrl+path, bytes.NewBuffer(out))
	if err != nil {
		return err
	}

	for k, v := range this.Header {
		req.Header.Set(k, v)
	}

	lastRes := &FLastRes{}

	resp, err := this.HttpClient.Do(this.SvcName, req)
	procError(lastRes, resp, err)

	if lastRes.Err != nil {
		return lastRes.Err
	}

	return handler(lastRes.Body)
}

func (this *FEmulClient) clearRes() {
	this.LastRes.Err = nil
	this.LastRes.PError = nil
	this.LastRes.StatusCode = 0
	this.LastRes.Body = nil
}

func procError(lastRes *FLastRes, res *http.Response, err error) {
	if err != nil {
		lastRes.Err = err
		return
	}

	lastRes.StatusCode = res.StatusCode

	if res == nil {
		// Defensive guard: response is nil but the client returned no transport error.
		lastRes.Err = fmt.Errorf("no response but no error")
		return
	}

	if res.ContentLength == 0 {
		code := res.StatusCode
		if code == http.StatusOK {
			// empty success
			zapper.Warn("success, but zero length", "URL", res.Request.URL.String())
			return
		}
		if code == http.StatusBadRequest {
			// empty failure
			zapper.Warn("failed, but zero length", "URL", res.Request.URL.String())
			return
		}

		lastRes.Err = fmt.Errorf("status %d, zero length", code)
		return
	}

	var reader io.ReadCloser
	var body []byte

	if res.Header.Get("Content-Encoding") == "gzip" {
		reader, err = gzip.NewReader(res.Body)
		if err != nil {
			lastRes.Err = fmt.Errorf("cannot create gzip reader: %w", err)
		} else {
			res.Uncompressed = true
		}
	} else {
		reader = res.Body
		err = nil
	}

	if err == nil {
		defer reader.Close()
		body, err = io.ReadAll(reader)
		if err != nil {
			lastRes.Err = fmt.Errorf("cannot read body: %w", err)
			return
		}
		lastRes.Body = body
	}

	if res.StatusCode == http.StatusOK {
		return
	}

	pError := &co.FError{}
	if err = json.Unmarshal(lastRes.Body, pError); err != nil {
		lastRes.Err = fmt.Errorf("%d: cannot unmarshal error: %v body: %s", res.StatusCode, err, string(lastRes.Body))
		return
	}

	lastRes.PError = pError
	info := &pError.Info
	lastRes.Err = fmt.Errorf("%d: %v %v (dev:%v)", res.StatusCode, info.Code, info.Handle, info.Dev)
}

func (this *FEmulClient) setError(err error) {
	this.LastRes.Err = err
}
