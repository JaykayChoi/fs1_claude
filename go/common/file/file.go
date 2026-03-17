package file

import (
	"bufio"
	"bytes"
	"encoding/json"
	"fmt"
	"io"
	"fs1/common/crlf"
	"os"
	"os/user"
	"path"
	"path/filepath"
	"regexp"
	"strings"

	"golang.org/x/text/encoding/unicode"
	"gopkg.in/yaml.v3"
)

func MkdirAll(path string) error {
	if err := os.MkdirAll(path, os.FileMode(0755)); err != nil {
		return fmt.Errorf("cannot make directory: %w", err)
	}
	return nil
}

func Exists(filename string) bool {
	_, err := os.Stat(filename)
	return err == nil
}

func CopyFile(src, dest string) error {
	srcFile, err := os.Open(src)
	if err != nil {
		return fmt.Errorf("Cannot open src file: %w", err)
	}
	defer srcFile.Close()

	destFile, err := os.Create(dest)
	if err != nil {
		return fmt.Errorf("Cannot create dest file: %w", err)
	}
	defer destFile.Close()

	_, err = io.Copy(destFile, srcFile)
	if err != nil {
		return fmt.Errorf("Cannot write to dest file: %w", err)
	}

	var srcinfo os.FileInfo
	if srcinfo, err = os.Stat(src); err != nil {
		return fmt.Errorf("Cannot get src file info: %w", err)
	}

	return os.Chmod(dest, srcinfo.Mode())
}

func CopyDir(src string, dest string) error {
	srcinfo, err := os.Stat(src)
	if err != nil {
		return fmt.Errorf("Cannot get src directory info: %w", err)
	}

	if err = os.MkdirAll(dest, srcinfo.Mode()); err != nil {
		return fmt.Errorf("Cannot make dest directory: %w", err)
	}

	dirFiles, err := os.ReadDir(src)
	if err != nil {
		return fmt.Errorf("Cannot read src directory: %w", err)
	}

	for _, f := range dirFiles {
		sPath := path.Join(src, f.Name())
		dPath := path.Join(dest, f.Name())

		if f.IsDir() {
			if err = CopyDir(sPath, dPath); err != nil {
				fmt.Println(err)
			}
		} else {
			if err = CopyFile(sPath, dPath); err != nil {
				fmt.Println(err)
			}
		}
	}
	return nil
}

// file path need not include .yml extension
func LoadYaml(fpath string, out interface{}) error {
	if !strings.HasSuffix(fpath, ".yml") {
		fpath += ".yml"
	}

	buf, err := os.ReadFile(fpath)
	if err != nil {
		return fmt.Errorf("cannot read file: %w", err)
	}

	if err = yaml.Unmarshal(buf, out); err != nil {
		return fmt.Errorf("cannot unmarshal %s: %v", fpath, err)
	}

	return nil
}

func SaveYaml(fpath string, in interface{}) error {
	if !strings.HasSuffix(fpath, ".yml") {
		fpath += ".yml"
	}

	buf, err := yaml.Marshal(in)
	if err != nil {
		return fmt.Errorf("cannot marshal %s: %v", fpath, err)
	}

	if err = os.WriteFile(fpath, buf, os.FileMode(0644)); err != nil {
		return fmt.Errorf("cannot write file: %w", err)
	}

	return nil
}

func LoadJson(fpath string, out interface{}) error {
	if !strings.HasSuffix(fpath, ".json") {
		fpath += ".json"
	}

	buf, err := os.ReadFile(fpath)
	if err != nil {
		return fmt.Errorf("cannot read file: %w", err)
	}

	if err = json.Unmarshal(buf, out); err != nil {
		return fmt.Errorf("cannot unmarshal %s: %v", fpath, err)
	}

	return nil
}

func LoadJsonUTF16(fpath string, out interface{}) error {
	if !strings.HasSuffix(fpath, ".json") {
		fpath += ".json"
	}

	buf16, err := os.ReadFile(fpath)
	if err != nil {
		return fmt.Errorf("cannot read file: %w", err)
	}

	buf, err := unicode.UTF16(unicode.LittleEndian, unicode.UseBOM).NewDecoder().Bytes(buf16)
	if err != nil {
		return err
	}

	if err = json.Unmarshal(buf, out); err != nil {
		return fmt.Errorf("cannot unmarshal %s: %v", fpath, err)
	}

	return nil
}

func LoadJsonToString(fpath string) (string, error) {
	if !strings.HasSuffix(fpath, ".json") {
		fpath += ".json"
	}

	buf, err := os.ReadFile(fpath)
	if err != nil {
		return "", fmt.Errorf("cannot read file: %w", err)
	}

	if !json.Valid(buf) {
		return "", fmt.Errorf("json is not valid: %s", fpath)
	}

	var dst bytes.Buffer
	if err = json.Compact(&dst, buf); err != nil {
		return "", fmt.Errorf("cannot compact json: %w", err)
	}

	return dst.String(), nil
}

func ReplaceInFile(fpath string, from, to string, maxReplaceCount int) (string, error) {
	f, err := os.Open(fpath)
	if err != nil {
		return "", err
	}

	fromRegExp := regexp.MustCompile(from)

	s := bufio.NewScanner(f)

	text := make([]string, 0)

	modified := false
	count := 0
	line := 1
	output := ""
	for s.Scan() {
		func() { defer func() { line++ }() }()

		if maxReplaceCount != -1 && count >= maxReplaceCount || !fromRegExp.MatchString(s.Text()) {
			text = append(text, s.Text())
			continue
		}

		output += fmt.Sprintln(fpath, " ", line, "lines")
		replaced := fromRegExp.ReplaceAll([]byte(s.Text()), []byte(to))
		text = append(text, string(replaced))
		modified = true
		output += fmt.Sprintln("--- ", s.Text())
		output += fmt.Sprintln("+++ ", string(replaced))
		output += fmt.Sprintln("")
		count++
	}

	f.Close()
	if !modified {
		return "", nil
	}

	errScan := s.Err()
	if errScan != nil {
		return "", errScan
	}

	if modified {
		nf, errOpen := os.Create(fpath)
		if errOpen != nil {
			return "", errOpen
		}

		for _, str := range text {
			nf.WriteString(str + "\r\n")
		}
		nf.Close()

		if errNorm := crlf.NormalizeLineEnd(fpath); errNorm != nil {
			return "", errNorm
		}
	}

	return output, nil
}

func FindAbsoluteFilePath(fpath string) string {
	// 1. 사용자 홈 디렉토리 찾기
	usr, err := user.Current()
	if err != nil {
		panic("사용자 정보 가져오기 실패")
	}
	homeDir := usr.HomeDir

	// 홈 디렉토리 내에 파일이 있는지 확인
	homeFilePath := filepath.Join(homeDir, fpath)
	if _, err := os.Stat(homeFilePath); err == nil {
		// 파일이 존재하면 그 경로를 반환
		return homeFilePath
	}

	// 2. 현재 작업 디렉토리에서 파일 찾기
	currentDir, err := os.Getwd()
	if err != nil {
		panic("현재 작업 디렉토리 가져오기 실패")
	}

	// 현재 디렉토리에서 파일 찾기
	currentFilePath := filepath.Join(currentDir, fpath)
	if _, err := os.Stat(currentFilePath); err != nil {
		panic("파일을 찾을 수 없습니다.")
	}

	// 파일이 존재하면 그 경로를 반환
	return currentFilePath
}
