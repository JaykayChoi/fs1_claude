using System;

namespace FS1.Models.Application
{
    public sealed class CameraFollowService : ICameraFollowService
    {
        public event Action FleetFocusRequested;

        public void FocusFleet()
        {
            FleetFocusRequested?.Invoke();
        }
    }
}
