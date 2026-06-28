namespace FS1.Backend.Local
{
    /// <summary>
    /// 교역 시세의 거래량 즉시 반영(trade impact, phase 4) 튜닝 상수 — localbackend 전용.
    ///
    /// go server는 cvar(<c>tradeImpact</c>, fsnotify 핫리로드)로 같은 값을 런타임 조정하지만,
    /// localbackend(스팀 단일 플레이어)는 라이브 리로드가 없어 컴파일 타임 const로만 둔다.
    /// SERVER-PARITY (INTENTIONAL DIVERGENCE): 저장/조정 방식만 다르고 충격 공식(formula)은 미러.
    /// 기본값은 go <c>go/lobbyd/config/default_cvar.yml</c> 의 <c>tradeImpact</c> 와 동일하게 유지할 것.
    ///
    /// 발전도/동접 계산은 phase-2 <see cref="LocalTradePricePercentCvar"/> 의 상수(CommerceWeight/
    /// TradePowerWeight/SynLinWeight/SynSynWeight, CcuBase/CcuSlopeBp/CcuMin/MaxFactorBp)를 그대로
    /// 재사용한다. 여기에는 impact 고유 상수만 둔다. 선택된 설계: 발전도완화=가중 / 본식=거래대금 /
    /// 거래량 곡선=로그 / 위치감쇠=밴드 가장자리. 항구별 입력은 CMS/런타임:
    /// basePrice=Goods.BasePrice, 시세 밴드=Goods.Upper/LowerLimitPricePercent, TradePower=Port.TradePower.
    /// </summary>
    public static class LocalTradeImpactCvar
    {
        public const int DevSpreadBp = 30000;       // 발전도 안정화 폭 (bp; stability 1000일 때 devBp=10000+이 값)
        public const int DevImpactWeightBp = 7000;  // 발전도 가중완화 (bp; 10000=완화없음, 작을수록 발전도 영향 약화)
        public const int VolBp = 10000;             // 거래량 민감도 (bp; 본식 분자 계수)
        public const int CoinDepth = 100000;        // 거래대금 깊이 (본식 분모 스케일; 클수록 충격 작아짐; >=1)
        public const int EdgeStartPercent = 20;     // 밴드 가장자리 감쇠 시작 여유 (%p; 남은 room이 이 값 미만이면 비례 감쇠; >=1)
        public const int ShapeScale = 5;            // 로그 곡선 스케일 (%p; 이 값 아래선 ~선형, 위로 갈수록 완만; >=1)
    }
}
