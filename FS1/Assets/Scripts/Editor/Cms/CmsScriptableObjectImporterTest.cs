using System.IO;
using UnityEditor;
using UnityEngine;
using FS1.Cms;

namespace FS1.Editor.Cms
{
    /// <summary>
    /// CmsScriptableObjectImporter 에디터 도구 테스트
    /// Unity 에디터에서 실행해야 실제 테스트가 가능합니다.
    /// </summary>
    public static class CmsScriptableObjectImporterTest
    {
        [MenuItem("CMS/Test/Test CSV Path Validation")]
        public static void TestCsvPathValidation()
        {
            Debug.Log("=== CSV 경로 검증 테스트 시작 ===");
            
            // CSV 파일 경로 확인
            var csvDataPath = CmsScriptableObjectImporterTestHelper.GetCsvDataPath();
            Debug.Log($"CSV 데이터 경로: {csvDataPath}");
            
            // Item.csv 파일 존재 확인
            var itemCsvPath = Path.Combine(csvDataPath, "Item.csv");
            var itemCsvExists = File.Exists(itemCsvPath);
            Debug.Log($"Item.csv 존재: {itemCsvExists} ({itemCsvPath})");
            
            // ItemBox.csv 파일 존재 확인
            var itemBoxCsvPath = Path.Combine(csvDataPath, "ItemBox.csv");
            var itemBoxCsvExists = File.Exists(itemBoxCsvPath);
            Debug.Log($"ItemBox.csv 존재: {itemBoxCsvExists} ({itemBoxCsvPath})");
            
            // Resources/Cms 디렉토리 확인
            var resourcesCmsPath = "Assets/Resources/Cms/";
            var resourcesCmsExists = Directory.Exists(resourcesCmsPath);
            Debug.Log($"Resources/Cms 디렉토리 존재: {resourcesCmsExists} ({resourcesCmsPath})");
            
            // .asset 파일 확인
            var itemTablePath = $"{resourcesCmsPath}ItemTable.asset";
            var itemTableExists = File.Exists(itemTablePath);
            Debug.Log($"ItemTable.asset 존재: {itemTableExists} ({itemTablePath})");
            
            var itemBoxTablePath = $"{resourcesCmsPath}ItemBoxTable.asset";
            var itemBoxTableExists = File.Exists(itemBoxTablePath);
            Debug.Log($"ItemBoxTable.asset 존재: {itemBoxTableExists} ({itemBoxTablePath})");
            
            Debug.Log("=== CSV 경로 검증 테스트 완료 ===");
            
            if (!itemCsvExists || !itemBoxCsvExists)
            {
                EditorUtility.DisplayDialog("테스트 경고", 
                    "CSV 파일이 존재하지 않습니다. 먼저 cmstool을 실행하여 CSV 파일을 생성하세요.", 
                    "확인");
            }
        }
        
        [MenuItem("CMS/Test/Test Import Functionality")]
        public static void TestImportFunctionality()
        {
            Debug.Log("=== 임포트 기능 테스트 시작 ===");
            
            // 1. CSV 파일 읽기 테스트
            TestCsvFileReading();
            
            // 2. 파싱 함수 테스트
            TestParsingFunctions();
            
            // 3. 리플렉션 메서드 테스트
            TestReflectionMethods();
            
            Debug.Log("=== 임포트 기능 테스트 완료 ===");
            Debug.Log("참고: 실제 임포트 테스트는 'CMS/Import All CSV to ScriptableObjects'");
            Debug.Log("메뉴를 실행하여 Unity 에디터에서 진행하세요.");
        }
        
        [MenuItem("CMS/Test/Test Clear Functionality")]
        public static void TestClearFunctionality()
        {
            Debug.Log("=== 클리어 기능 테스트 시작 ===");
            
            // Resources/Cms 디렉토리 확인
            var resourcesCmsPath = "Assets/Resources/Cms/";
            if (!Directory.Exists(resourcesCmsPath))
            {
                Debug.LogWarning("Resources/Cms 디렉토리가 존재하지 않습니다.");
                return;
            }
            
            // .asset 파일 목록 출력
            var assetFiles = Directory.GetFiles(resourcesCmsPath, "*.asset");
            Debug.Log($"Resources/Cms 디렉토리의 .asset 파일 수: {assetFiles.Length}");
            
            foreach (var file in assetFiles)
            {
                Debug.Log($"  - {Path.GetFileName(file)}");
            }
            
            Debug.Log("=== 클리어 기능 테스트 완료 ===");
            Debug.Log("참고: 실제 클리어 테스트는 'CMS/Clear All ScriptableObjects'");
            Debug.Log("메뉴를 실행하여 Unity 에디터에서 진행하세요.");
        }
        
