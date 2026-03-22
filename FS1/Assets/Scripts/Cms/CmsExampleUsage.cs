// // ============================================================================
// // CMS SCRIPTABLEOBJECT 사용 예제
// // 이 파일은 새로운 CMS 시스템의 실제 사용 예를 보여줍니다.
// // ============================================================================

// using UnityEngine;
// using System.Linq;
// using System.Collections.Generic;
// using FS1.Cms;

// /// <summary>
// /// CMS ScriptableObject 시스템의 실제 사용 예제를 보여주는 클래스
// /// </summary>
// public class CmsExampleUsage : MonoBehaviour
// {
//     [Header("테스트 설정")]
//     [SerializeField] private int testItemId = 1001;
//     [SerializeField] private int testItemBoxId = 2001;
    
//     [Header("디버그 출력")]
//     [SerializeField] private bool logDetails = true;
    
//     void Start()
//     {
//         RunAllExamples();
//     }
    
//     /// <summary>
//     /// 모든 예제 실행
//     /// </summary>
//     void RunAllExamples()
//     {
//         Debug.Log("=== CMS ScriptableObject 사용 예제 시작 ===");
        
//         Example1_BasicInitialization();
//         Example2_DataAccess();
//         Example3_ForeignKeyRelations();
//         Example4_EnumValidation();
//         Example5_LinqQueries();
//         Example6_PerformancePatterns();
//         Example7_ErrorHandling();
        
//         Debug.Log("=== 모든 예제 완료 ===");
//     }
    
//     /// <summary>
//     /// 예제 1: 기본 초기화
//     /// </summary>
//     void Example1_BasicInitialization()
//     {
//         Debug.Log("\n[예제 1] 기본 초기화");
        
//         // 방법 1: 직접 초기화
//         CmsManager.Initialize();
//         Debug.Log($"CmsManager 초기화 상태: {CmsManager.IsInitialized}");
        
//         // 방법 2: 지연 초기화 래퍼 사용
//         var item = GetItemLazy(testItemId);
//         Debug.Log($"지연 로딩으로 아이템 조회: {item?.Name ?? "없음"}");
        
//         // 방법 3: 정리
//         CmsManager.Clear();
//         Debug.Log($"정리 후 초기화 상태: {CmsManager.IsInitialized}");
//     }
    
//     /// <summary>
//     /// 예제 2: 데이터 접근
//     /// </summary>
//     void Example2_DataAccess()
//     {
//         Debug.Log("\n[예제 2] 데이터 접근");
        
//         CmsManager.Initialize();
        
//         // 단일 아이템 조회
//         var item = CmsManager.GetItem(testItemId);
//         if (item != null)
//         {
//             Debug.Log($"아이템 {testItemId}: {item.Name}");
//             Debug.Log($"  - 타입: {item.ItemType}");
//             Debug.Log($"  - 등급: {item.ItemGrade}");
//             Debug.Log($"  - 최대 수량: {item.MaxAmount}");
//         }
        
//         // 전체 아이템 목록
//         var allItems = CmsManager.GetAllItemRows();
//         Debug.Log($"총 아이템 수: {allItems.Count()}");
        
//         // 특정 조건의 아이템들
//         var rareItems = allItems.Where(i => i.ItemGrade == EItemGrade.Rare);
//         Debug.Log($"레어 등급 아이템 수: {rareItems.Count()}");
        
//         CmsManager.Clear();
//     }
    
//     /// <summary>
//     /// 예제 3: 외래 키 관계
//     /// </summary>
//     void Example3_ForeignKeyRelations()
//     {
//         Debug.Log("\n[예제 3] 외래 키 관계");
        
//         CmsManager.Initialize();
        
//         // 아이템과 연결된 ItemBox 찾기
//         var item = CmsManager.GetItem(testItemId);
//         if (item != null && item.ItemBoxNo > 0)
//         {
//             Debug.Log($"아이템 {item.No}는 ItemBox {item.ItemBoxNo}에 연결됨");
            
