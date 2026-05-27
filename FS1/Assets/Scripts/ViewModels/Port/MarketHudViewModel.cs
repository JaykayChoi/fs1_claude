using System.Collections.Generic;
using FS1.Cms;
using FS1.Core.Base;
using FS1.Models.Application;

namespace FS1.ViewModels.Port
{
    // Trade HUD ViewModel — provides the current port's market items to the
    // View. Reads the active port from IReadOnlyPortHudState.CurrentPort
    // (set by PortHudService.Open before MarketHudService.Open runs).
    public sealed class MarketHudViewModel : ViewModelBase
    {
        private readonly IReadOnlyPortHudState portHudState;

        public MarketHudViewModel(IReadOnlyPortHudState portHudState)
        {
            this.portHudState = portHudState;
        }

        // All market items for the current port. Returns empty when no
        // port is active.
        public List<CmsItemRow> GetMarketItems()
        {
            CmsPortRow port = portHudState.CurrentPort;
            if (port?.MarketItemNosRows == null)
            {
                return new List<CmsItemRow>();
            }

            return new List<CmsItemRow>(port.MarketItemNosRows);
        }
    }
}
