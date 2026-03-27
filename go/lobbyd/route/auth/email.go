package auth

// FS1: 이전 프로젝트 코드. CMS/Proto 타입 미구현으로 전체 주석 처리. 차후 복원 예정.

/*
import (
	"crypto/rand"
	"fmt"
	"fs1/cms"
	aws_ses "fs1/common/aws/ses"
	"fs1/common/zapper"
	"fs1/proto/c2l"
	"fs1/serr"
	"math/big"
	"time"

	"fs1/lobbyd/gconf"
	"fs1/lobbyd/genv"
	"fs1/lobbyd/route/rtutil"
	"fs1/lobbyd/wdb"

	"github.com/gin-gonic/gin"
)

const gEmailCodeSize = 6

var gEmailSender *aws_ses.FSesClientEx

type fEmailLoginYard struct {
	packet *c2l.FEmailLogin
	email  string
	client *genv.FGameClient
}

func generateRandomCode() (string, error) {
	const digits = "0123456789"

	result := make([]byte, gEmailCodeSize)
	for i := 0; i < gEmailCodeSize; i++ {
		n, err := rand.Int(rand.Reader, big.NewInt(int64(len(digits))))
		if err != nil {
			return "", err
		}
		result[i] = digits[n.Int64()]
	}

	return string(result), nil
}

func sendEmailCode(toEmail string, codeStr string, lang cms.EClientLanguage) error {
	if gconf.CheatBypassEmailCodeSend.Load() {
		return nil
	}

	if gEmailSender == nil {
		gEmailSender = aws_ses.CreateSesClient(gconf.SESConfig.AWSProfile)
	}

	templateData := make(map[string]string)
	templateData["code"] = codeStr

	if !gconf.SesForGlobal.Enabled {
		return gEmailSender.SendTemplatedEmail(gconf.SESConfig.Sender, toEmail,
			gconf.SESConfig.TemplateName, templateData)
	}

	myLang := lang
	if myLang == cms.ClientLanguageNone {
		myLang = cms.ClientLanguageEn
	}

	return gEmailSender.SendTemplatedEmail(gconf.SesForGlobal.Senders[myLang], toEmail,
		gconf.SesForGlobal.TemplateNames[myLang], templateData)
}

func verifyEmailCode(c *gin.Context, email string, codeStr string) bool {
	sentCode, fail_count, updatedDt, err := wdb.LoadEmailCode(email)
	if err != nil {
		rtutil.JsonSerrWithError(c, serr.CodeEmailCodeMismatch, err)
		return false
	}

	// 클라보다 1초 더 길게 마진을 준다
	if time.Since(updatedDt) > gconf.SESConfig.CodeLifeTime+time.Second {
		rtutil.JsonSerrWithError(c, serr.CodeEmailCodeMismatch, err)
		return false
	}

	// 코드가 같은지 검사
	if err := verifyEmailCodeImpl(codeStr, sentCode); err != nil {
		fail_count++
		if fail_count < int(cms.EmailCodeMaxTryCnt) {
			if err = wdb.UpsertEmailCode(email, sentCode, fail_count); err != nil {
				zapper.Debug("UpsertEmailCode", "error", err)
			}
			rtutil.JsonSerrWithError(c, serr.CodeEmailCodeMismatchIgnored, err)
		} else {
			if err = wdb.UpsertEmailCode(email, "", 0); err != nil {
				zapper.Debug("UpsertEmailCode", "error", err)
			}
			rtutil.JsonSerrWithError(c, serr.CodeEmailCodeMismatch, err)
		}
		return false
	}

	return true
}

// 코드가 형식이 맞고 보낸 코드와 같은지 검사
func verifyEmailCodeImpl(codeStr string, refCodeStr string) error {
	if len(codeStr) != gEmailCodeSize {
		return fmt.Errorf("invalid email code length")
	}

	digits := make([]int, gEmailCodeSize)
	for i, ch := range codeStr {
		if ch < '0' || ch > '9' {
			return fmt.Errorf("email code must contain only digits")
		}
		digits[i] = int(ch - '0')
	}

	if codeStr != refCodeStr {
		return fmt.Errorf("email code is incorrect")
	}

	return nil
}
*/
