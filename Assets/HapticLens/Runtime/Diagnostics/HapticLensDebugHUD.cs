using UnityEngine;

namespace HapticLens
{
    /// <summary>
    /// Desktop / mirror-window overlay: lens image, motion field (hue = direction, brightness = magnitude,
    /// yellow box = region of interest), and scrolling plots of the envelope and carrier frequency.
    /// </summary>
    public class HapticLensDebugHUD : MonoBehaviour
    {
        public HapticLensController controller;
        public bool show = true;
        [Range(96, 320)] public int imageSize = 192;
        public KeyCode toggleKey = KeyCode.F1;

        const int PlotW = 300, PlotH = 90;
        HapticSignalPlot _plot;
        GUIStyle _style;

        void OnEnable()
        {
            if (controller == null) controller = GetComponent<HapticLensController>() ?? FindAnyObjectByType<HapticLensController>();
            if (controller != null) controller.FrameReady += OnFrame;
            _plot = new HapticSignalPlot(PlotW, PlotH);
        }

        void OnDisable()
        {
            if (controller != null) controller.FrameReady -= OnFrame;
            _plot?.Dispose();
            _plot = null;
        }

        void OnFrame(HapticFrame f) => _plot?.Push(f);

        void Update()
        {
            if (DesktopInput.KeyDown(toggleKey)) show = !show;
        }

        void OnGUI()
        {
            if (!show || controller == null) return;
            if (_style == null) _style = new GUIStyle(GUI.skin.label) { fontSize = 13, richText = true };
            if (Event.current.type == EventType.Repaint) _plot.Redraw();

            float x = 10, y = 10;
            GUI.Box(new Rect(x - 4, y - 4, imageSize * 2 + 16, imageSize + PlotH + 150), GUIContent.none);
            var lens = controller.lens;
            if (lens != null && lens.Texture != null)
                GUI.DrawTexture(new Rect(x, y, imageSize, imageSize), lens.Texture, ScaleMode.StretchToFill, false);
            var gpu = controller.Pipeline;
            if (gpu != null && gpu.VisualizationTexture != null)
                GUI.DrawTexture(new Rect(x + imageSize + 8, y, imageSize, imageSize), gpu.VisualizationTexture, ScaleMode.StretchToFill, false);
            y += imageSize + 6;
            GUI.DrawTexture(new Rect(x, y, PlotW, PlotH), _plot.Texture);
            GUI.Label(new Rect(x + PlotW + 6, y, 200, 60),
                "<color=#5ac8ff>signal</color>\n<color=#ffc828>amplitude</color>\n<color=#ff5aa0>freq (40-400 Hz)</color>", _style);
            y += PlotH + 4;

            var t = controller.ActiveTarget;
            var f = controller.LastFrame;
            string target = t != null
                ? $"<b>{t.displayName}</b>  [{controller.ActiveHand}]  grasp: {t.grasp}  action: {t.activation} ({t.Activation:0.00})"
                : "<i>No held object - grab something</i>";
            string pipe = gpu != null
                ? $"{gpu.Size}px  {gpu.Pyramid.NumBands} bands  {gpu.Algorithm}  {controller.analysis.analysisRateHz:0} Hz  filter delay {gpu.FilterDelaySeconds * 1000:0} ms  readback {controller.LastLatencyMs:0.0} ms"
                : $"<color=red>pipeline error: {controller.LastError}</color>";
            string sig = $"signal {f.signal:0.000}  env {f.envelope:0.000}  amp {f.amplitude:0.000}  f {f.frequencyHz:0} Hz  " +
                         $"range {controller.Extractor.Range:0.###} (floor {controller.extraction.minMotionRange:0.###})";
            string cal = controller.Extractor.IsCalibrating ? "  <color=yellow>CALIBRATING</color>" : "";
            GUI.Label(new Rect(x, y, 900, 80), target + "\n" + pipe + "\n" + sig + cal + "\n<size=11>F1 toggle HUD</size>", _style);
        }
    }
}
