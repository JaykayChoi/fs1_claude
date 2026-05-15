using System;

namespace FS1.Models.Application
{
    public interface ICameraFollowService
    {
        event Action FleetFocusRequested;
        void FocusFleet();
    }
}
