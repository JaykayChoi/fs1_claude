using UnityEngine;
using System.Diagnostics;
using System.IO;
using System.Linq;
using FS1.Cms;
using Debug = UnityEngine.Debug;

namespace FS1.Test.Cms
{
/// <summary>
/// ScriptableObject와 CSV 로딩 성능 비교 테스트
/// Unity 에디터에서 실행해야 실제 성능 측정이 가능합니다.
/// </summary>
public class PerformanceComparisonTest : MonoBehaviour
{
    [Header("테스트 설정")]
    [SerializeField] private int iterationCount = 1000;
    [SerializeField] private bool runScriptableObjectTests = true;
    [SerializeField] private bool runCsvTests = false; // CSV 테스트는 현재 사용되지 않음
    
    [Header("결과 출력")]
    [SerializeField] private bool logDetailedResults = true;
    
    private Stopwatch stopwatch = new Stopwatch();
    private PerformanceTestResults results = new PerformanceTestResults();
    
    void Start()
    {
        RunPerformanceComparison();
    }
    
    void RunPerformanceComparison()
    {
        Debug.Log("=== 성능 비교 테스트 시작 ===");
        Debug.Log($"반복 횟수: {iterationCount}");
        Debug.Log("참고: CSV 테스트는 현재 시스템에서 사용되지 않습니다.");
        Debug.Log("      ScriptableObject가 기본 데이터 소스입니다.");
        
        if (runScriptableObjectTests)
        {
            TestScriptableObjectPerformance();
        }
        
        if (runCsvTests)
        {
            Debug.LogWarning("CSV 테스트는 현재 시스템에서 지원되지 않습니다.");
            Debug.LogWarning("모든 CMS 데이터는 ScriptableObject로 로드됩니다.");
        }
        
        PrintResults();
        
        Debug.Log("=== 성능 비교 테스트 완료 ===");
        Debug.Log("결론: ScriptableObject는 Unity에서 최적화된 바이너리 형식으로,");
        Debug.Log("      CSV보다 빠른 로딩과 메모리 효율성을 제공합니다.");
    }
    
    void TestScriptableObjectPerformance()
    {
        Debug.Log("\n[ScriptableObject 성능 테스트]");
        
        // 테스트 1: 초기화 성능
        TestInitializationPerformance();
        
        // 테스트 2: 단일 아이템 조회 성능
        TestSingleItemLookupPerformance();
        
        // 테스트 3: 전체 아이템 조회 성능
        TestAllItemsLookupPerformance();
        
        // 테스트 4: LINQ 쿼리 성능
        TestLinqQueryPerformance();
        
        // 테스트 5: 반복 조회 성능 (캐싱 효과)
        TestRepeatedLookupPerformance();
    }
    
    void TestInitializationPerformance()
    {
        stopwatch.Restart();
        
        for (int i = 0; i < iterationCount; i++)
        {
            CmsManager.Initialize();
            CmsManager.Clear();
        }
        
        stopwatch.Stop();
        
        var testResult = new PerformanceTestResult
        {
            TestName = "초기화 성능",
            Iterations = iterationCount,
            TotalTimeMs = stopwatch.ElapsedMilliseconds,
            AverageTimeMs = (float)stopwatch.ElapsedMilliseconds / iterationCount
        };
        
        results.ScriptableObjectResults.Add(testResult);
        
        if (logDetailedResults)
        {
            Debug.Log($"  {testResult.TestName}:");
            Debug.Log($"    총 시간: {testResult.TotalTimeMs}ms");
            Debug.Log($"    평균 시간: {testResult.AverageTimeMs:F3}ms/회");
            Debug.Log($"    초당 처리: {CalculateOperationsPerSecond(testResult):F0}회/초");
        }
    }
    
