package main

import (
	"flag"
	"fmt"
	"os"

	fs1File "fs1/common/file"
)

var gFrom *string
var gTo *string
var gCount *int

func replaceInDir(dir string) {
	d, err := os.Open(dir)
	if err != nil {
		return
	}

	files, err := d.Readdir(-1)
	if err != nil {
		return
	}

	for _, file := range files {
		if file.IsDir() {
			replaceInDir(dir + "/" + file.Name())
			continue
		}

		out, err := fs1File.ReplaceInFile(dir+"/"+file.Name(), *gFrom, *gTo, *gCount)
		if err != nil {
			fmt.Println(err)
			return
		}

		fmt.Print(out)
	}
}

func isDirectory(path string) (bool, error) {
	fileInfo, err := os.Stat(path)
	if err != nil {
		return false, err
	}

	return fileInfo.IsDir(), nil
}

func main() {
	path := flag.String("path", "../../Game/Source/FS1/Network/JCNet.cpp", "Scan a file or files in a directory specified by path")
	gCount = flag.Int("count", -1, "How many replace lines that is matched default(-1) is all")
	gFrom = flag.String("from", "^(.*UJCNet::GDevServeAddr = TEXT\\(\")(.*)", "To be replaced(Regexp)")
	gTo = flag.String("to", "${1}lobby.fs1-secondquest.com\");", "Replacement as a tagged expression")

	flag.Parse()

	isDir, err := isDirectory(*path)
	if err != nil {
		fmt.Println(err)
		return
	}

	if isDir {
		// Scan all files in the directory
		replaceInDir(*path)
	} else {
		out, err := fs1File.ReplaceInFile(*path, *gFrom, *gTo, *gCount)
		if err != nil {
			fmt.Println(err)
			return
		}

		fmt.Print(out)
	}
}
