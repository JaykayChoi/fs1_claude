package notifier

import (
	"bytes"
	"encoding/json"
	"fmt"
	"io"
	"fs1/lobbyd/gconf"
	"net/http"
)

var gCommonHeader map[string]string = map[string]string{
	"Content-Type": "application/json",
}

// https://pkg.go.dev/net/http#hdr-Clients_and_Transports
var gClient *http.Client

func Init() error {
	gClient = &http.Client{
		Timeout: gconf.PushdReqTimeout,
	}

	return nil
}

func request(path string, packet any, handler func([]byte) error) error {
	out, err := json.Marshal(packet)
	if err != nil {
		return err
	}

	req, err := http.NewRequest("POST", gconf.PushdBindAddr+path, bytes.NewBuffer(out))
	if err != nil {
		return err
	}

	for k, v := range gCommonHeader {
		req.Header.Set(k, v)
	}

	res, err := gClient.Do(req)
	if err != nil {
		return err
	}

	defer res.Body.Close()

	if res == nil {
		return fmt.Errorf("no response but no error")
	}

	if res.ContentLength == 0 {
		code := res.StatusCode
		if code == http.StatusOK {
			return nil
		}
		return fmt.Errorf("status %d, zero length", code)
	}

	if body, err := io.ReadAll(res.Body); err != nil {
		return err
	} else {
		return handler(body)
	}
}
