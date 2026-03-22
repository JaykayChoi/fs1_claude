package protopro

import (
	"fmt"
	"fs1/codegen/option"
	"fs1/codegen/schema/proto"
	"fs1/common/crlf"
	"fs1/common/zapper"
	"os"
	"path"
	"text/template"

	"github.com/iancoleman/strcase"
)

func Unity() error {
	if !option.ShouldOutputUnity() {
		return nil
	}

	if err := runUnityTemplate(gTmpl, "error_gen_unity.tmpl",
		"Error_gen.cs", proto.GAll); err != nil {
		return fmt.Errorf("cannot generate Error_gen.cs: %w", err)
	}

	targets, err := getTargetProtocols(gUnityTargets)
	if err != nil {
		return fmt.Errorf("cannot generate unity protocol: %w", err)
	}

	for file, protocol := range targets {
		if err := runUnityTemplate(gTmpl, "struct_gen_unity.tmpl",
			strcase.ToCamel(file)+"_gen.cs", protocol); err != nil {
			return fmt.Errorf("cannot generate %s: %w", file+"_gen.cs", err)
		}
	}

	return nil
}

func runUnityTemplate(master *template.Template, tmplFileName string,
	dstFileName string, protocol interface{}) error {
	tmplFilePath := path.Join(templatePath, tmplFileName)
	master, err := master.ParseFiles(tmplFilePath)
	if err != nil {
		return fmt.Errorf("cannot parse %s: %w", tmplFileName, err)
	}

	dstFilePath := path.Join(gUnityDestPath, dstFileName)
	dstFile, err := os.Create(dstFilePath)
	if err != nil {
		return err
	}
	defer dstFile.Close()

	if err := master.ExecuteTemplate(dstFile, tmplFileName, protocol); err != nil {
		return fmt.Errorf("template excute error: %w", err)
	}

	if err := crlf.NormalizeLineEnd(dstFilePath); err != nil {
		return err
	}

	zapper.Info("Generated", "File", dstFilePath)
	return nil
}
