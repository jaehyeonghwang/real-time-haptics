using System.Collections.Generic;
using HapticLens;
using UnityEngine;

namespace ZombieGame
{
    /// <summary>
    /// Something whose motion can be felt: a gun, a zombie, a fence panel, a pumpkin. It has a small camera of its own
    /// (<see cref="ZHaptics"/> renders it) that is fixed to <see cref="frame"/> on the player's side of the object, so
    /// what counts is how the thing itself moves in the picture, not how it is carried or how the head turns.
    /// </summary>
    public class ZHapticSource : MonoBehaviour
    {
        public static readonly List<ZHapticSource> All = new List<ZHapticSource>();

        [Tooltip("The camera is fixed to this frame (the grip for a gun, the feet for a zombie).")]
        public Transform frame;
        [Tooltip("Middle of the picture, in the frame.")] public Vector3 centre;
        [Tooltip("From the middle towards the camera, in the frame.")] public Vector3 towardsCamera = Vector3.forward;
        [Tooltip("Half the height of the picture, m.")] public float radius = 0.6f;
        [Tooltip("The parts that are drawn.")] public MeshFilter[] parts = new MeshFilter[0];
        [Tooltip("Raw phase motion that gives full vibration.")] public float fullScale = 1.3f;
        [Tooltip("Motion below this share of full scale is not felt (walking, breathing).")] [Range(0f, 0.5f)] public float floor = 0.07f;
        [Tooltip("Strength of this thing before the distance.")] [Range(0f, 2f)] public float gain = 1f;
        [Tooltip("The gun: always in its own view and felt by the hand that holds it.")] public bool held;

        /// <summary>May take a camera now (alive, being attacked ...).</summary>
        public bool Live { get; set; }
        /// <summary>How much it deserves a camera; the owner raises it before something is about to happen.</summary>
        public float Priority { get; set; }

        /// <summary>Seen by the player, 0..1 (written by <see cref="ZHaptics"/>).</summary>
        public float Seen { get; set; }
        /// <summary>Vibration it causes now, 0..1 (written by <see cref="ZHaptics"/>).</summary>
        public float Level { get; set; }

        public Vector3 Centre => frame.TransformPoint(centre);

        void OnEnable() => All.Add(this);
        void OnDisable() { All.Remove(this); Level = 0f; Seen = 0f; }
    }
}