//             // 자동 설정된 참조 사용
//             if (item.ItemBoxNoRow != null)
//             {
//                 var itemBox = item.ItemBoxNoRow;
//                 Debug.Log($"  - ItemBox ID: {itemBox.No}");
//                 Debug.Log($"  - Exchange Ratio: {itemBox.ExchangeRatio}");
//                 Debug.Log($"  - Item Count: {itemBox.ItemNo?.Count ?? 0}");
//             }
            
//             // 수동으로 참조 조회
//             var manualBox = CmsManager.GetItemBox(item.ItemBoxNo);
//             if (manualBox != null)
//             {
//                 Debug.Log($"  - 수동 조회 확인: ItemBox {manualBox.No}");
//             }
//         }
        
//         CmsManager.Clear();
//     }
    
//     /// <summary>
//     /// 예제 4: Enum 검증
//     /// </summary>
//     void Example4_EnumValidation()
//     {
//         Debug.Log("\n[예제 4] Enum 검증");
        
//         // 유효한 enum 값
//         var validType = EItemType.Material;
//         Debug.Log($"EItemType.Material 유효성: {validType.IsValid()}");
        
//         // 무효한 enum 값
//         var invalidType = unchecked((EItemType)999);
//         Debug.Log($"임의 값 999 유효성: {invalidType.IsValid()}");
        
//         // 모든 enum 값 순회
//         Debug.Log("모든 EItemType 값:");
//         foreach (EItemType type in System.Enum.GetValues(typeof(EItemType)))
//         {
//             if (type.IsValid())
//             {
//                 Debug.Log($"  - {type}: {(int)type}");
//             }
//         }
        
//         // 런타임 데이터에서 enum 사용
//         CmsManager.Initialize();
//         var item = CmsManager.GetItem(testItemId);
//         if (item != null && item.ItemType.IsValid())
//         {
//             Debug.Log($"아이템 {item.No}의 타입 '{item.ItemType}'은 유효함");
//         }
//         CmsManager.Clear();
//     }
    
//     /// <summary>
//     /// 예제 5: LINQ 쿼리
//     /// </summary>
//     void Example5_LinqQueries()
//     {
//         Debug.Log("\n[예제 5] LINQ 쿼리");
        
//         CmsManager.Initialize();
        
//         var allItems = CmsManager.GetAllItemRows();
        
//         // 복잡한 쿼리 예제
//         var query = from item in allItems
//                     where item.ItemType == EItemType.Material
//                     where item.ItemGrade == EItemGrade.Rare
//                     where item.MaxAmount > 10
//                     orderby item.No
//                     select new { item.No, item.Name, item.MaxAmount };
        
//         Debug.Log($"조건에 맞는 아이템 수: {query.Count()}");
//         foreach (var result in query.Take(5))
//         {
//             Debug.Log($"  - {result.No}: {result.Name} (최대 {result.MaxAmount}개)");
//         }
        
//         // 그룹화 예제
//         var groupedByType = allItems
//             .GroupBy(item => item.ItemType)
//             .Select(g => new { Type = g.Key, Count = g.Count() })
//             .OrderByDescending(x => x.Count);
        
//         Debug.Log("아이템 타입별 분포:");
//         foreach (var group in groupedByType)
//         {
//             Debug.Log($"  - {group.Type}: {group.Count}개");
//         }
        
//         CmsManager.Clear();
//     }
    
//     /// <summary>
//     /// 예제 6: 성능 패턴
//     /// </summary>
//     void Example6_PerformancePatterns()
//     {
//         Debug.Log("\n[예제 6] 성능 패턴");
        
//         CmsManager.Initialize();
        
//         // 패턴 1: 캐싱
//         Debug.Log("패턴 1: 자주 사용하는 데이터 캐싱");
//         var itemCache = CmsManager.GetAllItemRows().ToDictionary(item => item.No);
        
