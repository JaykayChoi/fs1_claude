using System;
using FS1.Cms;

namespace FS1.Models.Application
{
    public sealed class PortNavigationService : IPortNavigationService
    {
        public event Action<CmsPortRow> NavigateRequested;
        public event Action ReturnHomeRequested;

        public void RequestNavigateToPort(CmsPortRow port)
        {
            if (port == null) return;
            NavigateRequested?.Invoke(port);
        }

        public void RequestReturnHome()
        {
            ReturnHomeRequested?.Invoke();
        }
    }
}
