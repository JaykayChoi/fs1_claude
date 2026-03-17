package protopro

import (
	"fmt"
	"fs1/codegen/option"
	"fs1/codegen/schema/proto"
	"fs1/common/crlf"
	"fs1/common/file"
	"fs1/common/zapper"
	"os"
	"os/exec"
	"path"
	"text/template"
)

func Golang() error {
	if !option.ShouldOutputGolang() {
		return nil
	}

	if err := runGoTemplate(gTmpl, "error_gen_go.tmpl",
		"../serr", "error_gen.go", proto.GAll); err != nil {
		return fmt.Errorf("cannot generate error_gen.go: %w", err)
	}

	targets, err := getTargetProtocols(gGolangTargets)
	if err != nil {
		return fmt.Errorf("cannot generate golang protocol: %w", err)
	}

	for _, protocol := range targets {
		destPath := path.Join(gGolangDestPath, protocol.FileName)
		file.MkdirAll(destPath)
		destFile := protocol.FileName + "_gen.go"
		if err := runGoTemplate(gTmpl, "struct_gen_go.tmpl",
			destPath, destFile, protocol); err != nil {
			return fmt.Errorf("cannot generate %s: %w", destFile, err)
		}
	}

	return nil
}

func runGoTemplate(master *template.Template, tmplFileName string,
	dstPath string, dstFileName string, protocol interface{}) error {
	tmplFilePath := path.Join(templatePath, tmplFileName)
	master, err := master.ParseFiles(tmplFilePath)
	if err != nil {
		return fmt.Errorf("cannot parse %s: %w", tmplFileName, err)
	}

	dstFilePath := path.Join(dstPath, dstFileName)
	dstFile, err := os.Create(dstFilePath)
	if err != nil {
		return err
	}
	defer dstFile.Close()

	if err := master.ExecuteTemplate(dstFile, tmplFileName, protocol); err != nil {
		return fmt.Errorf("template excute error: %w", err)
	}

	if err := runGoFmt(dstFilePath, false); err != nil {
		return err
	}

	if err := crlf.NormalizeLineEnd(dstFilePath); err != nil {
		return err
	}

	zapper.Info("Generated", "File", dstFilePath)
	return nil
}

func runGoFmt(sourceFilePath string, simplifyCode bool) error {
	if fileInfo, err := os.Stat(sourceFilePath); err != nil {
		return err
	} else if (fileInfo.Mode() & os.ModeType) != 0 {
		return fmt.Errorf("gofmt target is no regular file")
	}

	args := []string{"-w"}
	if simplifyCode {
		args = append(args, "-s")
	}
	args = append(args, sourceFilePath)

	cmd := exec.Command("gofmt", args...)
	if err := cmd.Start(); err != nil {
		return fmt.Errorf("starting gofmt with %v failed: %w", args, err)
	}
	if err := cmd.Wait(); err != nil {
		return fmt.Errorf("gofmt stopped with error: %w", err)
	}
	if exitCode := cmd.ProcessState.ExitCode(); exitCode != 0 {
		return fmt.Errorf("gofmt stopped with non-zero exit code: %d", exitCode)
	}
	return nil
}
