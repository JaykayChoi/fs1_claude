using System.Collections.Generic;
using FS1.Cms;
using FS1.Core.Base;
using FS1.Models.Application;

namespace FS1.ViewModels.Port
{
    // Market (교역소) popup ViewModel — provides the current port's market items to
    // the View. Reads the active port from IReadOnlyPortHudState.CurrentPort, which
    // GameSceneService.LoadPortAsync seeds before PortScene roots the Port HUD, so
    // by the time the player opens the Market popup CurrentPort is set.
    public sealed class MarketPopupViewModel : ViewModelBase
    {
        private readonly IReadOnlyPortHudState portHudState;

        public MarketPopupViewModel(IReadOnlyPortHudState portHudState)
        {
            this.portHudState = portHudState;
        }

        // All market items for the current port. Returns empty when no port is
        // active (defensive — the popup is only reachable from within a port).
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
