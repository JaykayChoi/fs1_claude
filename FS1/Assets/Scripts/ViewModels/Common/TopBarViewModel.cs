using FS1.Core.Base;

namespace FS1.ViewModels.Common
{
    public sealed class TopBarViewModel : ViewModelBase
    {
        public ReactiveProperty<string> Gold { get; } = new ReactiveProperty<string>("0");
        public ReactiveProperty<string> GemCount { get; } = new ReactiveProperty<string>("0");
        public ReactiveProperty<string> Labor { get; } = new ReactiveProperty<string>("0/0");

        public override void Dispose()
        {
            Gold.Dispose();
            GemCount.Dispose();
            Labor.Dispose();
            base.Dispose();
        }
    }
}
