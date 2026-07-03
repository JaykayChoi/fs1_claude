package cmspro

import (
	"fs1/common/zapper"
	"os"
	"path"
)

// UnityAssetGenerator는 Unity ScriptableObject 에셋 파일을 생성합니다
type UnityAssetGenerator struct {
	templatePath  string
	destPath      string
	csvSourcePath string // CSV 파일이 위치한 경로 (cmstool 출력)
}

// NewUnityAssetGenerator creates a new Unity asset generator
func NewUnityAssetGenerator(templatePath, destPath, csvSourcePath string) *UnityAssetGenerator {
	return &UnityAssetGenerator{
		templatePath:  templatePath,
		destPath:      destPath,
		csvSourcePath: csvSourcePath,
	}
}

// GenerateScriptableObjects creates the Tables/ output directory and logs the Unity
// batch-mode command that actually writes the ScriptableObject .asset files — the
// .asset generation itself runs inside Unity (CmsScriptableObjectImporter), not here.
func (g *UnityAssetGenerator) GenerateScriptableObjects() error {
	zapper.Info("ScriptableObject .asset file generation has been moved to Unity batch mode")
	zapper.Info("Please run Unity batch mode command:")
	zapper.Info("Unity.exe -projectPath \"{unitypath}\" -batchmode -nographics -quit -executeMethod FS1.Cms.Editor.CmsScriptableObjectImporter.ImportAllCsvBatchMode")
	zapper.Info("Or use Runner command: \"Unity 배치 모드로 ScriptableObject 생성\"")

	// Create Tables directory if it doesn't exist for Unity batch mode.
	// Assets live outside Resources/ so they are not auto-included in the build —
	// access is exclusively via Addressables/IAssetLoader.
	tablesPath := path.Join(g.destPath, "Tables")
	if err := os.MkdirAll(tablesPath, 0755); err != nil {
		zapper.Warn("Failed to create Tables directory", "Path", tablesPath, "Error", err.Error())
	}

	return nil
}

// GenerateScriptableObjectCode is a no-op placeholder retained for its log line; the
// row classes come from cms_gen_cs.tmpl (Cms.cs), not this function.
func (g *UnityAssetGenerator) GenerateScriptableObjectCode() error {
	zapper.Info("ScriptableObject classes included in Cms.cs")
	return nil
}
