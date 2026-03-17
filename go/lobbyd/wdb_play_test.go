package main

import (
	"fs1/cms"
	"fs1/common/dbe"
	"fs1/common/random"
	"fs1/lobbyd/wdb"
	"strings"
	"testing"
)

func TestNickname(t *testing.T) {
	accountId, userId, err := createTestAccount()
	if err != nil {
		t.Fatalf("cannot create test account: %v", err)
		return
	}

	accountId2, userId2, err := createTestAccount()
	if err != nil {
		t.Fatalf("cannot create test account: %v", err)
		return
	}

	if !gKeepTestDb {
		defer removeTestAccount(accountId, userId)
		defer removeTestAccount(accountId2, userId2)
	}

	nickname := random.Alphabet(12)

	err = wdb.RegisterNickname(userId, nickname, cms.DefaultChatProfileImageRow.No)
	if err != nil {
		t.Fatalf("upsert nickname unexpected: %v", err)
		return
	}

	ret, err := wdb.GetProfile(userId)
	if err != nil {
		t.Fatalf("get nickname unexpected: %v", err)
		return
	}

	if strings.Compare(ret.Name, nickname) != 0 {
		t.Fatalf("nickname mismatched: %v != %v", ret, nickname)
		return
	}

	err = wdb.RegisterNickname(userId2, nickname, cms.DefaultChatProfileImageRow.No)
	if err == nil {
		t.Fatalf("nickname can be duplicate")
	} else if !dbe.IsUniqueViolationMySQL(err) {
		t.Fatalf("should be nickname unique error")
	}

	err = wdb.RegisterNickname(userId2, strings.ToUpper(nickname), cms.DefaultChatProfileImageRow.No)
	if err == nil {
		t.Fatalf("nickname can be duplicate")
	} else if !dbe.IsUniqueViolationMySQL(err) {
		t.Fatalf("should be nickname unique error")
	}
}
