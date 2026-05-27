using System.Collections.Generic;
using System.Linq;
using FS1.Cms;
using FS1.Core.Base;
using FS1.Models;
using FS1.Network;

namespace FS1.ViewModels.Main
{
    public sealed class ProductionPopupViewModel : ViewModelBase
    {
        public sealed class RecipeModel
        {
            public string ProductName { get; }
            public int ProductAmount { get; }
            public int DurationSec { get; }
            public List<(string Name, int Amount)> Materials { get; }

            /// <summary>
            /// Builds a recipe card from a CMS Production row.
            /// Multi-product recipes join all product names with ", ".
            /// </summary>
            public RecipeModel(CmsProductionRow production)
            {
                DurationSec = production.DurationSec;
                Materials = new List<(string, int)>();

                // Product name: join all product item names for multi-output recipes.
                if (production.ProductItemNosRows != null && production.ProductItemNosRows.Count > 0)
                {
                    var names = new List<string>(production.ProductItemNosRows.Count);
                    foreach (CmsItemRow item in production.ProductItemNosRows)
                    {
                        names.Add(item?.Name ?? string.Empty);
                    }
                    ProductName = string.Join(", ", names);
                }
                else
                {
                    ProductName = string.Empty;
                }

                // Product amount: sum all output amounts.
                int totalAmount = 0;
                if (production.ProductAmounts != null)
                {
                    foreach (int amt in production.ProductAmounts)
                    {
                        totalAmount += amt;
                    }
                }
                ProductAmount = totalAmount;

                // Material inputs.
                if (production.MaterialItemNosRows == null)
                {
                    return;
                }

                int rowCount = production.MaterialItemNosRows.Count;
                int amountCount = production.MaterialItemAmounts?.Count ?? 0;
                for (int i = 0; i < rowCount; i++)
                {
                    string name = production.MaterialItemNosRows[i]?.Name ?? string.Empty;
                    int amount = i < amountCount ? production.MaterialItemAmounts[i] : 0;
                    Materials.Add((name, amount));
                }
            }
        }

        public readonly struct CompanionStub
        {
            public string Name { get; }
            public string Buff { get; }
            public string Rarity { get; }
            public string Icon { get; }

            public CompanionStub(string name, string buff, string rarity, string icon)
            {
                Name = name;
                Buff = buff;
                Rarity = rarity;
                Icon = icon;
            }
        }

        public readonly struct RecipeStub
        {
            public string Name { get; }
            public string Icon { get; }
            public int DurationSec { get; }

            public RecipeStub(string name, string icon, int durationSec)
            {
                Name = name;
                Icon = icon;
                DurationSec = durationSec;
            }
        }

        // Companion data temporarily mocked until CMS schema is added.
        public static readonly IReadOnlyList<CompanionStub> Companions = new[]
        {
            new CompanionStub("마리아",   "⚡ 생산 속도 +20%", "RARE",   "🧑‍🌾"),
            new CompanionStub("페드로",   "🍀 재료 소모 −10%", "EPIC",   "👨‍🍳"),
            new CompanionStub("엘레나",   "📦 생산량 +15%",    "RARE",   "👩‍🔬"),
            new CompanionStub("토마스",   "⭐ 품질 확률 +5%",  "COMMON", "🧔"),
            new CompanionStub("루시아",   "🌟 경험치 +25%",    "EPIC",   "👒"),
            new CompanionStub("에드워드", "💰 판매가 +8%",     "RARE",   "🧙"),
            new CompanionStub("이사벨",   "🔥 생산 확률 +3%",  "EPIC",   "👩‍🍳"),
        };

        // Extra recipe samples shown until a real recipe catalog flow lands.
        public static readonly IReadOnlyList<RecipeStub> ExtraRecipes = new[]
        {
            new RecipeStub("숙성 위스키", "🥃", 2700),
            new RecipeStub("진저 코디얼", "🍸", 1200),
            new RecipeStub("허브 리큐르", "🧴", 1800),
        };

        public string FacilityName { get; private set; }
        public EFacilityState State { get; private set; }
        public List<RecipeModel> Recipes { get; private set; }

        public void Initialize(FacilityId facilityId, IFacilityStore store, ICmsProvider cms)
        {
            Facility serverFacility = store.Facilities.FirstOrDefault(f => f.Id == facilityId);
            if (serverFacility == null)
            {
                FacilityName = string.Empty;
                Recipes = new List<RecipeModel>();
                return;
            }
            CmsFacilityRow cmsRow = cms.GetFacility(serverFacility.No);
            FacilityName = cmsRow?.ItemNoRow?.Name ?? string.Empty;
            State = serverFacility.State;
            Recipes = cmsRow?.ProductionNoRows != null
                ? cmsRow.ProductionNoRows.Select(p => new RecipeModel(p)).ToList()
                : new List<RecipeModel>();
        }

        public override void Dispose()
        {
        }
    }
}
