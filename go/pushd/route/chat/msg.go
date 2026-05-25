package chat

import (
	"encoding/json"
	"errors"
	"fs1/cms"
	"fs1/common/zapper"
	"fs1/lobbyd/route/rtutil"
	"fs1/proto/c2p"
	"fs1/proto/p2c"
	"fs1/pushd/hub"
	"fs1/serr"
	"net/http"
	"unicode/utf8"

	"github.com/gin-gonic/gin"
)

// chatMsgLengthMargin — TextLimit (cms ChatCategory 데이터) 외에 허용하는 추가 여유분.
// 클라/서버 간 길이 산정 방식 차이 (UTF-8 byte 수 vs rune 수, 줄바꿈/공백 등) 를 흡수하기 위한 버퍼.
const chatMsgLengthMargin = 10

var gErrChannelIsReadOnly = errors.New("channel is read only.")

// FClientMsg — 클라가 packet.Msg 필드 안에 JSON 으로 한 번 더 감싸서 보내는 내부 페이로드.
// 향후 첨부 메타 (이모지 코드, mention 등) 를 같은 봉투에 추가하기 위한 구조.
type FClientMsg struct {
	Msg string `json:"msg"`
}

// handleMsg — 클라가 /chat/msg 로 채팅 메시지를 송신하면 호출된다.
//
// 흐름:
//  1. 패킷 파싱 (c2p.FMessage: ChanId + Msg)
//  2. 시스템 채널은 송신 금지 (읽기 전용)
//  3. 송신 채널이 user 의 Store.Channels 에 존재하는지 확인 (가입 안 한 채널 거부)
//  4. ChatCategoryRow.UseNotChat 검사 — 카테고리 자체가 채팅 금지인 채널 거부
//  5. packet.Msg (JSON encoded FClientMsg) 디코드 후 본문 추출
//  6. 본문 길이 검사 (rune 단위, TextLimit + chatMsgLengthMargin 초과 거부)
//  7. 차단어 필터 적용 (hub.ReplaceChatMsg)
//  8. hub.NewMessage 로 FMessage 구성 → /chat/msg 응답 후 BroadcastChatMsg
//
// FS1: 레거시 7번째 인자 ChatProfileImageNo 는 cms.FChatProfileImageNo 미정의로 제거.
// 복원 시 hub.NewMessage 시그니처 + s.ChatProfileImageNo() 가 같이 복원되어야 함.
func handleMsg(c *gin.Context) {
	packet := &c2p.FMessage{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	// 시스템 채널은 cms data 와 무관하게 무조건 읽기 전용 — 운영자만 발행 (BroadcastSystemMsg 경로).
	if hub.IsSystemChannel(packet.ChanId) {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, gErrChannelIsReadOnly)
		return
	}

	s := hub.Default(c)

	// 가입한 채널만 송신 허용. nil 이면 가입하지 않은 채널 — 거부.
	chatChan := s.Store.Channels[packet.ChanId]
	if chatChan == nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, gErrChannelIsReadOnly)
		return
	}
	// ChatCategoryRow 는 newChannel 에서 항상 설정됨 (nil 이면 채널 생성 자체가 실패).
	// 단 방어적으로 nil 체크 (proto 외 채널이 잘못 끼어들 가능성 차단).
	if chatChan.ChatCategoryRow == nil {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}
	// 시스템 채널 외에도 카테고리 자체가 채팅 금지로 설정된 채널 (UseNotChat=true) 은 거부.
	if chatChan.ChatCategoryRow.UseNotChat {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, gErrChannelIsReadOnly)
		return
	}

	clientMsg := FClientMsg{}
	if err := json.Unmarshal([]byte(packet.Msg), &clientMsg); err != nil {
		rtutil.JsonSerr(c, serr.CodeInvalidParam)
		return
	}

	haystack := clientMsg.Msg

	// 길이 검사. cms.ChatCategory[chatCategoryNo] lookup 대신 이미 채널에 attach 된
	// ChatCategoryRow 직접 사용 — 동일한 row pointer, 한 단계 lookup 제거.
	row := chatChan.ChatCategoryRow
	if utf8.RuneCountInString(haystack) > int(row.TextLimit)+chatMsgLengthMargin {
		rtutil.JsonSerr(c, serr.CodeChatMsgMaxLength)
		return
	}

	zapper.Info("chat msg", "user", s.UserName(), "msg", packet.Msg)
	// hub.ReplaceChatMsg 는 packet.Msg (FClientMsg JSON 포함) 전체에 차단어 필터를 적용.
	// 결과 문자열을 그대로 BroadcastChatMsg 의 payload 로 전달 — 클라 측에서 다시 JSON 디코드.
	msg := hub.ReplaceChatMsg(packet.Msg)

	// FS1: 레거시 NewChatMessage 의 7번째 인자 s.ChatProfileImageNo() 제거 (cms.FChatProfileImageNo 미정의).
	chatMsg := hub.NewChatMessage(
		cms.ChatEventTypeChatMsg,
		chatChan.ChatCategoryRow.ChatCategoryType,
		packet.ChanId,
		msg,
		s.UserId(),
		s.UserName(),
	)

	out := &p2c.FMsg{}
	c.JSON(http.StatusOK, out)

	// 응답 send 후 broadcast — 송신자 자신을 포함한 모든 채널 멤버에게 동일 메시지 전달.
	// BroadcastChatMsg 가 채널 종류 (Global / Dynamic) 에 따라 분기 (hub/hub.go 참조).
	hub.BroadcastChatMsg(chatMsg)
}
