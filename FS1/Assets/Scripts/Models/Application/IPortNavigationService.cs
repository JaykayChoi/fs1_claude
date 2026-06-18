using System;
using FS1.Cms;

namespace FS1.Models.Application
{
    public interface IPortNavigationService
    {
        event Action<CmsPortRow> NavigateRequested;
        void RequestNavigateToPort(CmsPortRow port);

        // "귀항": sail the fleet back to the home port (CMS port No.1). Distinct
        // from NavigateRequested because return-home ALWAYS issues a move toward
        // the home dock tile — it never performs the marker-click "Enter" homestead
        // scene transition, even when the fleet is already parked at the home port.
        // The Ocean scene resolves the home port + dock tile and fires the move.
        event Action ReturnHomeRequested;
        void RequestReturnHome();
    }
}
