using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace HapticLens.EditorTools
{
    /// <summary>Desktop GPU check. Run in batch mode with graphics, without -quit.
    /// Uses the shipped scene and its actual capture and CSV paths, with controller output disconnected.</summary>
    [InitializeOnLoad]
    public static class EventStudyCheck
    {
        const string Key = "HapticLens.EventStudyCheck";
        static bool PracticeOnly => Environment.GetCommandLineArgs().Contains("-eventStudyPractice");
        const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

        static EventStudyCheck()
        {
            if (Application.isBatchMode) EditorApplication.playModeStateChanged += StateChanged;
        }

        public static void Run()
        {
            if (!Application.isBatchMode) throw new InvalidOperationException("Batch mode only");
            EditorSceneManager.OpenScene(EventStudyBuilder.ScenePath);
            Start(3);
        }

        static void Start(int study)
        {
            SessionState.SetInt(Key, study);
            EditorApplication.EnterPlaymode();
        }

        static void StateChanged(PlayModeStateChange state)
        {
            int study = SessionState.GetInt(Key, 0);
            if (study == 0) return;
            if (state == PlayModeStateChange.EnteredPlayMode)
            {
                var e = UnityEngine.Object.FindAnyObjectByType<EventStudyExperiment>();
                if (e == null) { EditorApplication.Exit(1); return; }
                e.StartCoroutine(Guard(Exercise(e, study)));
            }
            else if (state == PlayModeStateChange.EnteredEditMode)
            {
                SessionState.EraseInt(Key);
                if (study == 3) EditorApplication.delayCall += () => Start(4);
                else if (study == 4 && PracticeOnly) EditorApplication.Exit(0);
                else if (study == 4) EditorApplication.delayCall += () => Start(1);
                else if (study == 1) EditorApplication.delayCall += () => Start(2);
                else EditorApplication.Exit(study == 2 ? 0 : 1);
            }
        }

        static IEnumerator Guard(IEnumerator steps)
        {
            while (true)
            {
                try { if (!steps.MoveNext()) break; }
                catch (Exception e)
                {
                    Debug.LogException(e);
                    SessionState.SetInt(Key, -1);
                    break;
                }
                yield return steps.Current;
            }
            EditorApplication.ExitPlaymode();
        }

        static void Require(bool ok, string reason)
        {
            if (!ok) throw new InvalidOperationException(reason);
        }

        static void Snapshot(string folder, string name)
        {
            var camera = Camera.main;
            var target = RenderTexture.GetTemporary(1080, 810, 24);
            var oldTarget = camera.targetTexture;
            var oldActive = RenderTexture.active;
            var tex = new Texture2D(target.width, target.height, TextureFormat.RGB24, false);
            try
            {
                camera.targetTexture = target;
                camera.Render();
                RenderTexture.active = target;
                tex.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0);
                File.WriteAllBytes(Path.Combine(folder, name + ".png"), tex.EncodeToPNG());
            }
            finally
            {
                camera.targetTexture = oldTarget;
                RenderTexture.active = oldActive;
                RenderTexture.ReleaseTemporary(target);
                UnityEngine.Object.Destroy(tex);
            }
        }

        static IEnumerator Exercise(EventStudyExperiment e, int study)
        {
            Time.captureFramerate = 72;
            e.haptics.outputs.Clear();
            bool current = study >= 3;
            if (study == 3) Require(e.mode == EventStudyExperiment.Mode.RearPilot && !e.practice, "Wrong default setup");
            e.mode = study == 3 ? EventStudyExperiment.Mode.RearPilot : study == 4 ? EventStudyExperiment.Mode.Exp1
                   : study == 1 ? EventStudyExperiment.Mode.Pilot3 : EventStudyExperiment.Mode.Exp2;
            e.tutorial = current;
            e.practice = PracticeOnly;
            string name = current ? e.mode.ToString() : $"E{study}";
            if (e.practice) name += "Practice";
            e.folder = Path.GetFullPath($"Library/EventStudyCheck/{name}");
            yield return null;
            e.StartSession();
            var type = typeof(EventStudyExperiment);
            object Read(string key) => type.GetField(key, Private).GetValue(e);
            void Call(string key, params object[] args) => type.GetMethod(key, Private).Invoke(e, args);
            var plan = (List<EventTrial>)Read("_plan");
            Require(plan.Count(t => t.kind == EventTrialKind.Main) == (study == 3 ? 24 : study == 4 ? 72 : study == 1 ? 108 : 48), "Missing study plan");
            if (current)
            {
                Require(Read("_state").ToString() == "Tutorial", "Tutorial unavailable");
                var steps = (IList)Read("_tut");
                for (int k = 0; k < steps.Count; k++)
                {
                    Call("GoToStep", k);
                    yield return null;
                    if (e.practice) Snapshot(e.folder, $"tutorial{k}");
                }
                Call("EndTutorial");
                yield return null;
                Snapshot(e.folder, "instructions");
            }
            var probe = new List<EventTrial>();
            if (e.practice)
            {
                probe.AddRange(plan.Where(t => t.kind == EventTrialKind.Practice));
                Require(probe.Count == (study == 3 ? 4 : 6), "Missing practice");
            }
            else if (current) probe.AddRange(plan);
            else foreach (var stim in EventStudyPlan.Pilot3Stimuli)
            {
                var on = plan.First(t => t.stimulus == stim && t.environmentHaptics &&
                    (study == 1 ? t.causation == EventCausation.Self && t.visibility == EventVisibility.InView :
                        t.temporalCue == (stim != EventStimulus.Machine) && t.sourceKnown == (stim != EventStimulus.Hammer)));
                probe.Add(on);
                probe.Add(plan.First(t => t.SameSituation(on) && t.EventHaptic == EventHapticCondition.ImpactOnly));
            }
            if (study == 1)
            {
                probe.Add(plan.First(t => t.noImpact && t.causation == EventCausation.External));
                var rear = plan.First(t => t.causation == EventCausation.Unknown && t.visibility == EventVisibility.OutOfView &&
                    t.device == EventDeviceState.Operating && t.stimulus == EventStimulus.Hammer);
                probe.AddRange(plan.Where(t => t.SameSituation(rear)));
            }
            else if (study == 2)
            {
                var neither = plan.First(t => !t.temporalCue && !t.sourceKnown && t.device == EventDeviceState.Operating);
                probe.AddRange(plan.Where(t => t.SameSituation(neither)));
            }
            plan.Clear();
            plan.AddRange(probe);
            var samples = new List<EventHapticsSample>();
            e.haptics.Sampled += samples.Add;
            // Move just the imaged plate without ever releasing a stimulus or reporting an impact.
            // This catches an accidental dependency on collision callbacks or the programmed timeline.
            Call("PrepareTrial");
            e.haptics.ResetSignals();
            e.haptics.gateEnv = 1f;
            var rest = e.rig.plate.localRotation;
            for (int frame = 0; frame < 16; frame++)
            {
                float angle = frame < 6 ? 0f : 2f * Mathf.Sin((frame - 6) * 0.8f);
                e.rig.plate.localRotation = rest * Quaternion.Euler(angle, 0, 0);
                yield return null;
            }
            e.rig.plate.localRotation = rest;
            Require(e.rig.ImpactTime < 0 && samples.Max(s => s.outputLeft) > 0.05f, "Plate motion needs an event trigger");
            Debug.Log($"[EventStudyCheck] {name} phase response without event, peak {samples.Max(s => s.outputLeft):F3}");
            var snapshots = new HashSet<string>();
            foreach (var trial in probe)
            {
                Call("PrepareTrial");
                Call("BeginTrial");
                samples.Clear();
                double start = (double)Read("_start");
                while (Read("_state").ToString() == "Running")
                {
                    if (current && e.monitor.Digit == 2 && snapshots.Add(trial.visibility + "Cued"))
                        Snapshot(e.folder, trial.visibility + "Cued");
                    if (trial.causation == EventCausation.Self && Read("_phase").ToString() == "Cue" &&
                        (!current || Time.timeAsDouble - start > trial.goAt + 0.25))
                    {
                        if (current)
                        {
                            Require(e.monitor.GoLit && !e.rig.Released && !e.rig.AutoScheduled, "Missing Self lamp or premature release");
                            if (snapshots.Add("Self")) Snapshot(e.folder, "Self");
                        }
                        Call("UpdateTrial", true);
                    }
                    Require(Time.timeAsDouble - start < 15, "Trial timed out");
                    yield return null;
                }
                Require(Read("_state").ToString() == "Rating" && samples.Count > 0, "Missing rating or frames");
                double onset = (double)type.GetProperty("ImpactRef", Private).GetValue(e);
                if (study == 2 || (current && trial.causation == EventCausation.External))
                {
                    Require(Math.Abs(onset - start - trial.eventAt) < 0.0001, "Wrong programmed onset");
                    Require((int)Read("_digitsShown") == (trial.temporalCue ? 7 : 0), "Wrong countdown");
                    Require(!current || (!e.rig.autoArm.gameObject.activeSelf && !e.rig.autoLamp.enabled && e.rig.TriggerHidden),
                        "Unexpected hint in automatic trials");
                    if (!trial.temporalCue) Require((double)Read("_cueAt") < 0, "Cue leaked into unannounced event");
                    else Require(Math.Abs((double)Read("_cueAt") - onset + 3) < 0.02, "Countdown mistimed");
                }
                if (current)
                {
                    if (trial.causation == EventCausation.Self)
                        Require(Math.Abs((double)Read("_cueAt") - start - trial.goAt) < 0.02 && (double)Read("_pressAt") > (double)Read("_cueAt"), "Wrong Self timing");
                    Require(Math.Abs((float)Read("_durationS") - (onset - start) - 3.6) < 0.02, "Question timing varies with stimulus");
                    Require((bool)Read("_seenAtImpact") == (trial.visibility == EventVisibility.InView), "Unexpected visibility");
                    Require(!e.monitor.GoLit && e.monitor.Digit == 0, "Monitor did not reset");
                }
                float on = trial.environmentHaptics ? 1f : 0f;
                Require(samples.All(s => s.gateHand == 1f && s.gateEnv == on), "Unexpected within-trial gate change");
                Require(samples.All(s => s.sceneTime >= onset || (s.ampEnv < 0.001f && s.outputLeft < 0.001f)), "Pre-contact plate signal");
                Require(samples.All(s => Mathf.Abs(s.outputLeft - e.haptics.gain * on * s.ampEnv) < 0.0001f &&
                    Mathf.Abs(s.output - e.haptics.gain * s.ampHand - s.outputLeft) < 0.0001f), "Unexpected mixing rule");
                Require(trial.MotorRuns || samples.All(s => s.ampHand < 0.001f), "Idle tool produced motion");
                Require(!trial.noImpact || samples.All(s => s.ampEnv < 0.001f), "Stationary plate produced motion");
                Require(samples.All(s => s.filterDelayMs > 0 && !float.IsNaN(s.output)), "Bad signal");
                Require(samples.All(s => !s.clipped), "Clipping at the default gain");
                float peak = samples.Max(s => s.outputLeft);
                Require(trial.environmentHaptics ? peak > 0.05f : peak == 0f, $"Incorrect output for {trial.Code}, peak {peak}");
                if (trial.environmentHaptics)
                    Require(samples.First(s => s.outputLeft > 0.05f).sceneTime - onset < 0.06, "Late plate command");
                Require(trial.noImpact || samples.Max(s => s.ampEnv) > 0.05f, "No plate motion in analysis");
                if (trial.stimulus == EventStimulus.Hammer && !trial.noImpact)
                    for (int k = 0; k < e.rig.hammerStrikes; k++)
                    {
                        double hit = onset + k * e.rig.hammerPeriod;
                        Require(samples.Any(s => s.sceneTime >= hit && s.sceneTime < hit + 0.08 && s.ampEnv > 0.05f), "Missing hammer hit");
                    }
                Debug.Log($"[EventStudyCheck] {name} {trial.Code} peak {peak:F3}, {samples.Count} samples");
                // Wait for the UI only once the last trial frame has been checked. Rating gates are closed.
                if (e.practice && trial.number == 1) { yield return null; Snapshot(e.folder, "rating"); }
                Call("AfterTrial");
            }
            Require(Read("_state").ToString() == "Done", "Session did not complete");
            Debug.Log($"[EventStudyCheck] {name} passed");
        }
    }
}
