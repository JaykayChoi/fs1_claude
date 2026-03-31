using System;
using System.Threading.Tasks;

namespace FS1.Core.Base
{
    public abstract class ViewModelBase : IDisposable
    {
        public virtual Task InitializeAsync(object parameter = null)
        {
            return Task.CompletedTask;
        }

        public virtual void OnAppearing() { }

        public virtual void OnDisappearing() { }

        public virtual void Dispose() { }
    }
}