        [MenuItem("CMS/Test/Run All Tests")]
        public static void RunAllTests()
        {
            TestCsvPathValidation();
            TestImportFunctionality();
            TestClearFunctionality();
            
            Debug.Log("=== 모든 에디터 도구 테스트 완료 ===");
            Debug.Log("다음 단계: Unity 에디터에서 다음 메뉴를 테스트하세요:");
            Debug.Log("1. CMS/Import All CSV to ScriptableObjects");
            Debug.Log("2. CMS/Clear All ScriptableObjects");
            Debug.Log("3. CMS/Validate CMS Data");
        }
        
        private static void TestCsvFileReading()
        {
            var csvDataPath = CmsScriptableObjectImporterTestHelper.GetCsvDataPath();
            var itemCsvPath = Path.Combine(csvDataPath, "Item.csv");
            
            if (File.Exists(itemCsvPath))
            {
                try
                {
                    var lines = File.ReadAllLines(itemCsvPath);
                    Debug.Log($"Item.csv 파일 읽기 성공: {lines.Length} 줄");
                    
                    if (lines.Length > 0)
                    {
                        Debug.Log($"  첫 번째 줄 (헤더): {lines[0]}");
                        
                        if (lines.Length > 1)
                        {
                            Debug.Log($"  두 번째 줄 (데이터): {lines[1]}");
                        }
                    }
                }
                catch (System.Exception e)
                {
                    Debug.LogError($"CSV 파일 읽기 실패: {e.Message}");
                }
            }
        }
        
        private static void TestParsingFunctions()
        {
            Debug.Log("파싱 함수 테스트:");
            
            // 샘플 CSV 데이터 (Item 테이블 형식)
            var sampleItemData = new string[] 
            {
                "2", "Monster", "None", "None", "Common", "바나나 먹은 슬라임", 
                "0", "2", "", "0", "0", "0", "", "", "0"
            };
            
            try
            {
                // ParseItemRow 함수 테스트 (리플렉션으로 호출)
                var parseMethod = typeof(CmsScriptableObjectImporter).GetMethod("ParseItemRow", 
                    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
                
                if (parseMethod != null)
                {
                    var result = parseMethod.Invoke(null, new object[] { sampleItemData });
                    Debug.Log($"  ParseItemRow 함수 호출 성공: {result != null}");
                }
                else
                {
                    Debug.LogWarning("  ParseItemRow 함수를 찾을 수 없음");
                }
            }
            catch (System.Exception e)
            {
                Debug.LogError($"  파싱 함수 테스트 실패: {e.Message}");
            }
        }
        
        private static void TestReflectionMethods()
        {
            Debug.Log("리플렉션 메서드 테스트:");
            
            // CmsItemTable 타입 확인
            var itemTableType = typeof(CmsItemTable);
            Debug.Log($"  CmsItemTable 타입: {itemTableType.FullName}");
            
            // ClearRows 메서드 확인
            var clearMethod = itemTableType.GetMethod("ClearRows");
            Debug.Log($"  ClearRows 메서드: {clearMethod != null}");
            
            // AddRow 메서드 확인
            var addMethod = itemTableType.GetMethod("AddRow", new[] { typeof(CmsItemRow) });
            Debug.Log($"  AddRow 메서드: {addMethod != null}");
            
            // GetAllRows 메서드 확인
            var getAllMethod = itemTableType.GetMethod("GetAllRows");
            Debug.Log($"  GetAllRows 메서드: {getAllMethod != null}");
        }
    }
    
    /// <summary>
    /// 테스트 헬퍼 클래스
    /// </summary>
    public static class CmsScriptableObjectImporterTestHelper
    {
        public static string GetCsvDataPath()
        {
            // Unity 프로젝트 루트 기준 상대 경로
            var unityProjectRoot = Application.dataPath.Replace("/Assets", "");
            var csvDataPath = Path.Combine(unityProjectRoot, "go/cmstool/output/client/");
            
            // 경로 정규화
            csvDataPath = Path.GetFullPath(csvDataPath);
            
            return csvDataPath;
        }
    }
}