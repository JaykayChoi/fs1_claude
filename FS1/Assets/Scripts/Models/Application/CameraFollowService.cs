using System;

namespace FS1.Models.Application
{
    public sealed class CameraFollowService : ICameraFollowService
    {
        public event Action RecenterFleetRequested;

        public void RequestRecenterFleet()
        {
            RecenterFleetRequested?.Invoke();
        }
    }
}
