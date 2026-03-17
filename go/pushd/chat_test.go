package main

import (
	"fmt"
	"fs1/cms"
	"fs1/common/color"
	"fs1/pushd/emul"
	"fs1/pushd/emul/tengu"
	"fs1/pushd/emul/yokai"
	"fs1/pushd/gconf"
	"fs1/pushd/hub"
	"strings"
	"sync"
	"testing"
)

func TestChannelOps(t *testing.T) {
	yConfig := &emul.FConfig{
		SvcName:    gconf.NotiSvcConfig.Name,
		HttpClient: newTestHttpClient(),
	}
	y := yokai.New(yConfig)

	sessionId := uint64(100)
	y.RegisterUser("chatTester", sessionId, cms.FUserId(1))
	if y.GetLastErr() != nil {
		t.Fatalf(color.Red("RegisterUser failed: %v"), y.GetLastErr())
	}
	session := y.Store().GetSession(sessionId)
	if session == nil {
		t.Fatalf(color.Red("No session exists"))
	}

	chanName := "yokai"
	y.CreateChannel(chanName)
	if y.GetLastErr() != nil {
		t.Fatalf(color.Red("CreateChannel failed: %v"), y.GetLastErr())
	}

	tConfig := &emul.FConfig{
		SvcName:    gconf.ChatSvcConfig.Name,
		HttpClient: newTestHttpClient(),
	}
	tg := tengu.New(tConfig, session)

	tg.Status()
	if tg.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), tg.GetLastErr())
	}

	tg.Channels(true)
	if tg.GetLastErr() != nil {
		t.Fatalf(color.Red("Getting channels failed: %v"), tg.GetLastErr())
	}

	testChannel := tg.Store().GetChannelByName(chanName)
	if testChannel == nil {
		t.Fatalf(color.Red("%s channel must be exists"), chanName)
	}

	tg.Join(testChannel.ChanId)
	if tg.GetLastErr() != nil {
		t.Fatalf(color.Red("Joining channel failed: %v"), tg.GetLastErr())
	}

	tg.Leave(testChannel.ChanId)
	if tg.GetLastErr() != nil {
		t.Fatalf(color.Red("Leaving channel failed: %v"), tg.GetLastErr())
	}
}

func TestFetch(t *testing.T) {
	yConfig := &emul.FConfig{
		SvcName:    gconf.NotiSvcConfig.Name,
		HttpClient: newTestHttpClient(),
	}
	y := yokai.New(yConfig)

	sessionId := uint64(200)
	y.RegisterUser("chatTester2", sessionId, cms.FUserId(2))
	if y.GetLastErr() != nil {
		t.Fatalf(color.Red("RegisterUser failed: %v"), y.GetLastErr())
	}
	session := y.Store().GetSession(sessionId)
	if session == nil {
		t.Fatalf(color.Red("No session exists"))
	}

	chanName := "testChannel2"
	y.CreateChannel(chanName)
	if y.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), y.GetLastErr())
	}

	tConfig := &emul.FConfig{
		SvcName:    gconf.ChatSvcConfig.Name,
		HttpClient: newTestHttpClient(),
	}
	tg := tengu.New(tConfig, session)

	tg.Status()
	if tg.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), tg.GetLastErr())
	}

	tg.Channels(true)
	if tg.GetLastErr() != nil {
		t.Fatalf(color.Red("Getting channels failed: %v"), tg.GetLastErr())
	}
	testChannel := tg.Store().GetChannelByName(chanName)
	if testChannel == nil {
		t.Fatalf(color.Red("Cannot get channel by name: %s"), chanName)
	}
	tg.Join(testChannel.ChanId)
	if tg.GetLastErr() != nil {
		t.Fatalf(color.Red("Call status: %v"), tg.GetLastErr())
	}

	var wg sync.WaitGroup

	tg.Store().ClearMessages()

	totTestMsgCnt := 10

	for i := range totTestMsgCnt {
		wg.Add(1)
		go func(index int) {
			defer wg.Done()
			tg.Fetch(i)
		}(i)

		if i%2 == 0 {
			wg.Add(1)
			go func(id int) {
				defer wg.Done()
				tg.Msg(testChannel.ChanId, fmt.Sprintf("Parallel test by tengu: %d", id))
			}(i)
		}
	}

	wg.Wait()

	// 보낸 fetch 수와 받은 fetch 수가 같아야 한다.
	sentCnt := int(tg.Store().SendFetchCnt.Load())
	recvCnt := int(tg.Store().RecvFetchCnt.Load())
	if sentCnt != recvCnt {
		t.Fatalf(color.Red("fetch cnt mismatch: %d != %d"), sentCnt, recvCnt)
	}

	recvMsgCnt := len(tg.Store().GetRecvMessages())
	if recvMsgCnt != totTestMsgCnt/2 {
		t.Fatalf(color.Red("received msg count mismatch: %d != %d"), recvMsgCnt, totTestMsgCnt/2)
	}

	y.UnregisterUser(sessionId)
}

func TestChatFilter(t *testing.T) {
	hub.Start()

	for i := 0; i < hub.GetSizeOfForbiddenWords(hub.EFilterChat, hub.EMatchWhole); i++ {
		blockedWord := hub.GetForbiddenWords(hub.EFilterChat, hub.EMatchWhole, i)

		haystack := fmt.Sprintf("테스트: world filtering %s using aho-corasick.", blockedWord)
		msg := hub.ReplaceChatMsg(haystack)

		if strings.Contains(msg, blockedWord) {
			t.Fatalf("Wrong filtered msg: %s -> %s", haystack, msg)
		}
	}

	for i := 0; i < hub.GetSizeOfForbiddenWords(hub.EFilterChat, hub.EMatchPartial); i++ {
		blockedWord := hub.GetForbiddenWords(hub.EFilterChat, hub.EMatchPartial, i)

		haystack := fmt.Sprintf("테스트: world filtering %spostfix and %s using aho-corasick.", blockedWord, blockedWord)
		msg := hub.ReplaceChatMsg(haystack)

		if strings.Contains(msg, blockedWord) {
			t.Fatalf("Wrong filtered msg: %s -> %s", haystack, msg)
		}
	}
}

func TestNameFilter(t *testing.T) {
	hub.Start()

	for i := 0; i < hub.GetSizeOfForbiddenWords(hub.EFilterName, hub.EMatchWhole); i++ {
		blockedWord := hub.GetForbiddenWords(hub.EFilterName, hub.EMatchWhole, i)
		if !hub.ContainsForbiddenText(blockedWord) {
			t.Fatalf("Name filtering failed with %s", blockedWord)
		}
	}

	for i := 0; i < hub.GetSizeOfForbiddenWords(hub.EFilterName, hub.EMatchPartial); i++ {
		blockedWord := hub.GetForbiddenWords(hub.EFilterName, hub.EMatchPartial, i)
		if !hub.ContainsForbiddenText(blockedWord) {
			t.Fatalf("Name filtering failed with %s", blockedWord)
		}
	}
}