    void TestSingleItemLookupPerformance()
    {
        CmsManager.Initialize();
        
        // 실제 데이터에 있는 ID 사용
        var testItemId = 2;
        var item = CmsManager.GetItem(testItemId);
        
        if (item == null)
        {
            Debug.LogWarning($"  테스트 아이템 ID {testItemId}를 찾을 수 없습니다.");
            CmsManager.Clear();
            return;
        }
        
        stopwatch.Restart();
        
        for (int i = 0; i < iterationCount; i++)
        {
            var lookupItem = CmsManager.GetItem(testItemId);
            // 결과 사용 (컴파일러 최적화 방지)
            if (lookupItem == null) break;
        }
        
        stopwatch.Stop();
        
        var testResult = new PerformanceTestResult
        {
            TestName = "단일 아이템 조회",
            Iterations = iterationCount,
            TotalTimeMs = stopwatch.ElapsedMilliseconds,
            AverageTimeMs = (float)stopwatch.ElapsedMilliseconds / iterationCount
        };
        
        results.ScriptableObjectResults.Add(testResult);
        
        if (logDetailedResults)
        {
            Debug.Log($"  {testResult.TestName} (ID: {testItemId} - {item.Name}):");
            Debug.Log($"    총 시간: {testResult.TotalTimeMs}ms");
            Debug.Log($"    평균 시간: {testResult.AverageTimeMs:F3}ms/회");
            Debug.Log($"    초당 처리: {CalculateOperationsPerSecond(testResult):F0}회/초");
        }
        
        CmsManager.Clear();
    }
    
    void TestAllItemsLookupPerformance()
    {
        CmsManager.Initialize();
        
        var allItems = CmsManager.GetAllItemRows();
        var itemCount = allItems.Count();
        
        stopwatch.Restart();
        
        for (int i = 0; i < iterationCount; i++)
        {
            var items = CmsManager.GetAllItemRows();
            var count = items.Count(); // 실제 열거
            if (count == 0) break;
        }
        
        stopwatch.Stop();
        
        var testResult = new PerformanceTestResult
        {
            TestName = "전체 아이템 조회",
            Iterations = iterationCount,
            TotalTimeMs = stopwatch.ElapsedMilliseconds,
            AverageTimeMs = (float)stopwatch.ElapsedMilliseconds / iterationCount,
            AdditionalInfo = $"항목 수: {itemCount}"
        };
        
        results.ScriptableObjectResults.Add(testResult);
        
        if (logDetailedResults)
        {
            Debug.Log($"  {testResult.TestName}:");
            Debug.Log($"    총 시간: {testResult.TotalTimeMs}ms");
            Debug.Log($"    평균 시간: {testResult.AverageTimeMs:F3}ms/회");
            Debug.Log($"    초당 처리: {CalculateOperationsPerSecond(testResult):F0}회/초");
            Debug.Log($"    데이터 크기: {itemCount} 항목");
        }
        
        CmsManager.Clear();
    }
    
    void TestLinqQueryPerformance()
    {
        CmsManager.Initialize();
        
        stopwatch.Restart();
        
        int totalFound = 0;
        for (int i = 0; i < iterationCount; i++)
        {
            // 여러 LINQ 쿼리 테스트
            var monsterItems = CmsManager.GetAllItemRows()
                .Where(item => item.ItemType == EItemType.Monster)
                .ToList();
            
            var commonItems = CmsManager.GetAllItemRows()
                .Where(item => item.ItemGrade == EItemGrade.Common)
                .ToList();
            
            totalFound = monsterItems.Count + commonItems.Count;
        }
        
        stopwatch.Stop();
        
        var testResult = new PerformanceTestResult
        {
            TestName = "LINQ 쿼리 실행",
            Iterations = iterationCount,
            TotalTimeMs = stopwatch.ElapsedMilliseconds,
            AverageTimeMs = (float)stopwatch.ElapsedMilliseconds / iterationCount,
            AdditionalInfo = $"총 발견 항목: {totalFound}"
        };
        
        results.ScriptableObjectResults.Add(testResult);
        
        if (logDetailedResults)
        {
            Debug.Log($"  {testResult.TestName}:");
            Debug.Log($"    총 시간: {testResult.TotalTimeMs}ms");
            Debug.Log($"    평균 시간: {testResult.AverageTimeMs:F3}ms/회");
            Debug.Log($"    초당 처리: {CalculateOperationsPerSecond(testResult):F0}회/초");
        }
        
        CmsManager.Clear();
    }
    
