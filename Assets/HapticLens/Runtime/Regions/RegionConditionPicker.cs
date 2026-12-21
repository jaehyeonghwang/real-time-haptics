using System;
using UnityEngine;

namespace HapticLens
{
    /// <summary>Desktop dropdown (Game view, not in the headset) to pick the region condition of the controller.</summary>
    public class RegionConditionPicker : MonoBehaviour
    {
        public RegionHapticsController controller;
        public Vector2 position = new Vector2(10f, 10f);

        bool _open;
        static readonly string[] Names = Enum.GetNames(typeof(RegionCondition));

        void OnGUI()
        {
            if (controller == null) controller = FindAnyObjectByType<RegionHapticsController>();
            if (controller == null || controller.locked) return;
            const float w = 200f, h = 30f;
            var r = new Rect(position.x, position.y, w, h);
            if (GUI.Button(r, $"Condition: {controller.selected}  {(_open ? "▲" : "▼")}")) _open = !_open;
            if (!_open) return;
            for (int c = 0; c < Names.Length; c++)
            {
                r.y += h;
                bool on = (int)controller.selected == c;
                if (GUI.Toggle(r, on, $"{c + 1}  {Names[c]}", GUI.skin.button) && !on)
                {
                    controller.Select((RegionCondition)c);
                    _open = false;
                }
            }
        }
    }
}
