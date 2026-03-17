package main

import (
	"bufio"
	"fs1/cms"
	"fs1/common/app"
	"fs1/common/websvc"
	"fs1/common/zapper"
	"fs1/pushd/emul/tengu"
	"fs1/pushd/gconf"
	"fs1/pushd/hub"
	"fs1/pushd/route"
	"net/http"
	"net/http/httptest"
	"os"
	"testing"
)

type fTestHttpClient struct {
}

var gWebSvcs []*websvc.FWebSvc

func TestMain(m *testing.M) {
	gconf.InitBeforeApp()

	app.Init(&app.FContext{
		Name:      "pushdtest",
		ShortName: "PT",
		RunEnv:    "development",
	})

	if err := gconf.InitAfterApp(); err != nil {
		zapper.Error("InitAfterApp failed", "Error", err)
		return
	}

	if err := cms.Init("", ""); err != nil {
		zapper.Fatal("Cannot initialize cms", "Error", err)
	}

	if !hub.Start() {
		zapper.Error("Cannot start Hub.")
		return
	}

	gWebSvcs = initSvcs()

	route.Init(gWebSvcs)

	tengu.Init(gconf.HeaderSessionIdKey)

	ret := m.Run()

	app.Cleanup()

	os.Exit(ret)
}

func newTestHttpClient() *fTestHttpClient {
	return &fTestHttpClient{}
}

func (this *fTestHttpClient) Do(svcName string, req *http.Request) (*http.Response, error) {
	rec := httptest.NewRecorder()

	for _, svc := range gWebSvcs {
		if svc.Name == svcName {
			svc.Engine().ServeHTTP(rec, req)
			break
		}
	}
	return rec.Result(), nil
}

func (this *fTestHttpClient) DoStream(svcName string, req *http.Request) *bufio.Reader {
	rec := httptest.NewRecorder()

	for _, svc := range gWebSvcs {
		if svc.Name == svcName {
			svc.Engine().ServeHTTP(rec, req)
			break
		}
	}

	reader := bufio.NewReader(rec.Body)

	return reader
}
