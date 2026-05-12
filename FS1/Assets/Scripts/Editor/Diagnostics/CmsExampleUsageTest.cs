// using UnityEngine;
// using System.Linq;
// using FS1.Cms;

// /// <summary>
// /// CmsExampleUsage.cs의 예제 코드 실행을 테스트하는 스크립트
// /// Unity 에디터에서 실행해야 실제 테스트가 가능합니다.
// /// </summary>
// public class CmsExampleUsageTest : MonoBehaviour
// {
//     void Start()
//     {
//         Debug.Log("=== CmsExampleUsage 예제 코드 테스트 시작 ===");
        
//         TestExample1_BasicInitialization();
//         TestExample2_DataAccess();
//         TestExample3_ForeignKeyRelations();
//         TestExample4_EnumValidation();
//         TestExample5_LinqQueries();
//         TestExample6_PerformancePatterns();
//         TestExample7_ErrorHandling();
//         TestCmsUtilities();
        
//         Debug.Log("=== 모든 예제 코드 테스트 완료 ===");
//         Debug.Log("참고: 실제 실행은 Unity 에디터에서 CmsExampleUsage 컴포넌트를");
//         Debug.Log("GameObject에 추가하고 Play 모드에서 확인하세요.");
//     }
    
//     void TestExample1_BasicInitialization()
//     {
//         Debug.Log("\n[테스트 1] 기본 초기화 예제 검증");
        
//         // CmsManager.Initialize() 호출 가능한지 테스트
//         try
//         {
//             CmsManager.Initialize();
//             Debug.Log($"✓ CmsManager.Initialize() 호출 성공");
//             Debug.Log($"  IsInitialized: {CmsManager.IsInitialized}");
            
//             CmsManager.Clear();
//             Debug.Log($"✓ CmsManager.Clear() 호출 성공");
//         }
//         catch (System.Exception e)
//         {
//             Debug.LogError($"✗ 초기화 테스트 실패: {e.Message}");
//         }
//     }
    
//     void TestExample2_DataAccess()
//     {
//         Debug.Log("\n[테스트 2] 데이터 접근 예제 검증");
        
//         CmsManager.Initialize();
        
//         try
//         {
//             // GetAllItemRows() 호출 테스트
//             var allItems = CmsManager.GetAllItemRows();
//             Debug.Log($"✓ GetAllItemRows() 호출 성공: {allItems.Count()} 개 항목");
            
//             // GetItem() 호출 테스트
//             var item = CmsManager.GetItem(2); // 실제 데이터에 있는 ID
//             if (item != null)
//             {
//                 Debug.Log($"✓ GetItem(2) 호출 성공: {item.Name}");
//             }
//             else
//             {
//                 Debug.Log("⚠ GetItem(2) 반환값 null (데이터 없음)");
//             }
            
//             // ItemTable 속성 테스트
//             var table = CmsManager.ItemTable;
//             Debug.Log($"✓ ItemTable 속성 접근 성공: {table != null}");
            
//             CmsManager.Clear();
//         }
//         catch (System.Exception e)
//         {
//             Debug.LogError($"✗ 데이터 접근 테스트 실패: {e.Message}");
//         }
//     }
    
//     void TestExample3_ForeignKeyRelations()
//     {
//         Debug.Log("\n[테스트 3] 외래 키 관계 예제 검증");
        
//         CmsManager.Initialize();
        
//         try
//         {
//             // ItemBox 테이블 접근 테스트
//             var itemBoxTable = CmsManager.GetItemBoxTable();
//             Debug.Log($"✓ GetItemBoxTable() 호출 성공: {itemBoxTable != null}");
            
//             var allItemBoxes = CmsManager.GetAllItemBoxRows();
//             Debug.Log($"✓ GetAllItemBoxRows() 호출 성공: {allItemBoxes.Count()} 개 항목");
            
//             // 외래 키가 있는 아이템 찾기
//             var itemsWithBoxes = CmsManager.GetAllItemRows()
//                 .Where(item => item.ItemBoxNo > 0)
//                 .Take(3)
//                 .ToList();
                
//             Debug.Log($"✓ 외래 키 검색 성공: {itemsWithBoxes.Count} 개 항목 발견");
            
//             CmsManager.Clear();
//         }
//         catch (System.Exception e)
//         {
//             Debug.LogError($"✗ 외래 키 관계 테스트 실패: {e.Message}");
//         }
//     }
    
//     void TestExample4_EnumValidation()
//     {
//         Debug.Log("\n[테스트 4] Enum 검증 예제 검증");
        
//         try
//         {
//             // EItemType enum 테스트
//             var itemType = EItemType.Monster;
//             Debug.Log($"✓ EItemType.Monster 값: {itemType}");
//             Debug.Log($"  IsValid(): {itemType.IsValid()}");
            
//             // EItemGrade enum 테스트
//             var itemGrade = EItemGrade.Common;
//             Debug.Log($"✓ EItemGrade.Common 값: {itemGrade}");
//             Debug.Log($"  IsValid(): {itemGrade.IsValid()}");
            
//             // EUiInfoType enum 테스트
//             var uiInfoType = EUiInfoType.None;
//             Debug.Log($"✓ EUiInfoType.None 값: {uiInfoType}");
//             Debug.Log($"  IsValid(): {uiInfoType.IsValid()}");
            
//             Debug.Log("✓ 모든 Enum 검증 메서드 호출 성공");
//         }
//         catch (System.Exception e)
//         {
//             Debug.LogError($"✗ Enum 검증 테스트 실패: {e.Message}");
//         }
//     }
    
