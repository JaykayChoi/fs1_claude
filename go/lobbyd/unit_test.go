package main

// FS1: 이전 프로젝트의 테스트 코드. 주석 처리된 패키지 의존으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"context"
	"encoding/json"
	"fs1/cms"
	"fs1/common/timeop"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/subsys/gemini"
	"fs1/lobbyd/world/wticket"
	"fs1/lobbyd/wredis"
	"fs1/proto/co"
	"fs1/serr"
	"math"
	"testing"
	"time"

	"github.com/go-playground/validator/v10"
	"github.com/vmihailenco/msgpack/v5"
	"golang.org/x/crypto/bcrypt"
)

func TestBcrypt(t *testing.T) {
	password := "Cooler123$"
	bytes, err := bcrypt.GenerateFromPassword([]byte(password), bcrypt.DefaultCost)
	if err != nil {
		t.Fatal(err)
	}
	strs := string(bytes)
	if len(strs) != 60 {
		t.Fatalf("length of encrypted password is not 60, got %d", len(strs))
	}
	err = bcrypt.CompareHashAndPassword([]byte(strs), []byte(password))
	if err != nil {
		t.Fatalf("password mismatch: %v", err)
	}
}

func TestMsgpack(t *testing.T) {
	// id test
	regServerSrc := &co.FRegServer{
		ServerId:   1,
		ClusterId:  2,
		ServerFlag: 3,
	}
	b, err := msgpack.Marshal(regServerSrc)
	if err != nil {
		t.Fatalf("%v", err)
	}

	var regServerDst co.FRegServer
	if err = msgpack.Unmarshal(b, &regServerDst); err != nil {
		t.Fatalf("%v", err)
	}

	if *regServerSrc != regServerDst {
		t.Fatalf("mismatch")
	}

	type FSocial struct {
		RegServer msgpack.RawMessage
	}

	// enum test
	cpContentSrc := &co.FCpContent{
		ContentType: cms.CpContentAdv,
	}
	var cpContentDst co.FCpContent
	b3, err := msgpack.Marshal(cpContentSrc)
	if err != nil {
		t.Fatalf("%v", err)
	}
	if err = msgpack.Unmarshal(b3, &cpContentDst); err != nil {
		t.Fatalf("%v", err)
	}
	if *cpContentSrc != cpContentDst {
		t.Fatalf("mismatch")
	}

	// max value test
	type FMaxValue struct {
		MaxI int64
		MaxU uint64
		MaxF float64
	}
	maxValueSrc := &FMaxValue{
		MaxI: math.MaxInt64,
		MaxU: math.MaxUint64,
		MaxF: math.MaxFloat64,
	}
	var maxValueDst FMaxValue
	b4, err := msgpack.Marshal(maxValueSrc)
	if err != nil {
		t.Fatalf("%v", err)
	}
	if err = msgpack.Unmarshal(b4, &maxValueDst); err != nil {
		t.Fatalf("%v", err)
	}
	if *maxValueSrc != maxValueDst {
		t.Fatalf("mismatch")
	}
}

func TestJson(t *testing.T) {
	validate := validator.New(validator.WithRequiredStructEnabled())

	// empty struct test
	{
		b, err := json.Marshal(&struct{}{})
		if err != nil {
			t.Fatalf("%v", err)
		}
		bs := string(b)
		if bs != "{}" {
			t.Fatalf("expected {}, got %s", bs)
		}
	}

	// id test
	regServerSrc := &co.FRegServer{
		ServerId:   1,
		ClusterId:  2,
		ServerFlag: 3,
	}
	b, err := json.Marshal(regServerSrc)
	if err != nil {
		t.Fatalf("%v", err)
	}

	var regServerDst co.FRegServer
	if err = json.Unmarshal(b, &regServerDst); err != nil {
		t.Fatalf("%v", err)
	}

	if *regServerSrc != regServerDst {
		t.Fatalf("mismatch")
	}

	type FSocial struct {
		RegServer json.RawMessage
	}

	if err := wredis.HSet("test_json", "raw", b); err != nil {
		t.Fatalf("%v", err)
	}

	defer func() {
		wredis.Del("test_json")
	}()

	if rawStr, err := wredis.HGet("test_json", "raw"); err != nil {
		t.Fatalf("%v", err)
	} else {
		var regServerDst2 co.FRegServer
		if err = json.Unmarshal([]byte(rawStr), &regServerDst2); err != nil {
			t.Fatalf("%v", err)
		}
		if *regServerSrc != regServerDst2 {
			t.Fatalf("mismatch")
		}
	}

	// enum test
	cpContentSrc := &co.FCpContent{
		ContentType: cms.CpContentAdv,
	}
	var cpContentDst co.FCpContent
	b3, err := json.Marshal(cpContentSrc)
	if err != nil {
		t.Fatalf("%v", err)
	}
	if err = json.Unmarshal(b3, &cpContentDst); err != nil {
		t.Fatalf("%v", err)
	}
	if *cpContentSrc != cpContentDst {
		t.Fatalf("mismatch")
	}

	// max value test
	type FMaxValue struct {
		MaxI int64
		MaxU uint64
		MaxF float64
	}
	maxValueSrc := &FMaxValue{
		MaxI: math.MaxInt64,
		MaxU: math.MaxUint64,
		MaxF: math.MaxFloat64,
	}
	var maxValueDst FMaxValue
	b4, err := json.Marshal(maxValueSrc)
	if err != nil {
		t.Fatalf("%v", err)
	}
	if err = json.Unmarshal(b4, &maxValueDst); err != nil {
		t.Fatalf("%v", err)
	}
	if *maxValueSrc != maxValueDst {
		t.Fatalf("mismatch")
	}

	type FEmptyInt struct {
		V int `validate:"gte=1"`
	}

	var emptyInt FEmptyInt
	b5, err := json.Marshal(&emptyInt)
	if err != nil {
		t.Fatalf("%v", err)
	}
	if err = json.Unmarshal(b5, &emptyInt); err != nil {
		t.Fatalf("%v", err)
	}

	if err = validate.Struct(&emptyInt); err == nil {
		t.Fatalf("should fail")
	}
	t.Logf("validate error: %v", err)

	emptyInt.V = 1
	b6, err := json.Marshal(&emptyInt)
	if err != nil {
		t.Fatalf("%v", err)
	}
	if err = json.Unmarshal(b6, &emptyInt); err != nil {
		t.Fatalf("%v", err)
	}
	if err = validate.Struct(&emptyInt); err != nil {
		t.Fatalf("%v", err)
	}
}

