package serr

import (
	"fs1/common/config"
	"fs1/common/zapper"
)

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
	498, // HandleLobby
}

func Get(code ECodeType) *FError {
	if int(code) >= len(gErrorList) {
		zapper.Warn("Invalid error code", "Code", code)
		return gErrorList[1]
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