//         // 캐시에서 빠르게 조회
//         var startTime = System.DateTime.Now;
//         for (int i = 0; i < 1000; i++)
//         {
//             if (itemCache.TryGetValue(testItemId, out var cachedItem))
//             {
//                 // 캐시 히트
//             }
//         }
//         var cacheTime = System.DateTime.Now - startTime;
//         Debug.Log($"캐시 조회 1000번 시간: {cacheTime.TotalMilliseconds:F2}ms");
        
//         // 패턴 2: 사전 계산
//         Debug.Log("\n패턴 2: 사전 계산된 데이터 구조");
//         var itemsByGrade = CmsManager.GetAllItemRows()
//             .GroupBy(item => item.ItemGrade)
//             .ToDictionary(g => g.Key, g => g.ToList());
        
//         Debug.Log($"아이템 등급별 그룹 수: {itemsByGrade.Count}");
//         foreach (var grade in itemsByGrade.Keys)
//         {
//             Debug.Log($"  - {grade}: {itemsByGrade[grade].Count}개");
//         }
        
//         CmsManager.Clear();
//     }
    
//     /// <summary>
//     /// 예제 7: 에러 처리
//     /// </summary>
//     void Example7_ErrorHandling()
//     {
//         Debug.Log("\n[예제 7] 에러 처리");
        
//         try
//         {
//             // 시나리오 1: 초기화 전 접근
//             Debug.Log("시나리오 1: 초기화 전 접근 시도");
//             var item = CmsManager.GetItem(testItemId);
//             Debug.Log($"초기화 전 결과: {item?.Name ?? "null"}");
            
//             // 시나리오 2: 정상적인 사용
//             Debug.Log("\n시나리오 2: 정상적인 사용");
//             CmsManager.Initialize();
            
//             if (!CmsManager.IsInitialized)
//             {
//                 throw new System.Exception("CMS 초기화 실패");
//             }
            
//             var validItem = CmsManager.GetItem(testItemId);
//             if (validItem == null)
//             {
//                 Debug.LogWarning($"아이템 {testItemId}을 찾을 수 없음");
//             }
//             else
//             {
//                 Debug.Log($"아이템 찾음: {validItem.Name}");
//             }
            
//             // 시나리오 3: 존재하지 않는 데이터
//             Debug.Log("\n시나리오 3: 존재하지 않는 데이터 접근");
//             var invalidItem = CmsManager.GetItem(999999);
//             if (invalidItem == null || invalidItem.IsInvalid())
//             {
//                 Debug.Log("존재하지 않는 아이템 ID - 예상된 동작");
//             }
            
//             // 시나리오 4: Enum 검증 실패 처리
//             Debug.Log("\n시나리오 4: Enum 검증 실패 처리");
//             var invalidEnum = unchecked((EItemType)999);
//             if (!invalidEnum.IsValid())
//             {
//                 Debug.Log("무효한 enum 값 - 기본값으로 대체");
//                 invalidEnum = EItemType.None;
//             }
            
//             CmsManager.Clear();
//         }
//         catch (System.Exception ex)
//         {
//             Debug.LogError($"CMS 작업 중 오류: {ex.Message}");
//             Debug.LogError($"스택 트레이스: {ex.StackTrace}");
            
//             // 폴백 로직
//             Debug.Log("폴백 로직 실행");
//             ImplementFallbackLogic();
//         }
//     }
    
//     /// <summary>
//     /// 지연 초기화를 통한 아이템 조회
//     /// </summary>
//     CmsItemRow GetItemLazy(int itemId)
//     {
//         if (!CmsManager.IsInitialized)
//         {
//             CmsManager.Initialize();
//         }
        
//         return CmsManager.GetItem(itemId);
//     }
    
