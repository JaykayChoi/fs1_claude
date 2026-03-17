package cmspro

import (
	"fmt"
	"fs1/codegen/option"
	"fs1/codegen/schema"
	"fs1/common/crlf"
	"fs1/common/zapper"
	"os"
	"os/exec"
	"path"
	"text/template"

	"github.com/iancoleman/strcase"
)

func Golang() error {
	if !option.ShouldOutputGolang() {
		return nil
	}

	funcMap := template.FuncMap{
		"upper": strcase.ToCamel,
		"camel": strcase.ToLowerCamel,
		"snake": strcase.ToScreamingSnake,
	}

	tmpl := template.New("master").Funcs(funcMap)

	if err := runGoTemplate(tmpl, "enum_gen_go.tmpl", "enum_gen.go"); err != nil {
		return fmt.Errorf("cannot generate enum_gen.go: %w", err)
	}

	if err := runGoTemplate(tmpl, "cmstype_gen_go.tmpl", "cmstype_gen.go"); err != nil {
		return fmt.Errorf("cannot generate cmstype_gen.go: %w", err)
	}

	if err := runGoTemplate(tmpl, "cms_gen_go.tmpl", "cms_gen.go"); err != nil {
		return fmt.Errorf("cannot generate cms_gen.go: %w", err)
	}

	if err := runGoTemplate(tmpl, "const_gen_go.tmpl", "const_gen.go"); err != nil {
		return fmt.Errorf("cannot generate const_gen.go: %w", err)
	}

	if err := runGoTemplate(tmpl, "id_gen_go.tmpl", "id_gen.go"); err != nil {
		return fmt.Errorf("cannot generate id_gen.go: %w", err)
	}

	return nil
}

func runGoTemplate(master *template.Template, tmplFileName string, dstFileName string) error {
	tmplFilePath := path.Join(templatePath, tmplFileName)
	master, err := master.ParseFiles(tmplFilePath)
	if err != nil {
		return fmt.Errorf("cannot parse %s: %w", tmplFileName, err)
	}

	dstFilePath := path.Join(gGolangDestPath, dstFileName)
	dstFile, err := os.Create(dstFilePath)
	if err != nil {
		return err
	}
	defer dstFile.Close()

	serverSchema := schema.GetSchemaForServer()

	if err := master.ExecuteTemplate(dstFile, tmplFileName, serverSchema); err != nil {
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
