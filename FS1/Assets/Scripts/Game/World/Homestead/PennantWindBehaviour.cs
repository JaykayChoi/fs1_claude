using UnityEngine;

namespace FS1.Game.World.Homestead
{
    /// <summary>
    /// Varies the playback speed of the pennant-wave Animator with smooth Perlin
    /// "gust" noise so the flag does not flap at a metronome-constant rate — real
    /// wind is never steady. Lives on the AnimatorController STATE
    /// (StateMachineBehaviour), so it travels with the controller asset itself:
    /// the docked ship (controller auto-attached by FacilitySpawner's
    /// controllerCache path) and the temporary moving ship (controller attached by
    /// ShipApproachAnimator) both get it with zero integration-point changes.
    /// </summary>
    public sealed class PennantWindBehaviour : StateMachineBehaviour
    {
        // Playback-speed range the gust noise maps onto. 1 = the clip's authored
        // 6 fps flap. The lull end slows the flap to ~2.5 fps; the gust end
        // pushes it to ~11 fps. Tunable per controller state in the Inspector.
        [SerializeField]
        private float minSpeed = 0.4f;

        [SerializeField]
        private float maxSpeed = 1.8f;

        // Time scale of the gust noise — how fast the wind STRENGTH wanders, not
        // the flap rate itself. 0.3 means a gust/lull cycle evolves over roughly
        // 3 seconds of wall time.
        [SerializeField]
        private float gustFrequency = 0.3f;

        // Per-instance noise row so multiple ships do not gust in lockstep.
        private float seed;

        public override void OnStateEnter(Animator animator, AnimatorStateInfo stateInfo, int layerIndex)
        {
            // The looping clip never leaves its single state, so this runs once
            // per spawned Animator — a stable per-instance seed, distinct across
            // the docked and moving ships (and any future pennant user).
            seed = Random.value * 1000f;
        }

        public override void OnStateUpdate(Animator animator, AnimatorStateInfo stateInfo, int layerIndex)
        {
            // PerlinNoise is continuous in its arguments, so the speed WANDERS
            // between lull and gust instead of jumping — abrupt random speed
            // changes read as stuttering, not wind. Sampled along x over wall
            // time with the per-instance seed as the y row.
            float noise = Mathf.PerlinNoise(Time.time * gustFrequency, seed);
            animator.speed = Mathf.Lerp(minSpeed, maxSpeed, noise);
        }
    }
}