//     /// <summary>
//     /// 폴백 로직 구현
//     /// </summary>
//     void ImplementFallbackLogic()
//     {
//         Debug.Log("CMS 시스템 실패 시 폴백 로직 실행");
        
//         // 하드코딩된 기본 데이터
//         var fallbackItem = new CmsItemRow
//         {
//             No = testItemId,
//             Name = "기본 아이템",
//             ItemType = EItemType.None,
//             MaxAmount = 1
//         };
        
//         Debug.Log($"폴백 아이템 생성: {fallbackItem.Name}");
//     }
    
//     /// <summary>
//     /// 게임 내 실제 사용 예제: 인벤토리 시스템
//     /// </summary>
//     public class InventorySystem
//     {
//         private Dictionary<int, int> _inventory = new Dictionary<int, int>();
        
//         public void AddItem(int itemId, int amount)
//         {
//             // CMS에서 아이템 정보 조회
//             var itemInfo = CmsManager.GetItem(itemId);
//             if (itemInfo == null)
//             {
//                 Debug.LogError($"알 수 없는 아이템 ID: {itemId}");
//                 return;
//             }
            
//             // 최대 수량 검증 (MaxAmount는 long 타입)
//             if (_inventory.TryGetValue(itemId, out var currentAmount))
//             {
//                 var newAmount = currentAmount + amount;
//                 if (itemInfo.MaxAmount > 0 && newAmount > itemInfo.MaxAmount)
//                 {
//                     Debug.LogWarning($"아이템 {itemInfo.Name} 최대 수량 초과");
//                     newAmount = (int)itemInfo.MaxAmount; // long → int 변환
//                 }
//                 _inventory[itemId] = newAmount;
//             }
//             else
//             {
//                 // Mathf.Min은 float를 반환하므로 int로 변환
//                 var initialAmount = itemInfo.MaxAmount > 0 ? 
//                     System.Math.Min(amount, (int)itemInfo.MaxAmount) : amount;
//                 _inventory[itemId] = initialAmount;
//             }
            
//             Debug.Log($"아이템 추가: {itemInfo.Name} x{amount}");
//         }
        
//         public void UseItem(int itemId, int amount)
//         {
//             if (!_inventory.TryGetValue(itemId, out var currentAmount) || currentAmount < amount)
//             {
//                 Debug.LogError($"아이템 부족: {itemId}");
//                 return;
//             }
            
//             var itemInfo = CmsManager.GetItem(itemId);
//             if (itemInfo == null) return;
            
//             _inventory[itemId] = currentAmount - amount;
            
//             // 소비형 아이템인지 확인 (실제 데이터에 있는 타입으로 확인)
//             // 실제 데이터에는 Monster, Material 등의 타입이 있음
//             if (itemInfo.ItemType == EItemType.Monster || itemInfo.ItemType == EItemType.Material)
//             {
//                 Debug.Log($"아이템 사용: {itemInfo.Name} ({itemInfo.ItemType}) x{amount}");
//                 ApplyItemEffect(itemInfo);
//             }
//         }
        
//         void ApplyItemEffect(CmsItemRow item)
//         {
//             // 아이템 효과 적용 로직
//             Debug.Log($"아이템 효과 적용: {item.Name}");
//         }
//     }
    
//     /// <summary>
//     /// 게임 내 실제 사용 예제: 보상 시스템
//     /// </summary>
//     public class RewardSystem
//     {
//         public void GiveItemBox(int itemBoxId)
//         {
//             var itemBox = CmsManager.GetItemBox(itemBoxId);
//             if (itemBox == null)
//             {
//                 Debug.LogError($"알 수 없는 아이템 박스 ID: {itemBoxId}");
//                 return;
//             }
            
//             Debug.Log($"아이템 박스 획득: ItemBox {itemBox.No}");
//             Debug.Log($"  Exchange Ratio: {itemBox.ExchangeRatio}");
            