//     void TestExample5_LinqQueries()
//     {
//         Debug.Log("\n[테스트 5] Linq 쿼리 예제 검증");
        
//         CmsManager.Initialize();
        
//         try
//         {
//             var allItems = CmsManager.GetAllItemRows();
            
//             // Where 쿼리 테스트
//             var monsterItems = allItems.Where(item => item.ItemType == EItemType.Monster);
//             Debug.Log($"✓ Where 쿼리 성공: {monsterItems.Count()} 개 몬스터 아이템");
            
//             // OrderBy 쿼리 테스트
//             var orderedItems = allItems.OrderBy(item => item.No).Take(5);
//             Debug.Log($"✓ OrderBy 쿼리 성공: {orderedItems.Count()} 개 정렬된 항목");
            
//             // Select 쿼리 테스트
//             var itemNames = allItems.Select(item => item.Name).Take(5);
//             Debug.Log($"✓ Select 쿼리 성공: {itemNames.Count()} 개 아이템 이름");
            
//             // Any 쿼리 테스트
//             var hasRareItems = allItems.Any(item => item.ItemGrade == EItemGrade.Rare);
//             Debug.Log($"✓ Any 쿼리 성공: 레어 아이템 존재 = {hasRareItems}");
            
//             CmsManager.Clear();
//         }
//         catch (System.Exception e)
//         {
//             Debug.LogError($"✗ Linq 쿼리 테스트 실패: {e.Message}");
//         }
//     }
    
//     void TestExample6_PerformancePatterns()
//     {
//         Debug.Log("\n[테스트 6] 성능 패턴 예제 검증");
        
//         CmsManager.Initialize();
        
//         try
//         {
//             // 캐싱 패턴 테스트
//             var itemTable = CmsManager.GetItemTable();
//             var cachedItems = itemTable.GetAllRows().ToList(); // 메모리 캐싱
            
//             Debug.Log($"✓ 캐싱 패턴 테스트 성공: {cachedItems.Count} 개 항목 캐시됨");
            
//             // 지연 실행 패턴 테스트
//             var lazyQuery = CmsManager.GetAllItemRows().Where(item => item.ItemGrade == EItemGrade.Common);
//             Debug.Log($"✓ 지연 실행 쿼리 생성 성공");
            
//             // 실제 실행
//             var commonItems = lazyQuery.ToList();
//             Debug.Log($"  실제 실행 결과: {commonItems.Count} 개 일반 등급 아이템");
            
//             CmsManager.Clear();
//         }
//         catch (System.Exception e)
//         {
//             Debug.LogError($"✗ 성능 패턴 테스트 실패: {e.Message}");
//         }
//     }
    
//     void TestExample7_ErrorHandling()
//     {
//         Debug.Log("\n[테스트 7] 에러 처리 예제 검증");
        
//         try
//         {
//             // 초기화 없이 접근 시도
//             CmsManager.Clear(); // 확실히 초기화되지 않은 상태로 만들기
            
//             try
//             {
//                 var item = CmsManager.GetItem(1);
//                 Debug.LogWarning("⚠ 초기화 없이 접근 시도 - 예외가 발생해야 함");
//             }
//             catch (System.InvalidOperationException)
//             {
//                 Debug.Log("✓ 초기화 없이 접근 시 예외 발생 (예상된 동작)");
//             }
            
//             // 존재하지 않는 ID로 접근
//             CmsManager.Initialize();
//             var nonExistentItem = CmsManager.GetItem(999999);
//             Debug.Log($"✓ 존재하지 않는 ID 접근: {nonExistentItem == null} (null 반환 예상)");
            
//             CmsManager.Clear();
//         }
//         catch (System.Exception e)
//         {
//             Debug.LogError($"✗ 에러 처리 테스트 실패: {e.Message}");
//         }
//     }
    
//     void TestCmsUtilities()
//     {
//         Debug.Log("\n[테스트 8] CmsUtilities 클래스 검증");
        
//         try
//         {
//             // GetItemSafe 테스트
//             var item = CmsUtilities.GetItemSafe(2);
//             Debug.Log($"✓ CmsUtilities.GetItemSafe(2) 호출 성공: {item?.Name ?? "null"}");
            
//             // GetItemName 테스트
//             var itemName = CmsUtilities.GetItemName(2);
//             Debug.Log($"✓ CmsUtilities.GetItemName(2) 호출 성공: {itemName}");
            
//             // GetItemsByType 테스트
//             var monsterItems = CmsUtilities.GetItemsByType(EItemType.Monster);
//             Debug.Log($"✓ CmsUtilities.GetItemsByType(Monster) 호출 성공: {monsterItems.Length} 개 항목");
            
//             // GetItemsByMinGrade 테스트
//             var rarePlusItems = CmsUtilities.GetItemsByMinGrade(EItemGrade.Rare);
//             Debug.Log($"✓ CmsUtilities.GetItemsByMinGrade(Rare) 호출 성공: {rarePlusItems.Length} 개 항목");
            
//             // PrintDebugInfo 테스트
//             CmsUtilities.PrintDebugInfo();
//             Debug.Log("✓ CmsUtilities.PrintDebugInfo() 호출 성공");
            
//             Debug.Log("✓ 모든 CmsUtilities 메서드 호출 성공");
//         }
//         catch (System.Exception e)
//         {
//             Debug.LogError($"✗ CmsUtilities 테스트 실패: {e.Message}");
//         }
//     }
// }