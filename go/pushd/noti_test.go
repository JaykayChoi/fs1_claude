package main

import (
	"fs1/cms"
	"fs1/pushd/emul"
	"fs1/pushd/emul/yokai"
	"fs1/pushd/gconf"
	"testing"
)

func TestNoti(t *testing.T) {
	config := &emul.FConfig{
		SvcName:    gconf.NotiSvcConfig.Name,
		HttpClient: newTestHttpClient(),
	}
	y := yokai.New(config)

	sessionId := uint64(100)
	y.UnregisterUser(sessionId)

	y.RegisterUser("NotiTester", sessionId, cms.FUserId(1))
	if y.GetLastErr() != nil {
		t.Fatalf("RegisterUser failed: %v", y.GetLastErr())
	}

	chanName := "testChannel"
	y.CreateChannel(chanName)
	if y.GetLastErr() != nil {
		t.Fatalf("RegisterUser failed: %v", y.GetLastErr())
	}

	c := y.Store().GetChannelByName(chanName)
	y.DeleteChannel(c.ChanId)
	if y.GetLastErr() != nil {
		t.Fatalf("RegisterUser failed: %v", y.GetLastErr())
	}

	if ret := y.Store().GetChannelByName(chanName); ret != nil {
		t.Fatalf("There should be no channel of %s", chanName)
	}

	s := y.Store().GetSession(sessionId)
	if s == nil {
		t.Fatalf("Cannot find corresponding session for sessonId(%d)", sessionId)
	}
	y.UnregisterUser(s.Id())
	if y.GetLastErr() != nil {
		t.Fatalf("RegisterUser failed: %v", y.GetLastErr())
	}
}
