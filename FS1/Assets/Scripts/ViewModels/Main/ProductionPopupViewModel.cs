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

            public RecipeModel(CmsGoodsRow goods)
            {
                ProductName = goods.ProductItemNoRow?.Name ?? string.Empty;
                ProductAmount = goods.ProductAmount;
                DurationSec = goods.DurationSec;
                Materials = new List<(string, int)>();

                if (goods.MaterialItemNosRows == null)
                {
                    return;
                }

                int rowCount = goods.MaterialItemNosRows.Count;
                int amountCount = goods.MaterialItemAmounts?.Count ?? 0;
                for (int i = 0; i < rowCount; i++)
                {
                    string name = goods.MaterialItemNosRows[i]?.Name ?? string.Empty;
                    int amount = i < amountCount ? goods.MaterialItemAmounts[i] : 0;
                    Materials.Add((name, amount));
                }
            }
        }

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
            Recipes = cmsRow?.GoodsNoRows != null
                ? cmsRow.GoodsNoRows.Select(g => new RecipeModel(g)).ToList()
                : new List<RecipeModel>();
        }

        public override void Dispose()
        {
        }
    }
}
