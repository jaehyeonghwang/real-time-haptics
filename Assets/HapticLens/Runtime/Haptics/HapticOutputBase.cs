using UnityEngine;

namespace HapticLens
{
    public enum HandRouting
    {
        /// <summary>Send to the hand that holds the object.</summary>
        HoldingHand,
        Left,
        Right,
        Both,
    }

    /// <summary>A device that renders HapticLens frames. Add several to the controller to drive them in parallel.</summary>
    public abstract class HapticOutputBase : MonoBehaviour
    {
        public HandRouting routing = HandRouting.HoldingHand;

        /// <summary>Called once per analysis frame. <paramref name="updatePeriod"/> is the time until the next frame.</summary>
        public abstract void Submit(in HapticFrame frame, float updatePeriod);

        /// <summary>
        /// Frame meant for <paramref name="frame"/>.hand only (GatedHybrid sends one per hand and per rendered frame):
        /// must not touch the other hand. Default: <see cref="Submit"/>, which already skips hands it does not target.
        /// </summary>
        public virtual void SubmitHand(in HapticFrame frame, float updatePeriod) => Submit(frame, updatePeriod);

        /// <summary>Stop all vibration immediately.</summary>
        public abstract void Silence();

        /// <summary>One-line state for the HUD / VR panel (where the last frame went).</summary>
        public virtual string Status => "";

        protected bool Targets(HapticHand frameHand, HapticHand device)
        {
            switch (routing)
            {
                case HandRouting.Left: return device == HapticHand.Left;
                case HandRouting.Right: return device == HapticHand.Right;
                case HandRouting.Both: return device != HapticHand.None;
                default: return frameHand == device || (frameHand == HapticHand.None && device == HapticHand.Right);
            }
        }

        protected virtual void OnDisable() => Silence();
    }
}
