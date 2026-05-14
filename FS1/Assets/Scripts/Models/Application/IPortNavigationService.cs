using System;
using FS1.Cms;

namespace FS1.Models.Application
{
    public interface IPortNavigationService
    {
        event Action<CmsPortRow> NavigateRequested;
        void RequestNavigateToPort(CmsPortRow port);
    }
}
