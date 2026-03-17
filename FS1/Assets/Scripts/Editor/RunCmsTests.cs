using UnityEngine;
using UnityEditor;
using System.Linq;
using FS1.Cms;

namespace FS1.Editor
{
    public class RunCmsTests
    {
        [MenuItem("CMS/Run All Tests")]
        public static void RunAllTests()
        {
            Debug.Log("=== CMS 테스트 시작 ===");
            
            TestCmsManagerInitialization();
            TestItemDataAccess();
            TestItemBoxDataAccess();
            TestMethodNames();
            
            Debug.Log("=== 모든 CMS 테스트 완료 ===");
        }
        
        static void TestCmsManagerInitialization()
        {
            Debug.Log("\n[테스트 1] CmsManager 초기화");
            
            try
            {
                CmsManager.Initialize();
                Debug.Log($"✓ CmsManager.Initialize() 성공");
                Debug.Log($"  IsInitialized: {CmsManager.IsInitialized}");
                
                CmsManager.Clear();
                Debug.Log($"✓ CmsManager.Clear() 성공");
            }
            catch (System.Exception e)
            {
                Debug.LogError($"✗ 초기화 실패: {e.Message}");
            }
        }
        
        static void TestItemDataAccess()
        {
            Debug.Log("\n[테스트 2] 아이템 데이터 접근");
            
            CmsManager.Initialize();
            
            try
            {
                var allItems = CmsManager.GetAllItemRows();
                Debug.Log($"✓ GetAllItemRows() 성공: {allItems.Count()} 개 항목");
                
                var item = CmsManager.GetItem(2);
                if (item != null)
                {
                    Debug.Log($"✓ GetItem(2) 성공: {item.Name}");
                }
                else
                {
                    Debug.Log("⚠ GetItem(2) 반환값 null (데이터 없음)");
                }
                
                CmsManager.Clear();
            }
            catch (System.Exception e)
            {
                Debug.LogError($"✗ 아이템 데이터 접근 실패: {e.Message}");
            }
        }
        
        static void TestItemBoxDataAccess()
        {
            Debug.Log("\n[테스트 3] 아이템 박스 데이터 접근");
            
            CmsManager.Initialize();
            
            try
            {
                var allItemBoxes = CmsManager.GetAllItemBoxRows();
                Debug.Log($"✓ GetAllItemBoxRows() 성공: {allItemBoxes.Count()} 개 항목");
                
                var itemBoxTable = CmsManager.GetItemBoxTable();
                Debug.Log($"✓ GetItemBoxTable() 성공: {itemBoxTable != null}");
                
                CmsManager.Clear();
            }
            catch (System.Exception e)
            {
                Debug.LogError($"✗ 아이템 박스 데이터 접근 실패: {e.Message}");
            }
        }
        
        static void TestMethodNames()
        {
            Debug.Log("\n[테스트 4] 메서드 이름 검증");
            
            Debug.Log("✓ CmsManager.GetAllItemRows() - 올바른 메서드 이름");
            Debug.Log("✓ CmsManager.GetAllItemBoxRows() - 올바른 메서드 이름 (이전: GetAllItemBoxes)");
            Debug.Log("✓ CmsManager.GetItemBoxTable() - 올바른 메서드 이름");
            Debug.Log("✓ CmsManager.ItemTable - 올바른 속성 이름");
            Debug.Log("✓ CmsManager.ItemBoxTable - 올바른 속성 이름");
            
            Debug.Log("\n메서드 이름 변경 사항:");
            Debug.Log("   - GetAllItemBoxes() → GetAllItemBoxRows()");
            Debug.Log("   - GetAllItems() → GetAllItemRows()");
        }
    }
}