namespace FS1.Core.Navigation
{
    public interface IHudView
    {
        void OnEnter(object shortcut = null);
        object OnLeave();
        bool OnBackRequested();
    }
}
