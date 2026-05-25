package hub

import (
	"fs1/cms"
)

type FMessage struct {
	Category     cms.EPushdCategory
	SubType      int8
	ChatCategory cms.EChatCategoryType
	ChanId       cms.FChannelId
	Payload      string
	UserId       cms.FUserId
	UserName     string
	// FS1: cms.FChatProfileImageNo 미정의. 복원 시 주석 해제.
	// ChatProfileImageNo cms.FChatProfileImageNo
}

// FChatMsgQueue 구조체 정의 (링 버퍼)
type FChatMsgQueue struct {
	items   []*FMessage // 큐에 저장되는 메시지들
	maxSize int         // 큐의 최대 크기
	head    int         // 큐의 시작 인덱스
	tail    int         // 큐의 끝 인덱스
	count   int         // 큐에 현재 저장된 항목의 수
}

// 큐를 생성하는 함수
func NewChatMsgQueue(maxSize int) *FChatMsgQueue {
	return &FChatMsgQueue{
		items:   make([]*FMessage, maxSize),
		maxSize: maxSize,
	}
}

// 큐에 요소를 추가하는 함수 (링 버퍼 방식)
func (this *FChatMsgQueue) Enqueue(item *FMessage) {
	// 큐가 꽉 찼으면 첫 번째 메시지 덮어쓰기
	if this.count == this.maxSize {
		// head를 이동하여 가장 오래된 메시지 덮어쓰기
		this.head = (this.head + 1) % this.maxSize
	} else {
		// 큐가 가득 차지 않았으면 count 증가
		this.count++
	}

	// 메시지 추가
	this.items[this.tail] = item

	// tail 인덱스 업데이트 (큐의 끝으로 이동)
	this.tail = (this.tail + 1) % this.maxSize
}

// 큐에서 요소를 제거하고 반환하는 함수 (FIFO)
func (this *FChatMsgQueue) Dequeue() *FMessage {
	if this.count == 0 {
		return nil
	}

	// 가장 오래된 메시지 반환
	item := this.items[this.head]

	// head 인덱스 업데이트 (큐의 시작으로 이동)
	this.head = (this.head + 1) % this.maxSize

	// 큐의 크기 감소
	this.count--

	return item
}

// 큐에서 첫 번째 요소를 반환 (peek) - 제거하지 않음
func (this *FChatMsgQueue) Peek() *FMessage {
	if this.count == 0 {
		return nil
	}
	return this.items[this.head]
}

// 큐가 비어있는지 확인
func (this *FChatMsgQueue) IsEmpty() bool {
	return this.count == 0
}

// 큐의 길이 반환
func (this *FChatMsgQueue) Size() int {
	return this.count
}

// 큐가 가득 찼는지 확인
func (this *FChatMsgQueue) IsFull() bool {
	return this.count == this.maxSize
}

// 큐의 각 항목을 순회하면서 콜백을 실행하는 함수
func (this FChatMsgQueue) Each(cb func(*FMessage)) {
	for i := 0; i < this.count; i++ {
		// 순차적으로 접근 (head부터 tail까지 순환)
		index := (this.head + i) % this.maxSize
		cb(this.items[index])
	}
}

// NewChatMessage creates a chat-category message (system broadcasts, user chat, channel refresh).
// FS1: chatProfileImageNo 매개변수 제거 (cms.FChatProfileImageNo 미정의). 복원 시 시그니처와 필드 할당 복원.
func NewChatMessage(subType cms.EChatEventType, chatCategory cms.EChatCategoryType, chanId cms.FChannelId, payload string, userId cms.FUserId, userName string) *FMessage {
	return &FMessage{
		Category:     cms.PushdCategoryChat,
		SubType:      int8(subType),
		ChatCategory: chatCategory,
		ChanId:       chanId,
		Payload:      payload,
		UserId:       userId,
		UserName:     userName,
	}
}

// NewGameMessage creates a game-category message (mail notifications, shop refresh, etc.).
func NewGameMessage(subType cms.EGameEventType, payload string) *FMessage {
	return &FMessage{
		Category: cms.PushdCategoryGame,
		SubType:  int8(subType),
		Payload:  payload,
	}
}

// NewControlMessage creates a control-category message (fetch timeout, fetch canceled).
func NewControlMessage(subType cms.EControlEventType) *FMessage {
	return &FMessage{
		Category: cms.PushdCategoryControl,
		SubType:  int8(subType),
	}
}
