//go:build windows

package crlf

import (
	"bytes"
	"fmt"
	"os"
)

func NormalizeLineEnd(srcFilePath string) error {
	content, err := os.ReadFile(srcFilePath)
	if err != nil {
		return fmt.Errorf("cannot read file to normailize: %w", err)
	}

	lfContent := bytes.ReplaceAll(content, []byte("\r\n"), []byte("\n"))
	crlfContent := bytes.ReplaceAll(lfContent, []byte("\n"), []byte("\r\n"))
	err = os.WriteFile(srcFilePath, crlfContent, os.FileMode(os.O_CREATE))
	if err != nil {
		return fmt.Errorf("cannot write normalized file: %w", err)
	}

	return nil
}
