using System;

namespace FS1.Models.Application
{
    public interface ICameraFollowService
    {
        event Action RecenterFleetRequested;
        void RequestRecenterFleet();
    }
}
