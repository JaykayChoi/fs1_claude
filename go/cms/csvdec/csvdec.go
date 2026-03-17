package csvdec

import (
	"fmt"
	"reflect"
	"strconv"
)

type IReader interface {
	Read() ([]string, error)
}

type IUnmarshaler interface {
	Set(string) error
}

type FReadIter struct {
	Reader   IReader
	Headers  []string
	Line     int
	Column   int
	rowType  reflect.Type
	fields   []reflect.Value
	decoders []fDecodeFunc
	tags     []int
}

type FUnmarshalTypeError struct {
	Value string
	Type  reflect.Type
}

type FUnsupportedTypeError struct {
	Type reflect.Type
}

func NewReadIter(rdr IReader) (this *FReadIter) {
	this = new(FReadIter)
	this.Line = 1
	this.Reader = rdr
	return this
}

func (this *FUnmarshalTypeError) Error() string {
	return fmt.Sprintf("csvdec: cannot unmarshal %s into go type %s",
		strconv.Quote(this.Value), this.Type.String())
}

func (this *FUnsupportedTypeError) Error() string {
	if this.Type == nil {
		return "csvdec: unsupported type : nil"
	}
	return "csvdec: unsupported type: " + this.Type.String()
}

func (this *FReadIter) Get(ps interface{}) error {
	if err := this.init(ps); err != nil {
		return err
	}
	if err := this.setupFields(ps); err != nil {
		return err
	}

	row, err := this.Reader.Read()
	this.Line = this.Line + 1
	if err != nil {
		return err
	}

	for fi, ci := range this.tags {
		if ci == -1 {
			continue
		}

		vals := row[ci]
		f := this.fields[fi]
		dec := this.decoders[fi]
		err = dec(vals, f)
		if err != nil {
			this.Column = ci + 1
			return err
		}
	}
	return nil
}

func (this *FReadIter) init(ps interface{}) error {
	if len(this.Headers) != 0 {
		return nil
	}

	var err error
	this.Headers, err = this.Reader.Read()
	if err != nil {
		return err
	}

	st := reflect.TypeOf(ps).Elem()
	nf := st.NumField()
	this.rowType = st
	this.decoders = make([]fDecodeFunc, nf)
	this.fields = make([]reflect.Value, nf)
	this.tags = make([]int, nf)

	for i := 0; i < nf; i++ {
		f := st.Field(i)

		tag := f.Tag.Get("field")
		if len(tag) == 0 {
			tag = f.Name
		}
		itag := -1
		for k, h := range this.Headers {
			if h == tag {
				itag = k
				break
			}
		}
		if itag == -1 {
			this.tags[i] = -1
			continue
		}

		dec, err := decodeFn(f.Type)
		if err != nil {
			return err
		}

		this.decoders[i] = dec
		this.tags[i] = itag
	}

	return nil
}

func (this *FReadIter) setupFields(ps interface{}) error {
	st := reflect.TypeOf(ps).Elem()
	sv := reflect.ValueOf(ps).Elem()
	nf := st.NumField()

	if st != this.rowType {
		return fmt.Errorf("target type changed")
	}

	for i := 0; i < nf; i++ {
		this.fields[i] = sv.Field(i)
	}
	return nil
}
