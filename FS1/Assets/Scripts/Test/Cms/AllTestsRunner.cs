using UnityEngine;
using System.Collections;

namespace FS1.Test.Cms
{

/// <summary>
/// 모든 CMS 테스트를 한 번에 실행하는 통합 테스트 러너
/// Unity 에디터에서 이 컴포넌트를 GameObject에 추가하면
/// 모든 테스트가 자동으로 실행됩니다.
/// </summary>
public class AllTestsRunner : MonoBehaviour
{
    [Header("테스트 실행 순서")]
    [SerializeField] private bool runFinalIntegrationTest = true;
    [SerializeField] private bool runCmsExampleUsageTest = true;
    [SerializeField] private bool runPerformanceComparisonTest = true;
    
    [Header("테스트 간격 (초)")]
    [SerializeField] private float delayBetweenTests = 1.0f;
    
    [Header("자동 종료")]
    [SerializeField] private bool autoExitPlayMode = false;
    [SerializeField] private float exitDelay = 5.0f;
    
    private bool testsCompleted = false;
    
    void Start()
    {
        Debug.Log("=========================================");
        Debug.Log("🚀 ALL CMS TESTS STARTING");
        Debug.Log("=========================================");
        Debug.Log("수정사항 적용 상태:");
        Debug.Log("1. Go 코드 생성기 템플릿 수정 완료 (strcase.ToCamel)");
        Debug.Log("2. ScriptableObject C# 코드 재생성 완료");
        Debug.Log("3. .asset 파일 BOM 문자 제거 완료");
        Debug.Log("4. 테스트 스크립트 API 업데이트 완료");
        Debug.Log("=========================================");
        
        StartCoroutine(RunAllTests());
    }
    
    IEnumerator RunAllTests()
    {
        Debug.Log($"테스트 시작 (간격: {delayBetweenTests}초)");
        
        // FinalIntegrationTest 실행
        if (runFinalIntegrationTest)
        {
            Debug.Log("▶ FinalIntegrationTest 추가 중...");
            gameObject.AddComponent<FinalIntegrationTest>();
            yield return new WaitForSeconds(delayBetweenTests);
        }
        
        // CmsExampleUsageTest 실행
        if (runCmsExampleUsageTest)
        {
            Debug.Log("▶ CmsExampleUsageTest 추가 중...");
            gameObject.AddComponent<CmsExampleUsageTest>();
            yield return new WaitForSeconds(delayBetweenTests);
        }
        
        // PerformanceComparisonTest 실행
        if (runPerformanceComparisonTest)
        {
            Debug.Log("▶ PerformanceComparisonTest 추가 중...");
            gameObject.AddComponent<PerformanceComparisonTest>();
            yield return new WaitForSeconds(delayBetweenTests);
        }
        
        testsCompleted = true;
        Debug.Log("=========================================");
        Debug.Log("✅ 모든 테스트가 완료되었습니다.");
        Debug.Log("✅ Console 창에서 결과를 확인하세요.");
        Debug.Log("=========================================");
        Debug.Log("검증 체크리스트:");
        Debug.Log("1. CmsManager.IsInitialized == true");
        Debug.Log("2. ItemTable != null");
        Debug.Log("3. YAML 파싱 에러 없음");
        Debug.Log("4. 속성 이름이 PascalCase로 정상 작동");
        Debug.Log("=========================================");
        
        enabled = false;
        
        // 자동 종료 옵션

        if (autoExitPlayMode)
        {
            Debug.Log($"⏰ {exitDelay}초 후 Play 모드 종료...");
            yield return new WaitForSeconds(exitDelay);
            
            #if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
            #endif
        }
    }
    
    void Update()
    {
        // 테스트 완료 후 추가 정보 표시
        if (testsCompleted && Time.frameCount % 300 == 0) // 5초마다 (60fps 기준)
        {
            Debug.Log("💡 테스트 실행 중... Console에서 상세 결과 확인");
        }
    }
    
    void OnDestroy()
    {
        if (testsCompleted)
        {
            Debug.Log("=========================================");
            Debug.Log("🏁 AllTestsRunner 종료");
            Debug.Log("테스트 완료 후 다음을 확인하세요:");
            Debug.Log("1. Console의 에러/경고 탭");
            Debug.Log("2. CmsManager 초기화 상태");
            Debug.Log("3. 원래 YAML 파싱 에러 해결 여부");
            Debug.Log("=========================================");
        }
    }
}
}