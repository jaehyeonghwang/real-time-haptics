using UnityEngine;
using UnityEngine.XR;

namespace HapticLens
{
    /// <summary>
    /// Moves the hand anchor (centre of the Hand region, parent of the scenario's hand-held prop): with a headset it
    /// follows the right (or left) controller, without one it follows the scenario's scripted hand.
    /// </summary>
    [DefaultExecutionOrder(50)]
    public class HandAnchorDriver : MonoBehaviour
    {
        [Tooltip("Pose source without a headset (the scenario's scripted hand).")]
        public Transform scriptedHand;
        [Tooltip("Pose source with a headset. Empty = found by name in the XR rig.")]
        public Transform vrHand;
        [Tooltip("Name of the right controller in the XR rig.")]
        public string vrHandName = "Right Controller";
        [Tooltip("Offset of the anchor from the controller, in the controller's frame (the palm is a little behind it).")]
        public Vector3 vrOffset = new Vector3(0f, -0.02f, -0.04f);
        [Tooltip("Hand model under the anchor: shown only while there is a pose to follow (e.g. no left hand on the desktop).")]
        public GameObject visual;

        public bool UsingHeadset => XRSettings.isDeviceActive;
        float _nextSearch;

        void LateUpdate() => Follow();

        void Update() => Follow();

        void Follow()
        {
            bool has = Pose();
            if (visual != null && visual.activeSelf != has) visual.SetActive(has);
        }

        bool Pose()
        {
            if (UsingHeadset)
            {
                if (vrHand == null && Time.unscaledTime >= _nextSearch)
                {
                    _nextSearch = Time.unscaledTime + 1f; // the rig's controllers can appear late
                    vrHand = FindByName(vrHandName);
                }
                if (vrHand != null)
                {
                    transform.SetPositionAndRotation(vrHand.TransformPoint(vrOffset), vrHand.rotation);
                    return true;
                }
            }
            if (scriptedHand == null) return false;
            transform.SetPositionAndRotation(scriptedHand.position, scriptedHand.rotation);
            return true;
        }

        static Transform FindByName(string n)
        {
            foreach (var t in FindObjectsByType<Transform>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
                if (t.name == n) return t;
            return null;
        }
    }
}
