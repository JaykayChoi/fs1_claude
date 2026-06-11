package serr

import (
	"fmt"
	"fs1/common/config"
	"fs1/common/zapper"
)

// init guards against codegen drift: the hand-written gHttpCodes / Get logic here
// assumes the generated tables are mutually consistent. A mismatch (someone edits
// error_gen.go by hand, or codegen half-runs) must fail at boot, not silently
// mis-map codes at runtime.
func init() {
	if int(CodeMax) != len(gErrorList) || int(CodeMax) != len(gStrsCode) {
		panic(fmt.Sprintf("serr codegen drift: CodeMax=%d len(gErrorList)=%d len(gStrsCode)=%d",
			CodeMax, len(gErrorList), len(gStrsCode)))
	}
}

type EHandleType uint8
type ECodeType uint16

// error used in the server
type FError struct {
	code   ECodeType
	handle EHandleType
	rawErr error
}

// used in the server response
type FProto struct {
	Code   ECodeType
	Handle EHandleType
	Dev    string
}

var gHttpCodes = [HandleMax]int{
	200, // HandleNone
	499, // HandleToast
	400, // HandleClose
	498, // HandleLogin
}

func Get(code ECodeType) *FError {
	if int(code) >= len(gErrorList) {
		zapper.Warn("Invalid error code", "Code", code)
		// Preserve the ORIGINAL numeric code and use a non-closing toast handle.
		// Previously this returned gErrorList[1] (the old CodeGeneral → HandleClose),
		// which both masqueraded as a different code and dropped the player's
		// connection on a stale/forward code. Never do that.
		return &FError{
			code:   code,
			handle: HandleToast,
			rawErr: fmt.Errorf("unknown error code %d", code),
		}
	}

	return gErrorList[code]
}

func New(code ECodeType, err error) *FError {
	src := Get(code)
	serr := &FError{
		code:   src.code,
		handle: src.handle,
		rawErr: err,
	}
	return serr
}

func ShouldClose(httpCode int) bool {
	return gHttpCodes[HandleClose] == httpCode
}

func (this *FError) Code() ECodeType {
	return this.code
}

func (this *FError) Unwrap() error {
	return this.rawErr
}

func (this *FError) Error() string {
	if this.rawErr != nil {
		return this.code.String() + ": " + this.rawErr.Error()
	}

	return this.code.String()
}

func (this *FError) ToProto(dst *FProto) {
	dst.Code = this.code
	dst.Handle = this.handle
	if config.IsDevelopment() {
		dst.Dev = this.Error()
	}
}

func (this *FError) HttpCode() int {
	return gHttpCodes[this.handle]
}
