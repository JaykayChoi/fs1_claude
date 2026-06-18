namespace FS1.Core.Ocean
{
    /// <summary>
    /// Shared geometric test for "an ocean tile is within a port's dock radius".
    /// The squared-distance comparison against the CMS <see cref="FS1.Cms.DockRadius"/> (tiles,
    /// squared) is the single source of truth for every client-side "near this port" judgment
    /// (homestead dock ship, warehouse popup, Ocean 귀항 gate). Pure tile math (ints only) —
    /// no scene or Fleet dependency.
    /// </summary>
    public static class OceanPortProximity
    {
        /// <summary>
        /// True when ocean tile (<paramref name="x"/>, <paramref name="y"/>) lies within the
        /// dock radius of the port at (<paramref name="portX"/>, <paramref name="portY"/>).
        /// Non-wrapped squared distance vs the CMS <see cref="FS1.Cms.DockRadius"/> squared —
        /// ports sit far from the X-wrap seam and the radius is tiny, so wrap-aware distance is
        /// unnecessary here.
        /// </summary>
        public static bool IsWithinDockRadius(int x, int y, int portX, int portY)
        {
            int dx = x - portX;
            int dy = y - portY;
            return dx * dx + dy * dy <= FS1.Cms.DockRadius.Value * FS1.Cms.DockRadius.Value;
        }
    }
}
