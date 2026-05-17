package main

import (
	"encoding/json"
	"flag"
	"fmt"
	"fs1/common/file"
	"fs1/proto/co"
	"os"
)

type fVersion struct {
	Major int32 `yaml:"Major"`
	Minor int32 `yaml:"Minor"`
	Tiny  int32 `yaml:"Tiny"`
}

type fProjectVersion struct {
	fVersion `yaml:",inline"`
	Patch    int32 `yaml:"Patch"`
}

type fClientMin struct {
	fVersion `yaml:",inline"`
}

func (this *fClientMin) Assign(pv *fProjectVersion) {
	this.Major = pv.Major
	this.Minor = pv.Minor
	this.Tiny = pv.Tiny
}

type fVersionInfo struct {
	ProjectVersion fProjectVersion `yaml:"Project"`
	ClientMin      fClientMin      `yaml:"ClientMin"`
}

func (this *fVersionInfo) StringifyProject() string {
	return fmt.Sprintf("%d.%d.%d", this.ProjectVersion.Major, this.ProjectVersion.Minor, this.ProjectVersion.Tiny)
}

func (this *fVersionInfo) StringifyClientMin() string {
	return fmt.Sprintf("%d.%d.%d", this.ClientMin.Major, this.ClientMin.Minor, this.ClientMin.Tiny)
}

func main() {
	versionInfoPath := flag.String("yml", "../../version.yml", "Path to version.yml")
	addTiny := flag.Bool("tiny", false, "Add 1 to Tiny version")
	printProject := flag.Bool("print", true, "Print project version")
	printMinVersion := flag.Bool("printmin", false, "Print client min version")
	flag.Parse()

	vi := &fVersionInfo{}
	errLoad := file.LoadYaml(*versionInfoPath, vi)
	if errLoad != nil {
		fmt.Println(errLoad)
		return
	}

	bChanged := false
	if *addTiny {
		vi.ProjectVersion.Tiny++
		vi.ClientMin.Assign(&vi.ProjectVersion)
		bChanged = true
	}

	if bChanged {
		errSave := file.SaveYaml(*versionInfoPath, vi)
		if errSave != nil {
			fmt.Println(errSave)
			return
		}

		updateVersion(vi)
	}

	if *printProject {
		fmt.Println(vi.StringifyProject())
	}

	if *printMinVersion {
		fmt.Println(vi.StringifyClientMin())
	}
}

func updateVersion(vi *fVersionInfo) {
	vs := vi.StringifyProject()
	output, _ := file.ReplaceInFile("../../Game/Config/DefaultGame.ini", "^ProjectVersion=(.*)", "ProjectVersion="+vs, 1)
	fmt.Print(output)
	output, _ = file.ReplaceInFile("../../Game/Config/DefaultEngine.ini", "^VersionDisplayName=(.*)", "VersionDisplayName="+vs, 1)
	fmt.Print(output)
	output, _ = file.ReplaceInFile("../../Game/Config/DefaultEngine.ini", "^VersionInfo=(.*)", "VersionInfo="+vs, 1)
	fmt.Print(output)
	output, _ = file.ReplaceInFile("../../Game/Source/FS1/Version.h", "^(#define FS1_APP_VERSION)(.*)", "#define FS1_APP_VERSION \""+vs+"\"", 1)
	fmt.Print(output)

	minVs := vi.StringifyClientMin()
	createOrReplaceEtcVersionFile(minVs)
	output, _ = file.ReplaceInFile("../../go/lobbyd/config/default.yml", "^(.*required:)(.*)", "$1 \""+minVs+"\"", 3)
	fmt.Print(output)
}

func createOrReplaceEtcVersionFile(minVs string) {
	localPath := "../../go/gatewayd/config/gm_version.json"

	var versionInfo co.FVersionInfo

	prevData, err := os.ReadFile(localPath)
	if err == nil || json.Unmarshal(prevData, &versionInfo) == nil {
		fmt.Printf("-- %s\n", string(prevData))

		versionInfo.Ios.Required = minVs
		versionInfo.Ios.Recommended = minVs
		versionInfo.Aos.Required = minVs
		versionInfo.Aos.Recommended = minVs
		versionInfo.Etc.Required = minVs
		versionInfo.Etc.Recommended = minVs
	} else {
		vRedirection := co.FVersionRedirection{
			Review:      "0.0.0",
			Required:    minVs,
			Recommended: minVs,
		}
		versionInfo = co.FVersionInfo{
			Ios: vRedirection,
			Aos: vRedirection,
			Etc: vRedirection,
		}
	}

	jsonData, err := json.Marshal(versionInfo)
	if err != nil {
		fmt.Printf("error marshaling gatewayd version JSON: %v", err)
		return
	}

	fmt.Printf("++ %s\n\n", string(jsonData))

	if err := os.WriteFile(localPath, jsonData, 0644); err != nil {
		fmt.Printf("gatewayd version의 디스크 저장에 실패하였습니다: %v", err)
	}
}