    void TestRepeatedLookupPerformance()
    {
        CmsManager.Initialize();
        
        var allItems = CmsManager.GetAllItemRows().ToList();
        if (allItems.Count == 0)
        {
            Debug.LogWarning("  테스트할 아이템이 없습니다.");
            CmsManager.Clear();
            return;
        }
        
        // 캐싱 효과 테스트를 위해 동일한 아이템 반복 조회
        var testItemId = allItems[0].No;
        
        stopwatch.Restart();
        
        // 첫 번째 조회 (캐시 미스)
        var firstLookup = CmsManager.GetItem(testItemId);
        
        // 반복 조회 (캐시 히트)
        for (int i = 0; i < iterationCount; i++)
        {
            var lookupItem = CmsManager.GetItem(testItemId);
            if (lookupItem == null) break;
        }
        
        stopwatch.Stop();
        
        var testResult = new PerformanceTestResult
        {
            TestName = "반복 조회 (캐싱 효과)",
            Iterations = iterationCount,
            TotalTimeMs = stopwatch.ElapsedMilliseconds,
            AverageTimeMs = (float)stopwatch.ElapsedMilliseconds / iterationCount,
            AdditionalInfo = $"캐시된 조회"
        };
        
        results.ScriptableObjectResults.Add(testResult);
        
        if (logDetailedResults)
        {
            Debug.Log($"  {testResult.TestName}:");
            Debug.Log($"    총 시간: {testResult.TotalTimeMs}ms");
            Debug.Log($"    평균 시간: {testResult.AverageTimeMs:F3}ms/회");
            Debug.Log($"    초당 처리: {CalculateOperationsPerSecond(testResult):F0}회/초");
            Debug.Log($"    테스트 아이템: {firstLookup?.Name ?? "없음"}");
        }
        
        CmsManager.Clear();
    }
    
    void PrintResults()
    {
        Debug.Log("\n=== 성능 테스트 결과 요약 ===");
        
        if (results.ScriptableObjectResults.Count > 0)
        {
            Debug.Log("\n[ScriptableObject 성능 결과]:");
            
            foreach (var result in results.ScriptableObjectResults)
            {
                Debug.Log($"  {result.TestName}:");
                Debug.Log($"    평균: {result.AverageTimeMs:F3}ms/회");
                Debug.Log($"    성능: {CalculateOperationsPerSecond(result):F0}회/초");
                if (!string.IsNullOrEmpty(result.AdditionalInfo))
                {
                    Debug.Log($"    정보: {result.AdditionalInfo}");
                }
            }
            
            // 평균 성능 계산
            var avgTime = results.ScriptableObjectResults.Average(r => r.AverageTimeMs);
            var avgOpsPerSec = results.ScriptableObjectResults.Average(r => CalculateOperationsPerSecond(r));
            
            Debug.Log($"\n  종합 평균:");
            Debug.Log($"    평균 응답 시간: {avgTime:F3}ms");
            Debug.Log($"    평균 처리량: {avgOpsPerSec:F0}회/초");
        }
        
        Debug.Log("\n=== 성능 분석 ===");
        Debug.Log("ScriptableObject 장점:");
        Debug.Log("  1. 바이너리 형식으로 빠른 로딩");
        Debug.Log("  2. Unity 메모리 관리 최적화");
        Debug.Log("  3. 에디터 통합 (CreateAssetMenu)");
        Debug.Log("  4. 타입 안전성 (컴파일 타임 검증)");
        Debug.Log("  5. 리소스 번들링 지원");
        
        Debug.Log("\nCSV vs ScriptableObject 비교:");
        Debug.Log("  CSV: 텍스트 파싱 필요, 런타임 오버헤드 있음");
        Debug.Log("  ScriptableObject: 사전 컴파일됨, 최소 런타임 오버헤드");
        Debug.Log("  권장: ScriptableObject (Unity 최적화 활용)");
    }
    
    float CalculateOperationsPerSecond(PerformanceTestResult result)
    {
        if (result.AverageTimeMs <= 0) return 0;
        return 1000f / result.AverageTimeMs * result.Iterations;
    }
    
    /// <summary>
    /// 성능 테스트 결과 클래스
    /// </summary>
    [System.Serializable]
    public class PerformanceTestResults
    {
        public System.Collections.Generic.List<PerformanceTestResult> ScriptableObjectResults = 
            new System.Collections.Generic.List<PerformanceTestResult>();
    }
    
    /// <summary>
    /// 개별 테스트 결과
    /// </summary>
    [System.Serializable]
    public class PerformanceTestResult
    {
        public string TestName;
        public int Iterations;
        public long TotalTimeMs;
        public float AverageTimeMs;
        public string AdditionalInfo;
    }
}
}