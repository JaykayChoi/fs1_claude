package cms

// EnumTextByEnum maps enum string name → display texts slice.
// Built by postLoad(); use instead of iterating EnumTextArr.
var EnumTextByEnum map[string][]string

// ChatCategoryByType maps EChatCategoryType → *FChatCategoryRow.
// Built by postLoad(); use instead of iterating ChatCategoryArr.
// pushd hub.newChannel 가 이 맵으로 chat category row 를 lookup 한다.
var ChatCategoryByType map[EChatCategoryType]*FChatCategoryRow

// MaxChatTextLimit — 모든 ChatCategory 의 TextLimit 중 최대값 (cms 데이터 기반).
// 메시지 본문 길이 검증에서 절대 상한으로 사용 가능.
var MaxChatTextLimit int32

// allowedLineCntPerChatCategory[EChatCategoryType] = int(row.LoadChatAmount).
// pushd /chat/fetch 핸들러가 한 응답에 실을 수 있는 카테고리별 최대 라인 수 제한에 사용.
// 카테고리에 row 가 없으면 해당 인덱스는 0 — fetch 시 그 카테고리 모든 메시지가 drop 됨.
var allowedLineCntPerChatCategory [ChatCategoryTypeMax]int

// 신규 계정의 닉네임 자동 생성 정책 — auth.createNicknameAuto 에서 사용.
// AutoNicknamePrefix 는 모든 자동 닉네임의 고정 접두사이며 본 프로젝트의 게임 컨셉을
// 반영해 "Port" 로 정한다. 접미 부분은 random.GlobalNicknameAuto 로 생성된
// 숫자+영소문자/숫자 혼합 문자열(길이 AutoNicknamePostfixLen) 이 붙는다.
// AutoNicknameMaxTry 는 nicknames.nickname UNIQUE 제약 충돌 시 재시도 횟수 상한.
// (이전 프로젝트 japchae 의 KoPrefix/GlobalPrefix 이원화 정책은 FS1 에서 필요 없어
//  단일 접두사로 단순화.)
const AutoNicknamePrefix = "Port"
const AutoNicknamePostfixLen = 5
const AutoNicknameMaxTry = 20

func postLoad() error {
	if err := loadEnumText(); err != nil {
		return err
	}
	if err := loadChatCategoryEx(); err != nil {
		return err
	}
	return nil
}

func loadEnumText() error {
	EnumTextByEnum = make(map[string][]string, len(EnumTextArr))
	for _, row := range EnumTextArr {
		EnumTextByEnum[row.Enum] = row.Texts
	}
	return nil
}

func loadChatCategoryEx() error {
	ChatCategoryByType = make(map[EChatCategoryType]*FChatCategoryRow, len(ChatCategoryArr))
	for _, row := range ChatCategoryArr {
		ChatCategoryByType[row.ChatCategoryType] = row
		if row.TextLimit > MaxChatTextLimit {
			MaxChatTextLimit = row.TextLimit
		}
	}

	// allowedLineCntPerChatCategory 채우기. EChatCategoryType enum 인덱스를 그대로 사용 —
	// CmsEx 룰에 따라 O(1) lookup 목적의 배열로 유지.
	for i := 0; i < int(ChatCategoryTypeMax); i++ {
		ct := EChatCategoryType(i)
		if row, ok := ChatCategoryByType[ct]; ok {
			allowedLineCntPerChatCategory[i] = int(row.LoadChatAmount)
		}
	}
	return nil
}

// GetChatCategoryRow returns the FChatCategoryRow for the given category type,
// or nil if no row exists for that type. ChatCategoryByType 맵을 그대로 lookup.
func GetChatCategoryRow(chatCategoryType EChatCategoryType) *FChatCategoryRow {
	return ChatCategoryByType[chatCategoryType]
}

// GetAllowedLineCntPerChatCategory returns the per-category line count limit
// applied by pushd /chat/fetch. EChatCategoryType 값으로 인덱싱.
// Caller 가 원본을 변경해도 안전하도록 배열 복사본 반환 (Go 배열은 값 타입).
func GetAllowedLineCntPerChatCategory() [ChatCategoryTypeMax]int {
	return allowedLineCntPerChatCategory
}