//             // 박스 내 모든 아이템 지급 (ItemNo 리스트 사용)
//             if (itemBox.ItemNo != null)
//             {
//                 foreach (var itemId in itemBox.ItemNo)
//                 {
//                     var item = CmsManager.GetItem(itemId);
//                     if (item != null)
//                     {
//                         Debug.Log($"  - {item.Name}");
//                         // 실제 지급 로직 구현
//                     }
//                 }
//             }
            
//             // 교환 아이템도 처리 (ExchangeItemNo 리스트)
//             if (itemBox.ExchangeItemNo != null)
//             {
//                 foreach (var exchangeItemId in itemBox.ExchangeItemNo)
//                 {
//                     var exchangeItem = CmsManager.GetItem(exchangeItemId);
//                     if (exchangeItem != null)
//                     {
//                         Debug.Log($"  - 교환 아이템: {exchangeItem.Name}");
//                     }
//                 }
//             }
//         }
//     }
// }

// /// <summary>
// /// CMS 시스템을 편리하게 사용하기 위한 유틸리티 클래스
// /// </summary>
// public static class CmsUtilities
// {
//     /// <summary>
//     /// 안전하게 아이템 조회 (초기화 자동 처리)
//     /// </summary>
//     public static CmsItemRow GetItemSafe(int itemId)
//     {
//         EnsureCmsInitialized();
//         return CmsManager.GetItem(itemId);
//     }
    
//     /// <summary>
//     /// 아이템 이름 조회 (없으면 ID 반환)
//     /// </summary>
//     public static string GetItemName(int itemId)
//     {
//         var item = GetItemSafe(itemId);
//         return item?.Name ?? $"Item_{itemId}";
//     }
    
//     /// <summary>
//     /// 특정 타입의 모든 아이템 조회
//     /// </summary>
//     public static CmsItemRow[] GetItemsByType(EItemType type)
//     {
//         EnsureCmsInitialized();
//         return CmsManager.GetAllItemRows()
//             .Where(item => item.ItemType == type)
//             .ToArray();
//     }
    
//     /// <summary>
//     /// 특정 등급 이상의 아이템 조회
//     /// </summary>
//     public static CmsItemRow[] GetItemsByMinGrade(EItemGrade minGrade)
//     {
//         EnsureCmsInitialized();
//         return CmsManager.GetAllItemRows()
//             .Where(item => item.ItemGrade >= minGrade)
//             .ToArray();
//     }
    
//     /// <summary>
//     /// CMS 시스템 초기화 보장
//     /// </summary>
//     private static void EnsureCmsInitialized()
//     {
//         if (!CmsManager.IsInitialized)
//         {
//             CmsManager.Initialize();
            
//             if (!CmsManager.IsInitialized)
//             {
//                 throw new System.InvalidOperationException("CMS 시스템 초기화 실패");
//             }
//         }
//     }
    
//     /// <summary>
//     /// 디버그 정보 출력
//     /// </summary>
//     public static void PrintDebugInfo()
//     {
//         Debug.Log("=== CMS 시스템 디버그 정보 ===");
//         Debug.Log($"초기화 상태: {CmsManager.IsInitialized}");
        
//         if (CmsManager.IsInitialized)
//         {
//             var items = CmsManager.GetAllItemRows();
//             var boxes = CmsManager.GetAllItemBoxRows();
            
//             Debug.Log($"아이템 수: {items.Count()}");
//             Debug.Log($"아이템 박스 수: {boxes.Count()}");
            
//             // 타입별 통계
//             var typeStats = items
//                 .GroupBy(item => item.ItemType)
//                 .Select(g => new { Type = g.Key, Count = g.Count() })
//                 .OrderByDescending(x => x.Count);
            
//             Debug.Log("아이템 타입별 통계:");
//             foreach (var stat in typeStats)
//             {
//                 Debug.Log($"  - {stat.Type}: {stat.Count}개");
//             }
//         }
//     }
// }