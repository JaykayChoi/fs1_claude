package chat

import (
	"fs1/cms"
	"fs1/common/zapper"
	"fs1/lobbyd/route/rtutil"
	"fs1/proto/c2p"
	"fs1/proto/co"
	"fs1/proto/p2c"
	"fs1/pushd/hub"
	"fs1/serr"
	"net/http"

	"github.com/gin-gonic/gin"
)

// handleFetch — 클라 long-poll fetch 핸들러.
// hub.GetMessages 가 long-poll 대기 후 세션 버퍼를 drain → events 로 변환 → 응답.
//
// 카테고리별 라인 수 제한:
//  cms.GetAllowedLineCntPerChatCategory 가 EChatCategoryType 별 LoadChatAmount 를 반환.
//  한 응답에 카테고리당 그 수까지만 실어 보냄. 초과분은 drop (세션 buffer 가 이미 drain 됐으므로
//  영영 손실 — 이는 의도된 동작: 채팅 과부하 시 클라 처리 비용 보호).
func handleFetch(c *gin.Context) {
	packet := &c2p.FFetch{}
	if err := c.ShouldBindJSON(packet); err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeInvalidParam, err)
		return
	}

	s := hub.Default(c)

	zapper.Debug("fetch recv", "ReqTime", packet.ReqTime)

	messages := s.GetMessages(c)

	out := &p2c.FFetch{
		ReqTime: packet.ReqTime,
		Events:  make([]co.FPushdEvent, 0, len(messages)),
	}

	// 카테고리별 잔여 라인 수 (이 응답에 추가할 수 있는 메시지 개수). 0 이하면 그 카테고리 메시지 drop.
	// 배열 복사본을 받아 mutable 로 사용 — 호출자(handleFetch) 단위로 카운트 다운.
	lineCnt := cms.GetAllowedLineCntPerChatCategory()
	for _, msg := range messages {
		// FetchTimeout / FetchCanceled 같은 sentinel 이벤트는 ChatCategory 가 0(System) 이지만
		// hub.GetMessages 가 직접 만든 빈 FMessage 라 라인 카운트와 무관해야 한다.
		// 따라서 그 카테고리에 대해 0 한도가 떨어진 경우만 드롭 (sentinel 은 보통 System=0 인덱스 한도 안에 들어옴).
		if int(msg.ChatCategory) < len(lineCnt) && lineCnt[msg.ChatCategory] <= 0 {
			continue
		}
		event := co.FPushdEvent{
			Type: msg.EventType,
			Msg: co.FChatMsg{
				ChanId:   msg.ChanId,
				Payload:  msg.Payload,
				UserId:   msg.UserId,
				UserName: msg.UserName,
				// FS1: co.FChatMsg.ChatProfileImageNo + hub.FMessage.ChatProfileImageNo 둘 다 미정의.
				// ChatProfileImageNo: msg.ChatProfileImageNo,
			},
		}
		out.Events = append(out.Events, event)
		if int(msg.ChatCategory) < len(lineCnt) {
			lineCnt[msg.ChatCategory]--
		}
	}

	zapper.Debug("fetch return", "ReqTime", packet.ReqTime, "out", out)

	c.JSON(http.StatusOK, out)
}
