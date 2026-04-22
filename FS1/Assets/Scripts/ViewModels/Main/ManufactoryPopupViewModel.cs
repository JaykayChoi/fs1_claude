using System.Collections.Generic;
using System.Linq;
using FS1.Cms;
using FS1.Core.Base;
using FS1.Models;
using FS1.Network;

namespace FS1.ViewModels.Main
{
    public sealed class ManufactoryPopupViewModel : ViewModelBase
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
                Materials = new List<(string, int)>(goods.MaterialItemNosRows.Count);
                for (int i = 0; i < goods.MaterialItemNosRows.Count; i++)
                {
                    string name = i < goods.MaterialItemNosRows.Count
                        ? (goods.MaterialItemNosRows[i]?.Name ?? string.Empty)
                        : string.Empty;
                    int amount = i < goods.MaterialItemAmounts.Count
                        ? goods.MaterialItemAmounts[i]
                        : 0;
                    Materials.Add((name, amount));
                }
            }
        }

        public string FacilityName { get; private set; }
        public EFacilityState State { get; private set; }
        public List<RecipeModel> Recipes { get; private set; }

        public void Initialize(FacilityId facilityId, FacilityStore store, ICmsProvider cms)
        {
            Facility serverFacility = store.Facilities.Find(f => f.Id == facilityId);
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
