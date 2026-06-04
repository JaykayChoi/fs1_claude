using UnityEngine;

namespace FS1.Game.World.Homestead
{
    /// <summary>
    /// Marker + anchor logic for the chimney smoke child spawned under
    /// SecondarySite/TertiarySite facilities (prefab: Facility_Smoke, child name
    /// "Smoke"). The Animator on the same GameObject loops the 4 steam frames
    /// forever; this component owns only the transform anchoring and edit-mode
    /// dimming that the animation does not touch (the clip binds m_Sprite only,
    /// never color or position — no fight between Animator and this component).
    ///
    /// Why a dedicated component instead of name-based child lookup everywhere:
    /// the facility root's own SpriteRenderer is resolved via the self-inclusive
    /// GetComponentInChildren&lt;SpriteRenderer&gt; in several places — a smoke
    /// child SpriteRenderer must never be confused with it. A distinct type makes
    /// GetComponentInChildren&lt;FacilitySmoke&gt; unambiguous.
    /// </summary>
    public sealed class FacilitySmoke : MonoBehaviour
    {
        // World-unit anchor relative to the facility root (sprite pivot,
        // bottom-center), as authored for the UN-FLIPPED art. The sign of x is
        // meaningful (CharcoalKiln's chimney sits left of center, x < 0) — never
        // mirror via Mathf.Abs; ApplyDirection negates the stored value instead.
        private Vector2 baseOffset;

        private SpriteRenderer cachedRenderer;

        public void Initialize(Vector2 offset, float scale, int direction)
        {
            baseOffset = offset;
            transform.localScale = new Vector3(scale, scale, 1f);
            ApplyDirection(direction);
        }

        /// <summary>
        /// Re-anchors the smoke to the chimney for the given facility direction
        /// (0 = default, 1 = flipped). SpriteRenderer.flipX on the facility root
        /// mirrors only the root's own sprite — child transforms do not move —
        /// so direction changes must explicitly mirror the X offset here. Called
        /// at spawn and live from the edit-mode rotation toggle.
        /// </summary>
        public void ApplyDirection(int direction)
        {
            transform.localPosition = new Vector3(
                direction == 1 ? -baseOffset.x : baseOffset.x,
                baseOffset.y,
                0f);
        }

        /// <summary>
        /// Dims/restores the smoke with the building during an edit session (the
        /// edit flow sets the facility sprite to 0.8 alpha and back to 1.0 on
        /// exit). Mutates only the alpha channel — the smoke ships white and must
        /// stay white (the facility root's blue-grey tint must not leak here).
        /// </summary>
        public void SetAlpha(float alpha)
        {
            if (cachedRenderer == null)
            {
                cachedRenderer = GetComponent<SpriteRenderer>();
            }
            if (cachedRenderer != null)
            {
                Color c = cachedRenderer.color;
                c.a = alpha;
                cachedRenderer.color = c;
            }
        }
    }
}