func TestRedis(t *testing.T) {
	defer func() {
		wredis.Del("test_ranking")
		wredis.Del("test_hash")
	}()

	if err := wredis.ZAdd("test_ranking", cms.FUserId(1), 100); err != nil {
		t.Fatalf("%v", err)
	}
	if err := wredis.HSet("test_hash", "field1", "str", "field2", int64(math.MaxInt64)); err != nil {
		t.Fatalf("%v", err)
	}

	if vals, err := wredis.HMGet("test_hash", "field1", "field2"); err != nil {
		t.Fatalf("%v", err)
	} else {
		if vals[0] != "str" || vals[1] != "9223372036854775807" {
			t.Fatalf("mismatch")
		}
	}

	_, err := wredis.ZRevRankWithScore("test_ranking", cms.FUserId(2))
	if err == nil {
		t.Fatalf("should fail")
	}
	t.Logf("revrank withscore: %v", err)

	pipe := wredis.Pipeline()
	pipe.ZRevRankWithScore(context.Background(), "test_ranking", "3")
	pipe.HMGet(context.Background(), "test_hash", "field1", "field2")
	if _, err := pipe.Exec(context.Background()); err == nil {
		t.Fatalf("should fail")
	}
	t.Logf("revrank withscore in pipeline: %v", err)
}

// go test . -v -run ^TestContentTicketItemRegen$ -long
func TestContentTicketItemRegen(t *testing.T) {
	if !gLongTesting {
		t.Skip("long testing skipped")
	}

	var ticketRow *cms.FContentTicketRow
	for _, row := range cms.ContentTicketArr {
		if row.ContentTicketType == cms.ContentTicketTypeItemRegen {
			ticketRow = row
			break
		}
	}

	const testDurationSec = 3
	testDuration := testDurationSec * time.Second

	oldDurationTime := ticketRow.DurationTime
	oldWaitTime := ticketRow.WaitTime
	oldMaxTicketAmount := ticketRow.MaxTicketAmount
	ticketRow.DurationTime = testDurationSec // 3초
	ticketRow.WaitTime = 0
	ticketRow.MaxTicketAmount = 2
	defer func() {
		ticketRow.DurationTime = oldDurationTime
		ticketRow.WaitTime = oldWaitTime
		ticketRow.MaxTicketAmount = oldMaxTicketAmount
	}()

	item := &genv.FStackItem{
		Id:     1,
		Row:    ticketRow.TicketItemNoRow,
		Amount: int(ticketRow.MaxTicketAmount),
	}

	ticket := &genv.FItemTicket{
		FCoreTicket: genv.FCoreTicket{
			Row:       ticketRow,
			ResetTime: timeop.UnixSecNow(),
		},
		Item: item,
	}

	itemDiff := genv.NewItemDiff()

	var cstat cms.FContentStat

	if wticket.PrepareResetItem(ticket, nil, nil, &cstat, itemDiff) != nil {
		t.Fatalf("prepare reset item should return nil")
	}

	for {
		db, code := wticket.PrepareConsumeItem(ticket, nil, nil, &cstat, itemDiff)
		if code != serr.CodeNoError {
			t.Fatalf("prepare consume item should return no error")
		}
		item.Amount--
		wticket.ApplyConsumeItem(ticket, db)
		if item.Amount == 0 {
			break
		}
	}

	time.Sleep(testDuration)
	itemDiff = genv.NewItemDiff()
	db, code := wticket.PrepareConsumeItem(ticket, nil, nil, &cstat, itemDiff)
	if code != serr.CodeNoError {
		t.Fatalf("prepare consume item should return no error")
	}
	// plus minus 0
	if len(itemDiff.Actions) != 0 {
		t.Fatalf("item diff should be empty")
	}
	wticket.ApplyConsumeItem(ticket, db)

	time.Sleep(testDuration / 2)
	_, code = wticket.PrepareConsumeItem(ticket, nil, nil, &cstat, itemDiff)
	if code != serr.CodeInsufficientTicket {
		t.Fatalf("prepare consume item should return CodeInsufficientTicket: %v", code)
	}

	time.Sleep(testDuration/2 + 1)
	db, code = wticket.PrepareConsumeItem(ticket, nil, nil, &cstat, itemDiff)
	if code != serr.CodeNoError {
		t.Fatalf("prepare consume item should return no error: %v", code)
	}
	// plus minus 0
	wticket.ApplyConsumeItem(ticket, db)

	item.Amount = 1
	time.Sleep(testDuration / 2)
	db, code = wticket.PrepareConsumeItem(ticket, nil, nil, &cstat, itemDiff)
	if code != serr.CodeNoError {
		t.Fatalf("prepare consume item should return CodeInsufficientTicket: %v", code)
	}

	item.Amount-- // 0
	wticket.ApplyConsumeItem(ticket, db)

	time.Sleep(testDuration/2 + 1)
	db, code = wticket.PrepareConsumeItem(ticket, nil, nil, &cstat, itemDiff)
	if code != serr.CodeNoError {
		t.Fatalf("prepare consume item should return CodeInsufficientTicket: %v", code)
	}

	wticket.ApplyConsumeItem(ticket, db)
}

