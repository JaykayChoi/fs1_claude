#if FS1_INCLUDE_LOCALBACKEND
using Cysharp.Threading.Tasks;

namespace FS1.Backend.Local
{
    // The 총독 trade-tax WRITER for the localbackend — the byte-mirror of the go server's
    // genv.TradeWorldStore.SetTaxPermille (genv/trade.go). The CLAMP semantics are identical; change both
    // sides if either moves. (No change-both link anchor here: genv is the un-anchored DB/Model tier
    // per LOCALBACKEND.md — this is a descriptive pointer only, not a checker-linked anchor.)
    // It clamps the value to [0, MaxTaxPermille] at WRITE time, mutates
    // the in-memory Secure* LocalTradeTaxModel, and write-through's the whole port->permille blob to the
    // SQLite redis table (LocalTradeTaxDatabase), exactly as the go writer clamps + HSets the Redis
    // hash. Reads stay unchanged (LocalTradeTaxModel.GetTaxPermille still floors negatives).
    //
    // There is NO in-game caller yet (no 총독 UI/route in scope — the same as the go side, which ships
    // the writer + clamp before any setter is wired). It exists so the moment a setter IS wired it
    // cannot store an overflow-inducing or negative tax. Exercised via RunLocalTradeTests.
    //
    // SERVER-PARITY (INTENTIONAL DIVERGENCE) — storage: the go writer HSets persistent Redis; this
    // writes the in-memory Secure* model + the SQLite redis table (the shared 시세/tax storage
    // divergence — see STEAM_BUILD_MODE.md § Trade 시세). The CLAMP semantics are byte-identical.
    public sealed class LocalTradeTaxWriter
    {
        // The WRITE-TIME upper clamp for the 총독 trade tax (천분율) — the SAME cap value as go
        // genv.MaxTaxPermille (1_000_000 == 100,000%). Reads only floor NEGATIVES (a discount/bonus is
        // the dangerous direction); the writer must ALSO bound the TOP so the customs/buyTotal int64
        // (C# long) math cannot overflow at an absurd permille. The cap's job is overflow safety, NOT a
        // gameplay limit (a future 총독 UI should impose its own sane range). With (1000 + tax) <=
        // ~1.001e6 and realistic preTax << 9.2e12, buyTotal stays well inside long.
        public const int MaxTaxPermille = 1_000_000;

        private readonly LocalTradeTaxModel taxModel;
        private readonly ILocalTradeTaxDatabase taxDb;

        public LocalTradeTaxWriter(LocalTradeTaxModel taxModel, ILocalTradeTaxDatabase taxDb)
        {
            this.taxModel = taxModel;
            this.taxDb = taxDb;
        }

        // Sets one port's 총독 trade tax (천분율), clamping to [0, MaxTaxPermille] at write time: a
        // negative is meaningless (reads already floor negatives to 0) and the upper clamp bounds the
        // customs/buyTotal overflow math. Mutates the in-memory Secure* model, then write-through's the
        // whole port->permille map to the redis table. Mirror of go SetTaxPermille (clamp + HSet).
        public async UniTask SetTaxPermilleAsync(int portNo, int permille)
        {
            int clamped = permille;
            if (clamped < 0)
            {
                clamped = 0;
            }
            else if (clamped > MaxTaxPermille)
            {
                clamped = MaxTaxPermille;
            }

            taxModel.SetTaxPermille(portNo, clamped);
            await taxDb.SaveTaxPermillesAsync(taxModel.Snapshot());
        }
    }
}
#endif
