using FS1.Cms;
using FS1.Core.Base;

namespace FS1.Models.Application
{
    public sealed class PortHudState : IPortHudState
    {
        private readonly ReactiveProperty<string> portName = new ReactiveProperty<string>(string.Empty);
        private readonly ReactiveProperty<bool> isActive = new ReactiveProperty<bool>(false);

        public IReadOnlyReactiveProperty<string> PortName => portName;
        public IReadOnlyReactiveProperty<bool> IsActive => isActive;
        public CmsPortRow CurrentPort { get; private set; }

        public void SetPortName(string value) => portName.Value = value ?? string.Empty;
        public void SetActive(bool value) => isActive.Value = value;
        public void SetCurrentPort(CmsPortRow port) => CurrentPort = port;
    }
}
