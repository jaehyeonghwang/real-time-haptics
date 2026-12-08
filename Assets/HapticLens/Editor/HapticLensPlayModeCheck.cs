using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace HapticLens.EditorTools
{
    /// <summary>
    /// Play-mode check of the full runtime path (controller LateUpdate, lens, async readback, synthesis, outputs,
    /// recorder) on the demo scene: grabs the drill, pulls the trigger, releases it, and checks the frames.
    ///   Unity -batchmode -projectPath . -executeMethod HapticLens.EditorTools.HapticLensPlayModeCheck.Run
    /// (no -quit, no -nographics; the check exits the editor itself)
    /// </summary>
    [InitializeOnLoad]
    public static class HapticLensPlayModeCheck
    {
        const string Key = "HapticLens.PlayCheck";
        static int s_frames, s_activeFrames, s_idleFramesAfterRelease;
        static float s_maxAmpOn, s_maxAmpBefore, s_maxLatency;
        static float s_outIdle, s_outOn, s_outAfter; // GatedHybrid: amplitude actually sent to the right hand
        static HapticHybridSynth s_hybrid;
        static HapticLensController s_ctrl;
        static double s_t0 = -1;
        static int s_phase;
        static HapticLensTarget s_drill;

        static HapticLensPlayModeCheck()
        {
            EditorApplication.update += Tick;
        }

        public static void Run()
        {
            EditorSceneManager.OpenScene(HapticLensDemoBuilder.ScenePath, OpenSceneMode.Single);
            SessionState.SetBool(Key, true);
            EditorApplication.EnterPlaymode();
        }

        static void OnFrame(HapticFrame f)
        {
            s_frames++;
            if (s_phase == 2) s_maxAmpBefore = Mathf.Max(s_maxAmpBefore, f.amplitude);
            if (s_phase == 3) { s_activeFrames++; s_maxAmpOn = Mathf.Max(s_maxAmpOn, f.amplitude); }
            s_maxLatency = Mathf.Max(s_maxLatency, (float)((f.deliverTime - f.captureTime) * 1000.0));
        }

        static void Tick()
        {
            if (!SessionState.GetBool(Key, false) || !EditorApplication.isPlaying) return;
            double t = Time.realtimeSinceStartupAsDouble;
            if (s_t0 < 0)
            {
                s_ctrl = Object.FindAnyObjectByType<HapticLensController>();
                if (s_ctrl == null) return;
                foreach (var tg in Object.FindObjectsByType<HapticLensTarget>(FindObjectsInactive.Exclude))
                    if (tg.displayName == "Power Drill") s_drill = tg;
                s_ctrl.FrameReady += OnFrame;
                s_hybrid = Object.FindAnyObjectByType<HapticHybridSynth>();
                if (s_ctrl.recorder != null) { s_ctrl.recorder.sessionId = "playcheck"; s_ctrl.recorder.Begin(); }
                s_t0 = t;
                s_phase = 1;
                return;
            }
            double e = t - s_t0;
            if (s_hybrid != null)
            {
                float o = s_hybrid.OutputAmplitude(HapticHand.Right);
                if (s_phase == 2 && e > 1.5) s_outIdle = Mathf.Max(s_outIdle, o);
                if (s_phase == 3) s_outOn = Mathf.Max(s_outOn, o);
                if (s_phase == 4 && e > 4.0 + s_hybrid.sustainReleaseSec + 0.4) s_outAfter = Mathf.Max(s_outAfter, o);
            }
            switch (s_phase)
            {
                case 1 when e > 1.0:
                    s_drill.NotifyGrabbed(HapticHand.Right);
                    s_phase = 2;
                    break;
                case 2 when e > 2.0: // held, trigger released
                    s_drill.SetActivation(1f);
                    s_phase = 3;
                    break;
                case 3 when e > 4.0: // trigger held for 2 s (spin-up, steady spin, motor buzz)
                    s_drill.SetActivation(0f);
                    s_phase = 4;
                    break;
                case 4 when e > 5.0:
                    s_drill.NotifyReleased(HapticHand.Right);
                    s_phase = 5;
                    break;
                case 5 when e > 5.5:
                    Finish();
                    break;
            }
            if (e > 30.0) { Debug.LogError("[HapticLens play] timeout"); Exit(3); }
        }

        static void Finish()
        {
            var last = s_ctrl.LastFrame;
            string csv = s_ctrl.recorder != null ? s_ctrl.recorder.CurrentPath : "-";
            s_ctrl.recorder?.End();
            bool ok = s_frames > 100 && s_activeFrames > 60 && s_maxAmpOn > 0.2f && s_ctrl.ActiveTarget == null && !last.active;
            bool hybrid = !s_ctrl.IsBaseline && s_hybrid != null;
            if (hybrid) ok &= s_outIdle == 0f && s_outOn > 0.2f && s_outAfter == 0f;
            Debug.Log($"[HapticLens play] frames {s_frames}, frames with trigger {s_activeFrames}, max amplitude held-idle {s_maxAmpBefore:0.00} / trigger {s_maxAmpOn:0.00}, " +
                      $"max readback latency {s_maxLatency:0.0} ms, filter delay {s_ctrl.Pipeline.FilterDelaySeconds * 1000:0} ms, " +
                      $"after release target={(s_ctrl.ActiveTarget == null ? "none" : s_ctrl.ActiveTarget.displayName)}, " +
                      $"mode {s_ctrl.mode}{(hybrid ? $" (sent: held idle {s_outIdle:0.00}, trigger {s_outOn:0.00}, after trigger {s_outAfter:0.00})" : "")}, " +
                      $"csv {csv} -> {(ok ? "PASS" : "FAIL")}");
            Exit(ok ? 0 : 1);
        }

        static void Exit(int code)
        {
            SessionState.SetBool(Key, false);
            if (s_ctrl != null) s_ctrl.FrameReady -= OnFrame;
            EditorApplication.Exit(code);
        }
    }
}
