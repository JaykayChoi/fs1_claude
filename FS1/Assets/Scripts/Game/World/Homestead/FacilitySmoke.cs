using UnityEngine;

namespace FS1.Game.World.Homestead
{
    /// <summary>
    /// Marker + anchor logic for the chimney smoke child spawned under
    /// SecondarySite/TertiarySite facilities (prefab: Facility_Smoke, child name
    /// "Smoke"). The root hosts an Animator that CROSS-FADES four stacked puff
    /// children (Anim1..Anim4) on m_Color.a — a soft plume matching the previous
    /// game "nami". This component owns the transform anchoring plus the edit-mode
    /// dimming.
    ///
    /// Dimming vs the Animator: the clip drives every child's m_Color.a each frame,
    /// so a one-shot alpha write would be overwritten next frame. SetAlpha therefore
    /// PAUSES the Animator while dimmed (alpha &lt; 1) and writes the dim alpha onto
    /// all children; restoring (alpha == 1) re-enables the Animator so the cross-fade
    /// resumes. Edit sessions are brief and the puff is paused mid-phase only while
    /// dimmed — imperceptible, like the CullCompletely pause.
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

        // All stacked puff renderers (Anim1..Anim4). Cached on first dim; the prefab
        // never adds/removes puffs at runtime so a one-time fetch is safe.
        private SpriteRenderer[] cachedRenderers;
        private Animator cachedAnimator;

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
        /// edit flow sets the facility sprite to 0.8 alpha and back to 1.0 on exit).
        /// Mutates only the alpha channel — the puffs ship white and must stay white
        /// (the facility root's blue-grey tint must not leak here).
        ///
        /// The Animator drives each puff's alpha every frame, so a dim write alone
        /// would be clobbered next frame. While dimmed (alpha &lt; 1) the Animator is
        /// paused so the dim sticks across all puffs; restoring (alpha == 1) re-enables
        /// it and the cross-fade resumes. Idempotent — safe to call repeatedly.
        /// </summary>
        public void SetAlpha(float alpha)
        {
            if (cachedRenderers == null)
            {
                cachedRenderers = GetComponentsInChildren<SpriteRenderer>(true);
            }
            if (cachedAnimator == null)
            {
                cachedAnimator = GetComponent<Animator>();
            }

            bool dimmed = alpha < 1f;
            // Pause while dimmed so the written alpha is not overwritten by the
            // cross-fade; resume on restore so the plume animates again.
            if (cachedAnimator != null)
            {
                cachedAnimator.enabled = !dimmed;
            }

            // When restoring, the re-enabled Animator repaints every puff's alpha
            // on its next evaluation, so writing here would only fight it for one
            // frame — only the dimmed case needs an explicit write.
            if (dimmed)
            {
                foreach (SpriteRenderer sr in cachedRenderers)
                {
                    if (sr == null)
                    {
                        continue;
                    }
                    Color c = sr.color;
                    c.a = alpha;
                    sr.color = c;
                }
            }
        }
    }
}
