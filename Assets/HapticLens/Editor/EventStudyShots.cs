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
    /// <summary>
    /// Pictures of what the participant sees in the event study, for checking the look of the scene without a headset.
    /// Batch mode with graphics, the project closed, without -quit:
    /// <c>Unity.exe -batchmode -force-d3d11 -projectPath . -executeMethod HapticLens.EditorTools.EventStudyShots.Run</c>
    /// (add <c>-rebuildEventStudy</c> to build the scene first). The PNGs go to Library/EventStudyShots.
    /// </summary>
    [InitializeOnLoad]
    public static class EventStudyShots
    {
        const string Key = "HapticLens.EventStudyShots";
        const string OutDir = "Library/EventStudyShots";
        const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

        static EventStudyShots()
        {
            if (Application.isBatchMode) EditorApplication.playModeStateChanged += StateChanged;
        }

        public static void Run()
        {
            if (!Application.isBatchMode) throw new InvalidOperationException("Batch mode only");
            if (Environment.GetCommandLineArgs().Contains("-rebuildEventStudy")) EventStudyBuilder.Build();
            EditorSceneManager.OpenScene(EventStudyBuilder.ScenePath);
            SessionState.SetInt(Key, 1);
            EditorApplication.EnterPlaymode();
        }

        static void StateChanged(PlayModeStateChange state)
        {
            int run = SessionState.GetInt(Key, 0);
            if (run == 0) return;
            if (state == PlayModeStateChange.EnteredPlayMode)
            {
                var e = UnityEngine.Object.FindAnyObjectByType<EventStudyExperiment>();
                if (e == null) { EditorApplication.Exit(1); return; }
                e.StartCoroutine(Guard(Shoot(e)));
            }
            else if (state == PlayModeStateChange.EnteredEditMode)
            {
                SessionState.EraseInt(Key);
                EditorApplication.Exit(run == 1 ? 0 : 1);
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

        static IEnumerator Wait(int frames)
        {
            for (int i = 0; i < frames; i++) yield return null;
        }

        static IEnumerator Shoot(EventStudyExperiment e)
        {
            Directory.CreateDirectory(OutDir);
            foreach (var f in Directory.GetFiles(OutDir, "*.png")) File.Delete(f);
            Time.captureFramerate = 72;
            e.haptics.outputs.Clear();
            e.tutorial = e.practice = false;
            e.folder = Path.GetFullPath(OutDir + "/log");
            var type = typeof(EventStudyExperiment);
            object Read(string key) => type.GetField(key, Private).GetValue(e);
            void Call(string key, params object[] args) => type.GetMethod(key, Private).Invoke(e, args);
            var head = e.rig.head;
            var rig = e.rig;

            // ---------------------------------------------------------------- experiment 1: pages and the scene
            e.mode = EventStudyExperiment.Mode.Pilot3;
            yield return null;
            e.StartSession();
            yield return Wait(4);
            Snap(head, "01_e1_intro_page", 0f, 0f, 60f);
            var plan = new List<EventTrial>((List<EventTrial>)Read("_plan"));
            var screen = (RegionExperimentScreen)Read("_screen");
            e.enabled = false; // the pictures set the scene themselves from here on
            screen.Hide();

            EventTrial Pick(Func<EventTrial, bool> f) => plan.First(f);
            var selfBall = Pick(t => t.causation == EventCausation.Self && t.visibility == EventVisibility.InView && t.stimulus == EventStimulus.Ball && !t.noImpact && t.device == EventDeviceState.Idle);
            Call("ConfigureRig", selfBall);
            rig.Cue(true);
            yield return Wait(3);
            Snap(head, "02_e1_front_wide_self_ball", 0f, 30f, 75f);
            Snap(head, "03_e1_rig_ball_close", 0f, 36f, 32f);
            Snap(head, "04_e1_button_cue", -66f, 50f, 30f);
            Snap(head, "05_e1_tool_right", 66f, 47f, 30f);
            Snap(head, "06_e1_left_side_wide", -60f, 35f, 75f);
            Snap(head, "30_room_front", 0f, 0f, 95f);
            Snap(head, "31_room_left", -90f, 0f, 95f);
            Snap(head, "32_room_right", 90f, 0f, 95f);
            Snap(head, "33_room_back", 180f, 0f, 95f);
            Snap(head, "34_room_ceiling", 0f, -70f, 95f);

            var extHammer = Pick(t => t.causation == EventCausation.External && t.visibility == EventVisibility.InView && t.stimulus == EventStimulus.Hammer && !t.noImpact && t.device == EventDeviceState.Operating);
            Call("ConfigureRig", extHammer);
            rig.Cue(true, true);
            rig.StartMotor();
            rig.Release();
            yield return Wait(10);
            Snap(head, "07_e1_rig_hammer_close", 0f, 36f, 32f);
            Snap(head, "08_e1_front_wide_external_hammer", 0f, 30f, 75f);

            var unkMachine = Pick(t => t.causation == EventCausation.Unknown && t.visibility == EventVisibility.InView && t.stimulus == EventStimulus.Machine && !t.noImpact);
            Call("ConfigureRig", unkMachine);
            rig.Release();
            yield return Wait(20);
            Snap(head, "09_e1_rig_machine_close", 0f, 36f, 32f);
            Snap(head, "10_e1_front_wide_unknown_machine", 0f, 30f, 75f);

            var rear = Pick(t => t.causation == EventCausation.External && t.visibility == EventVisibility.OutOfView && t.stimulus == EventStimulus.Ball && !t.noImpact);
            Call("ConfigureRig", rear);
            yield return Wait(3);
            Snap(head, "11_e1_front_wide_rig_behind", 0f, 30f, 75f);
            Snap(head, "12_e1_rear_wide", 180f, 30f, 75f);

            // ---------------------------------------------------------------- experiment 2: the monitor
            e.mode = EventStudyExperiment.Mode.Exp2;
            var exp2 = EventStudyPlan.MakeExp2(1, false);
            var monitor = e.monitor;
            if (monitor != null)
            {
                monitor.gameObject.SetActive(true);
                Call("ConfigureRig", exp2.First(t => t.stimulus == EventStimulus.Ball));
                yield return Wait(2);
                var shows = new (EventStimulus stim, bool known, double left, string name)[]
                {
                    (EventStimulus.Ball, true, 2.9, "ball_3"), (EventStimulus.Hammer, true, 1.9, "hammer_2"),
                    (EventStimulus.Machine, true, 0.9, "machine_1"), (EventStimulus.Ball, false, 9.0, "unknown_uncued"),
                };
                int n = 13;
                foreach (var s in shows)
                {
                    monitor.Show(s.stim, s.known);
                    monitor.Countdown(Time.timeAsDouble + s.left, s.left < 4);
                    yield return Wait(2);
                    Snap(head, $"{n++}_e2_monitor_{s.name}", 0f, 26f, 22f);
                }
                Snap(head, $"{n}_e2_front_wide", 0f, 26f, 75f);
                monitor.Clear();
            }

            // ---------------------------------------------------------------- pages
            var realism = Array.Find(e.items, x => x.key == "realism");
            var detect = Array.Find(e.items, x => x.key == "impact_detected");
            screen.ShowText("라운드 1 / 2", "장치는 등 뒤에 있고, 시행마다 구슬, 망치, 기계 중 하나가 작동합니다. 돌아보지 말고 앞쪽 모니터를 봐 주세요.\n\n모니터에 장치 그림이 나오면 그 장치가 작동합니다. 빈 고리 모양이 나오면 어떤 장치인지 알려 주지 않는 것입니다.", "다 읽었으면 트리거를 당기세요");
            screen.Follow(head);
            yield return Wait(2);
            Snap(head, "20_page_text", 0f, 0f, 60f);
            Call("HideWorld", true);
            screen.ShowSlider("1 / 2", realism.question, 63f, realism.low, realism.high, "스틱: 좌우로 조절      트리거: 확인");
            screen.Follow(head);
            yield return Wait(2);
            Snap(head, "21_page_slider", 0f, 0f, 60f);
            screen.ShowOptions("2 / 2", detect.question, detect.options, 0, "스틱: 좌우로 선택      트리거: 확인      B: 이전");
            screen.Follow(head);
            yield return Wait(2);
            Snap(head, "22_page_options", 0f, 0f, 60f);
            // the numbered boxes of the region experiment use the same screen
            screen.ShowRating("방금 장면 평가  1 / 3", "손에 느껴진 진동이 장면과 얼마나 잘 어울렸습니까?", 7, 4, "1\n전혀 어울리지 않음", "7\n매우 잘 어울림", "스틱: 좌우로 선택      트리거: 확인");
            screen.Follow(head);
            yield return Wait(2);
            Snap(head, "23_page_boxes", 0f, 0f, 60f);
            Call("HideWorld", false);
            Debug.Log("[EventStudyShots] done");
        }

        /// <summary>One picture from the head's place, turned by yaw and pitch (degrees, pitch down), with what the head camera shows.</summary>
        static void Snap(Camera head, string name, float yaw, float pitch, float fov)
        {
            const int w = 1280, h = 960;
            var go = new GameObject("[Shot Camera]");
            var cam = go.AddComponent<Camera>();
            cam.CopyFrom(head);
            cam.stereoTargetEye = StereoTargetEyeMask.None;
            cam.transform.SetPositionAndRotation(head.transform.position, Quaternion.Euler(pitch, yaw, 0f));
            cam.fieldOfView = fov;
            cam.nearClipPlane = 0.05f;
            var rt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { antiAliasing = 8 };
            cam.targetTexture = rt;
            cam.Render();
            var prev = RenderTexture.active;
            RenderTexture.active = rt;
            var tex = new Texture2D(w, h, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            tex.Apply();
            RenderTexture.active = prev;
            File.WriteAllBytes(Path.Combine(OutDir, name + ".png"), tex.EncodeToPNG());
            cam.targetTexture = null;
            UnityEngine.Object.Destroy(rt);
            UnityEngine.Object.Destroy(tex);
            UnityEngine.Object.Destroy(go);
        }
    }
}