// go test . -v -run ^TestGeminiApi -long
func TestGeminiApi(t *testing.T) {
	if !gLongTesting {
		t.Skip("long testing skipped")
	}

	testCases := []struct {
		name       string
		sourceMsg  string
		targetLang string
		wantErr    bool
	}{
		{
			name:       "Korean to English",
			sourceMsg:  "개새끼들아! 와 드디어 득템! 너무 좋다!",
			targetLang: "en",
			wantErr:    false,
		},
		{
			name:       "Korean to Japanese",
			sourceMsg:  "안녕하세요! 같이 게임하실래요?",
			targetLang: "ja",
			wantErr:    false,
		},
		{
			name:       "Korean to Spanish",
			sourceMsg:  "레벨업 축하해!",
			targetLang: "es",
			wantErr:    false,
		},
		{
			name:       "English to Chinese Simplified",
			sourceMsg:  "Great job! We won the battle!",
			targetLang: "zh-hans",
			wantErr:    false,
		},
		{
			name:       "English to Chinese Traditional",
			sourceMsg:  "Great job! We won the battle!",
			targetLang: "zh-hant",
			wantErr:    false,
		},
	}

	for _, tc := range testCases {
		t.Run(tc.name, func(t *testing.T) {
			t.Logf("%v Source: %s", nowString(), tc.sourceMsg)

			targetMsg, err := gemini.TranslateChatByApi(tc.sourceMsg, tc.targetLang)

			if tc.wantErr {
				if err == nil {
					t.Errorf("Expected error but got none")
				}
				return
			}

			if err != nil {
				t.Fatalf("TranslateChatMessage error: %v", err)
			}

			if targetMsg == "" {
				t.Errorf("Translated message is empty")
			}

			t.Logf("%v Target (%s): %s", nowString(), tc.targetLang, targetMsg)
		})
	}
}

// go test . -v -run ^TestChatTranslationDirect$ -long
func TestChatTranslationDirect(t *testing.T) {
	if !gLongTesting {
		t.Skip("long testing skipped")
	}

	testCases := []struct {
		name       string
		sourceMsg  string
		targetLang cms.EClientLanguage
		wantErr    bool
	}{
		{
			name:       "Korean to English",
			sourceMsg:  "와 시발, 드디어 득템! 너무 좋다!",
			targetLang: cms.ClientLanguageEn,
			wantErr:    false,
		},
		{
			name:       "Korean to Japanese",
			sourceMsg:  "안녕하세요! 같이 게임하실래요?",
			targetLang: cms.ClientLanguageJa,
			wantErr:    false,
		},
	}

	for _, tc := range testCases {
		tc := tc // capture range variable
		t.Run(tc.name, func(t *testing.T) {
			t.Parallel()
			t.Logf("%v Source: %s", nowString(), tc.sourceMsg)

			targetMsg, err := gemini.TranslateChat(tc.sourceMsg, tc.targetLang)

			if tc.wantErr {
				if err == nil {
					t.Errorf("Expected error but got none")
				}
				return
			}

			if err != nil {
				t.Fatalf("TranslateChatMessage error: %v", err)
			}

			if targetMsg == "" {
				t.Errorf("Translated message is empty")
			}

			t.Logf("%v Target (%v): %s", nowString(), tc.targetLang, targetMsg)
		})
	}
}
*/
