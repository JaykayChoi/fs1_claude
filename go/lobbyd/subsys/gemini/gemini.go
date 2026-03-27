package gemini

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"context"
	"errors"
	"fmt"
	"fs1/cms"
	"fs1/common/zapper"
	"fs1/lobbyd/gconf"
	"fs1/lobbyd/wredis"
	"strings"
	"sync/atomic"
	"time"

	"google.golang.org/genai"
)

const translationSystemInstruction = `
You are an expert multilingual game chat translation professional.
Detect the language of the user input text and translate that text into the Target Language.

The output format must strictly contain ONLY the translated text.
Do not include any additional explanations, comments, or detected language information in the output.

Example:
Input: "hello, what's up?"
Target Language: ko
Output: 안녕하세요, 무슨 일이야?

Input: "안녕 친구들! 같이 던전 가자"
Target Language: en
Output: Hi friends! Let's go to the dungeon together
`

const translationSystemInstruction2 = `
You are an expert multilingual game chat translation professional.
Your goal is to translate the user input text into the Target Language.

Guidelines:
1. **Slang & Abbreviations:** Convert game slang (e.g., "gg", "afk", "carry", "rush") into the target language's equivalent gaming term (e.g., "gg" -> "수고하셨습니다" or "지지", "rush" -> "러쉬").
2. **Tone:** Keep the informal, concise style of gamer chat. Do not be overly formal.
3. **Context:** If the message is toxic, translate it accurately but do not amplify it.
4. **Censorship (New Rule):** Any explicit profanity, vulgarity, or extreme hate speech detected in the message MUST be masked using asterisks (*). The translated text must also have the corresponding harsh words masked. For example, "You suck a lot!" should be translated/masked as "너 진짜 못한다 **!" or "넌 진짜 **이야!"
5. **Input:** Detect the language of the user input text.
6. **Output:** The output format must strictly contain ONLY the translated text. Do not include any additional explanations, comments, or detected language information in the output.

Example:
Input: "hello, what's up?"
Target Language: ko
Output: 안녕하세요, 무슨 일이야?

Input: "안녕 친구들! 같이 던전 가자"
Target Language: en
Output: Hi friends! Let's go to the dungeon together
`

type fRes struct {
	targetMessage string
	err           error
}

type fReq struct {
	userMessage string
	targetLang  string
	resultCh    chan *fRes
	isAbandoned atomic.Bool
}

var gClient *genai.Client
var gCtx context.Context
var gReqCh chan *fReq

func Init() error {
	ctx := context.Background()

	client, err := genai.NewClient(ctx, &genai.ClientConfig{
		APIKey:  gconf.Gemini.ApiKey,
		Backend: genai.BackendGeminiAPI,
	})

	if err != nil {
		return fmt.Errorf("failed to create Gemini client: %w", err)
	}

	gClient = client
	gCtx = ctx
	gReqCh = make(chan *fReq, gconf.Gemini.ReqQueueSize)

	for i := 0; i < gconf.Gemini.Parallel; i++ {
		go procRequests()
	}

	return nil
}

func TranslateChat(userMessage string, targetClientLang cms.EClientLanguage) (string, error) {
	targetLang := cms.GetClientLangCode(targetClientLang)

	targetMessage, err := wredis.GetChatTranslation(userMessage, targetLang)
	if err == nil {
		return targetMessage, nil
	}
	if !errors.Is(err, wredis.GErrNil) {
		return "", fmt.Errorf("chat translation from redis: %w", err)
	}

	req := &fReq{
		userMessage: userMessage,
		targetLang:  targetLang,
		resultCh:    make(chan *fRes, 1),
	}

	// 채널에 쓸 수 없으면 즉시 에러 반환
	select {
	case gReqCh <- req:
		// 성공적으로 전송됨
	default:
		return "", fmt.Errorf("gemini request queue is full")
	}

	// 타임아웃과 함께 응답 대기
	select {
	case <-time.After(gconf.Gemini.ReqTimeout):
		req.isAbandoned.Store(true)
		return "", fmt.Errorf("gemini request timeout")
	case res := <-req.resultCh:
		if res.err != nil {
			return "", fmt.Errorf("chat translation: %w", res.err)
		}

		if len(res.targetMessage) == 0 {
			return "", fmt.Errorf("empty translated message")
		}

		err = wredis.SaveChatTranslation(userMessage, targetLang, res.targetMessage,
			gconf.Gemini.CacheExpire)
		if err != nil {
			zapper.Error("Failed to save chat translation", "Error", err,
				"UserMessage", userMessage, "TargetLang", targetLang)
		}

		return res.targetMessage, nil
	}
}

func procRequests() {
	for req := range gReqCh {
		if req.isAbandoned.Load() {
			close(req.resultCh)
			continue
		}

		res := &fRes{}

		res.targetMessage, res.err = TranslateChatByApi(req.userMessage, req.targetLang)

		req.resultCh <- res
		close(req.resultCh)
	}
}

// TranslateChatByApi uses the Gemini API to translate a chat message
// It is exported for testing purposes
func TranslateChatByApi(userMessage, targetLang string) (string, error) {
	if gClient == nil {
		return "", fmt.Errorf("gemini client is not initialized")
	}

	// Construct the final prompt
	// The prompt combines the user's message and the desired target language.
	prompt := fmt.Sprintf("Input: \"%s\"\nTarget Language: %s", userMessage, targetLang)

	// API Call
	resp, err := gClient.Models.GenerateContent(gCtx, gconf.Gemini.Model,
		genai.Text(prompt),
		&genai.GenerateContentConfig{
			SystemInstruction: &genai.Content{
				Parts: []*genai.Part{{Text: translationSystemInstruction}},
			},
		},
	)
	if err != nil {
		return "", fmt.Errorf("GenerateContent API call error: %w", err)
	}

	return parseResp(resp)
}

func parseResp(resp *genai.GenerateContentResponse) (string, error) {
	if len(resp.Candidates) == 0 {
		return "", fmt.Errorf("model response contains no candidates")
	}
	if resp.Candidates[0].Content == nil {
		return "", fmt.Errorf("model response candidate has no content")
	}
	if len(resp.Candidates[0].Content.Parts) == 0 {
		return "", fmt.Errorf("model response content has no parts")
	}

	return strings.TrimSpace(resp.Candidates[0].Content.Parts[0].Text), nil
}
*/
