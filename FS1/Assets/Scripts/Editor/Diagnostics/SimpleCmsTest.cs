using UnityEngine;
using System.Linq;
using FS1.Cms;

public class SimpleCmsTest : MonoBehaviour
{
    void Start()
    {
        Debug.Log("=== 간단한 CMS 테스트 시작 ===");
        
        TestCmsManagerInitialization();
        TestItemDataAccess();
        TestItemBoxDataAccess();

        Debug.Log("=== 모든 테스트 완료 ===");
    }
    
    void TestCmsManagerInitialization()
    {
        Debug.Log("\n[테스트 1] CmsManager 초기화");
        
        try
        {
            CmsManager.Initialize();
            Debug.Log($"✓ CmsManager.Initialize() 성공");
            Debug.Log($"  IsInitialized: {CmsManager.IsInitialized}");
            
            CmsManager.Clear();
            CmsEx.Clear();
            Debug.Log($"✓ CmsManager.Clear() 성공");
        }
        catch (System.Exception e)
        {
            Debug.LogError($"✗ 초기화 실패: {e.Message}");
        }
    }
    
    void TestItemDataAccess()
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
            CmsEx.Clear();
        }
        catch (System.Exception e)
        {
            Debug.LogError($"✗ 아이템 데이터 접근 실패: {e.Message}");
        }
    }
    
    void TestItemBoxDataAccess()
    {
        Debug.Log("\n[테스트 3] 아이템 박스 데이터 접근");
        
        CmsManager.Initialize();
        
        try
        {
            var allItemBoxes = CmsManager.GetAllItemBoxRows();
            Debug.Log($"✓ GetAllItemBoxRows() 성공: {allItemBoxes.Count()} 개 항목");
            
            var itemBoxTable = CmsManager.GetItemBoxTable();
            Debug.Log($"✓ GetItemBoxTable() 성공: {itemBoxTable != null}");
            
            if (allItemBoxes.Any())
            {
                var firstItemBox = allItemBoxes.First();
                Debug.Log($"✓ 첫 번째 아이템 박스: No={firstItemBox.No}, ExchangeItemNo 개수={firstItemBox.ExchangeItemNo?.Count}");
            }
            
            CmsManager.Clear();
            CmsEx.Clear();
        }
        catch (System.Exception e)
        {
            Debug.LogError($"✗ 아이템 박스 데이터 접근 실패: {e.Message}");
        }
    }
}