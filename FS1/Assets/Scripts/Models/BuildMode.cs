namespace FS1.Models
{
    /// <summary>
    /// Distribution build mode of the client. UI labels surfaced to players are
    /// "Dev" for <see cref="Dev"/>, "Mobile" for <see cref="Release"/>, and
    /// "Steam" for <see cref="Steam"/>.
    /// </summary>
    public enum BuildMode
    {
        Dev,
        Release,
        Steam
    }
}
