package cms

import (
	"bytes"
	"encoding/csv"
	"encoding/json"
	"fmt"
	"fs1/cms/csvdec"
	"io"
	"os"
	"path"
	"reflect"
	"strconv"
	"strings"
)

var gCSVPath string = "../cms/data"
var gLocale string

func Init(csvPath string, locale string) error {
	if len(csvPath) > 0 {
		gCSVPath = csvPath
	}
	gLocale = locale

	if err := loadCms(); err != nil {
		return err
	}

	if err := postLoad(); err != nil {
		return err
	}

	return nil
}

func loadCSV(cmsMap ICmsTable, cmsArrPtr interface{}) error {
	slicePtrVal := reflect.ValueOf(cmsArrPtr)
	sliceVal := slicePtrVal.Elem()

	cmsType := reflect.TypeOf(cmsMap)
	ptrRowType := cmsType.Elem()

	typePath := strings.Split(cmsType.Name(), ".")
	name := typePath[len(typePath)-1]
	// FItemTable => Item
	if len(name) < len("table")+1 {
		return fmt.Errorf("cannot get csv name for type %s", cmsType.Name())
	}
	name = name[1 : len(name)-len("table")]

	// Reset the destination map + slice so Init is IDEMPOTENT: a second Init in the same
	// process (a multi-scenario test binary, a reload) must REPLACE each table. The map
	// side is naturally overwritten by SetMapIndex, but the slice side is APPENDED — an
	// un-reset slice doubles on the second load and fails the length sanity check below.
	if m := reflect.ValueOf(cmsMap); m.Len() > 0 {
		m.Clear()
	}
	sliceVal.SetLen(0)

	f, err := os.Open(path.Join(gCSVPath, name+".csv"))
	if err != nil {
		return err
	}
	defer f.Close()

	bytesUTF8BOM := make([]byte, 3)
	if _, err := io.ReadAtLeast(f, bytesUTF8BOM, 3); err == nil {
		if !bytes.Equal(bytesUTF8BOM, []byte{0xEF, 0xBB, 0xBF}) {
			f.Seek(0, 0)
		}
	}

	reader := csvdec.NewReadIter(csv.NewReader(f))

	loopcount := 0
	for {
		ptrRowVal := reflect.New(ptrRowType).Elem()
		ptrRowVal.Set(reflect.New(ptrRowType.Elem()))
		rowVal := ptrRowVal.Elem()

		if err := reader.Get(ptrRowVal.Interface()); err == io.EOF {
			break
		} else if err != nil {
			return fmt.Errorf("loading %s.csv(line %d) failed :%w", name, reader.Line, err)
		}

		reflect.ValueOf(cmsMap).SetMapIndex(rowVal.FieldByName(cmsMap.KeyName()), ptrRowVal)
		sliceVal.Set(reflect.Append(sliceVal, ptrRowVal))
		loopcount += 1
	}

	mapLen := reflect.ValueOf(cmsMap).Len()
	if mapLen != loopcount {
		return fmt.Errorf(("loading %s.csv successed. but maybe key duplication"), name)
	}

	if sliceVal.Len() != loopcount {
		return fmt.Errorf(("loading %s.csv successed. but unexpected array length"), name)
	}

	return nil
}

func uintMarshalJSON(n uint64) ([]byte, error) {
	s := strconv.FormatUint(n, 10)
	return json.Marshal(s)
}

func intMarshalJSON(n int64) ([]byte, error) {
	s := strconv.FormatInt(n, 10)
	return json.Marshal(s)
}

func uintUnmarshalJSON(data []byte, bits int) (uint64, error) {
	var s string

	if err := json.Unmarshal(data, &s); err != nil {
		return 0, err
	}

	if n, err := strconv.ParseUint(s, 10, bits); err != nil {
		return 0, err
	} else {
		return n, nil
	}
}

func intUnmarshalJSON(data []byte, bits int) (int64, error) {
	var s string

	if err := json.Unmarshal(data, &s); err != nil {
		return 0, err
	}

	if n, err := strconv.ParseInt(s, 10, bits); err != nil {
		return 0, err
	} else {
		return n, nil
	}
}
