namespace FS1.Backend.Local
{
    /// <summary>
    /// 교역 시세의 시간 회복(평균회귀) 튜닝 상수 — localbackend 전용.
    ///
    /// go server는 cvar(<c>tradePricePercent</c>, fsnotify 핫리로드)로 같은 값을 런타임 조정하지만,
    /// localbackend(스팀 단일 플레이어)는 라이브 리로드가 없어 컴파일 타임 const로만 둔다.
    /// SERVER-PARITY (INTENTIONAL DIVERGENCE): 저장/조정 방식만 다르고 회복 공식(formula)은 미러.
    /// 기본값은 go <c>go/lobbyd/config/default_cvar.yml</c> 의 <c>tradePricePercent</c> 와 동일하게 유지할 것.
    ///
    /// 선택된 설계: 안정도=선형+시너지 / 동접 배수=기울기+클램프 / 당기는 방식=확률 편향.
    /// 항구별 입력은 여기 상수가 아니라 CMS/런타임 상태에 있다:
    /// 시세 밴드=Goods.Upper/LowerLimitPricePercent, TradePower=Port.TradePower, 상업 레벨=런타임(phase 5).
    /// </summary>
    public static class LocalTradePricePercentCvar
    {
        // 시간워크 재계산 cron — realmd(go) 전용. localbackend는 cron이 없고 로그인 catch-up으로 진행하므로
        // 이 값은 실제로 쓰이지 않으며, go cvar `tradePricePercent.recomputeCron`과의 미러/참조용으로만 둔다.
        public const string RecomputeCron = "0 * * * *";
        public const int TimeRatio = 5;          // 한 틱 랜덤 충격(noise) 기본 크기 S
        public const int CommerceWeight = 60;    // 안정도: 상업레벨 비중 (TradePowerWeight와 비율)
        public const int TradePowerWeight = 40;  // 안정도: TradePower 비중
        public const int SynLinWeight = 70;      // 안정도: 선형항 비중 (SynSynWeight와 합으로 정규화)
        public const int SynSynWeight = 30;      // 안정도: 시너지(곱)항 비중
        public const int CcuBase = 1000;         // 동접 배수 기준 인원 (이 값이면 ×1.0; localbackend는 단일 플레이어라 사실상 항상 기준)
        public const int CcuSlopeBp = 10000;     // 동접 민감도 (bp; 10000=기준대비 변화율 1:1)
        public const int CcuMinFactorBp = 5000;  // 동접 배수 하한 (bp; 5000=×0.5)
        public const int CcuMaxFactorBp = 20000; // 동접 배수 상한 (bp; 20000=×2.0)
        public const int ProbBase = 55;          // 확률편향: 100쪽 기본 확률(%)
        public const int ProbDistDiv = 2;        // 확률편향: |편차| 나눔값 (상한 포화 방지)
        public const int ProbPortBonus = 30;     // 확률편향: 안정도·동접 확률 보너스 최대(%p)
        public const int ProbPCap = 92;          // 확률편향: 100쪽 확률 상한(%)
        public const int ProbStepAsym = 4000;    // 확률편향: 이동량 비대칭 기준(bp)
        public const int ProbAsymCapBp = 9000;   // 확률편향: 이동량 비대칭 상한(bp; away 음수 방지)
    }
}
