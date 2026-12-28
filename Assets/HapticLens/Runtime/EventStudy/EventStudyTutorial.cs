using System;
using System.Collections.Generic;
using UnityEngine;

namespace HapticLens
{
    /// <summary>
    /// The walkthrough before the first trial: the scene itself shows each part of the task (a bobbing arrow points at
    /// the part, the device drops balls on its own, the participant drops one with the left trigger), then an example of
    /// the rating screen. The right trigger goes to the next step (Enter on the keyboard). Nothing is logged.
    /// </summary>
    public partial class EventStudyExperiment
    {
        [Header("Tutorial")]
        [Tooltip("Walk the participant through the task in the scene before the first trial of the session.")]
        public bool tutorial = true;

        enum TutScene { None, Motor, AutoFront, SelfFront, AutoRear, SelfHidden, Unknown }

        sealed class TutStep
        {
            public string title, body;
            public Func<Transform> target;
            public TutScene scene;
            public bool needsDrop;  // the right trigger works only after the participant dropped a ball once
            public bool ratingDemo; // the rating screen as it appears after a trial
            public EventStimulus stim; // the event shown in the scene
            public bool cycle;      // pilot 3: ball, hammer and machine in turn, one per event
            public bool monitor;    // experiment 2: the front monitor shows the icon (and the countdown)
            public bool hideSource; // experiment 2: the neutral ring instead of the source icon
            public bool cued;       // experiment 2: 3, 2, 1 before the event
            public bool mix;        // experiment 2: icon and countdown drawn at random for each event
        }

        List<TutStep> _tut;
        int _tutStep, _tutDrops, _tutStim;
        double _tutNext, _tutCueAt;
        bool _tutRightWas = true;
        TextMesh _pointer;

        // rating screens: the scene is hidden, only the question and the scale are seen
        Camera _hiddenCam;
        int _savedMask;
        CameraClearFlags _savedClear;
        Color _savedBackground;

        List<TutStep> TutorialSteps()
        {
            if (IsExp1) return Exp1Steps();
            if (mode == Mode.Pilot3) return Pilot3Steps();
            if (mode == Mode.Exp2) return Exp2Steps();
            var steps = AllSteps();
            if (mode == Mode.Pilot2)
            {
                // the tool stays off in pilot 2: no motor step; the rating step lists the four questions
                steps.RemoveAll(x => x.scene == TutScene.Motor);
                var r = steps.Find(x => x.title == "평가");
                r.body = "시행이 끝날 때마다 네 가지를 묻습니다.\n1. 손에 느껴진 감각이 현실과 얼마나 비슷했는지 (0~100)\n2. 충돌이 일어난 것을 알아챘는지\n3. 손의 진동이 무엇 때문이라고 생각하는지\n4. 그 상황에서 진동이 적절했는지 (0~100)";
                var p = steps.Find(x => x.title == "앞쪽: 철판과 구슬");
                p.body += "\n충돌 소리가 나는 시행도 있고, 나지 않는 시행도 있습니다.";
            }
            else if (mode == Mode.Pilot1b)
            {
                var r = steps.Find(x => x.title == "평가");
                r.body = "시행이 끝날 때마다 두 가지를 묻습니다.\n1. 손에 느껴진 감각이 현실과 얼마나 비슷했는지 (0~100)\n2. 손에서 순간적인 충격 진동을 느꼈는지 (예 / 아니오)\n진동이 없는 편이 더 현실적이었다면 1번에 높은 점수를 주어도 됩니다.";
                // the blocks with the button hidden: the cue lamp moves next to the marker
                int at = steps.FindIndex(x => x.scene == TutScene.SelfFront) + 1;
                steps.Insert(at, new TutStep { title = "버튼이 없는 블록", scene = TutScene.SelfHidden, target = () => rig.markerCueLamp != null ? rig.markerCueLamp.transform : rig.fixation, needsDrop = true,
                                               body = "어떤 블록에서는 왼쪽 버튼이 보이지 않습니다.\n그때는 앞쪽 빨간 표시 옆에 노란 불이 켜집니다.\n불이 켜지면 왼손 트리거를 당겨 보세요." });
            }
            return steps;
        }

        List<TutStep> AllSteps() => new List<TutStep>
        {
            new TutStep { title = "실험 방법 안내", body = "실험에서 할 일을 장면 안에서 직접 보여 드립니다.\n노란 화살표가 가리키는 곳을 보세요." },
            new TutStep { title = "오른손: 전동공구", scene = TutScene.Motor, target = () => rig.motorHousing,
                          body = "오른손에 전동공구를 들고 있습니다.\n공구가 켜진 시행에서는 손잡이가 떨립니다.\n지금 공구가 켜져 있습니다." },
            new TutStep { title = "앞쪽: 철판과 구슬", scene = TutScene.AutoFront, target = () => rig.plate,
                          body = "앞쪽 장치에서 구슬이 떨어져 철판에 부딪힙니다.\n몇 번 떨어지는 것을 지켜보세요." },
            new TutStep { title = "직접 떨어뜨리기", scene = TutScene.SelfFront, target = () => rig.buttonCap, needsDrop = true,
                          body = "왼쪽 버튼의 노란 불이 켜지면\n왼손 트리거를 당겨 버튼을 누르세요.\n그러면 구슬이 떨어집니다. 직접 해 보세요." },
            new TutStep { title = "자동으로 떨어지는 시행", scene = TutScene.AutoFront, target = () => rig.autoLamp != null ? rig.autoLamp.transform : rig.plate,
                          body = "장치 위의 파란 불이 켜진 시행에서는\n장치가 스스로 구슬을 떨어뜨립니다.\n이때도 노란 불이 켜지면 버튼을 눌러 주세요(기록용)." },
            new TutStep { title = "등 뒤에 있는 장치", scene = TutScene.AutoRear, target = () => rig.fixation,
                          body = "어떤 시행에서는 장치가 등 뒤에 놓입니다.\n돌아보지 말고 앞의 빨간 표시를 계속 보세요.\n충돌은 손의 진동으로만 느껴질 수 있습니다." },
            new TutStep { title = "평가", body = "시행이 끝날 때마다 한 가지를 묻습니다.\n방금 손에 느껴진 감각이 현실에서 같은 상황을\n경험할 때와 얼마나 비슷했는지 0~100으로 답합니다.\n진동이 없는 편이 더 현실적이었다면 높은 점수를 주어도 됩니다." },
            new TutStep { title = "", ratingDemo = true, body = "" },
            new TutStep { title = "준비 완료", body = "이제 시행을 시작합니다.\n잘 모르겠으면 실험자에게 물어보세요." },
        };

        /// <summary>Pilot 3: the three events one by one, then the three causal contexts (the event changes each time).</summary>
        List<TutStep> Pilot3Steps()
        {
            var all = AllSteps();
            var rear = all.Find(x => x.scene == TutScene.AutoRear);
            rear.cycle = true;
            rear.body = "어떤 시행에서는 장치가 등 뒤에 놓입니다.\n돌아보지 말고 앞의 빨간 표시를 계속 보세요.\n장치가 작동해도 손에 진동이 오지 않을 수 있습니다.";
            return new List<TutStep>
            {
                all.Find(x => x.title == "실험 방법 안내"),
                all.Find(x => x.scene == TutScene.Motor),
                new TutStep { title = "앞쪽: 구슬", scene = TutScene.AutoFront, stim = EventStimulus.Ball, target = () => rig.plate,
                              body = "앞쪽 철판에서는 세 가지 중 하나가 일어납니다.\n첫째, 구슬이 떨어져 철판에 한 번 부딪힙니다.\n몇 번 지켜보세요." },
                new TutStep { title = "앞쪽: 망치", scene = TutScene.AutoFront, stim = EventStimulus.Hammer, target = () => rig.plate,
                              body = "둘째, 망치가 철판을 여러 번 두드립니다." },
                new TutStep { title = "앞쪽: 기계", scene = TutScene.AutoFront, stim = EventStimulus.Machine, target = () => rig.machine != null ? rig.machine : rig.plate,
                              body = "셋째, 철판 위의 기계가 잠시 돌아가며 떨립니다." },
                new TutStep { title = "직접 작동", scene = TutScene.SelfFront, cycle = true, target = () => rig.buttonCap, needsDrop = true,
                              body = "버튼의 노란 불이 켜지면\n왼손 트리거를 당겨 버튼을 누르세요.\n그러면 장치가 작동합니다. 직접 해 보세요." },
                new TutStep { title = "자동 작동", scene = TutScene.AutoFront, cycle = true, target = () => rig.buttonCap,
                              body = "어떤 블록에서는 버튼에 파란 불이 켜집니다.\n그러면 곧 장치가 레버를 눌러 스스로 작동합니다.\n이때는 버튼을 누르지 않아도 됩니다." },
                new TutStep { title = "원인 모름", scene = TutScene.Unknown, cycle = true, target = () => rig.plate,
                              body = "어떤 블록에서는 버튼도 파란 불도 없습니다.\n장치가 언제, 왜 작동하는지 알 수 없습니다.\n그냥 지켜보세요." },
                rear,
                RatingInstructions(),
                all.Find(x => x.ratingDemo),
                new TutStep { title = "준비 완료", body = "가끔은 아무 일도 일어나지 않는 시행도 있습니다.\n그런 때에도 느낀 그대로 답해 주세요.\n\n이제 시행을 시작합니다.\n잘 모르겠으면 실험자에게 물어보세요." },
            };
        }

        static TutStep RatingInstructions() => new TutStep
        {
            title = "평가",
            body = "손에 진동이 없을 때도 같은 기준으로 답해 주세요.\n\n1. 진동의 유무와 세기를 포함해 손의 감각이 실제 상황과 얼마나 비슷했나요? (0~100)\n2. 공구 자체의 진동 외에 철판 쪽에서 온 진동을 손에서 느꼈나요? (예 / 아니오)"
        };

        List<TutStep> Exp1Steps()
        {
            var all = AllSteps();
            bool rear = mode == Mode.RearPilot;
            var steps = new List<TutStep>
            {
                new TutStep { title = "실험 방법 안내", body =
                    (rear ? "장치는 항상 등 뒤에 있습니다." : "장치는 앞이나 등 뒤에 있습니다.") +
                    "\n구슬이 떨어지거나 망치가 여러 번 철판을 치거나 기계가 돌아갑니다.\n오른손 트리거로 다음 안내를 보세요." },
                all.Find(x => x.scene == TutScene.Motor)
            };
            if (!rear)
                steps.Add(new TutStep { title = "직접 작동", scene = TutScene.SelfFront, cycle = true,
                    target = () => monitor.countAnchor, needsDrop = true,
                    body = "모니터와 왼쪽 버튼에 노란 불이 켜지면\n왼손 트리거를 당겨 장치를 작동시켜 보세요." });
            steps.Add(new TutStep { title = "자동 작동과 숫자 예고", scene = rear ? TutScene.AutoRear : TutScene.AutoFront,
                monitor = true, hideSource = true, cued = true, cycle = true, target = () => monitor.countAnchor,
                body = "자동 작동에서는 버튼을 누르지 마세요.\n3, 2, 1 다음 박자에 첫 충격이 생기거나 기계가 작동합니다.\n고리는 어떤 장치가 작동할지 알려 주지 않습니다." });
            steps.Add(new TutStep { title = "숫자 없이 자동 작동", scene = TutScene.AutoRear, monitor = true,
                hideSource = true, cycle = true, target = () => monitor.icon.transform,
                body = "돌아보지 말고 앞쪽 모니터를 보세요.\n숫자가 없어도 장치가 작동합니다.\n장치가 작동해도 손에 진동이 오지 않을 수 있습니다." });
            steps.Add(RatingInstructions());
            steps.Add(all.Find(x => x.ratingDemo));
            steps.Add(new TutStep { title = "준비 완료",
                body = "진동이 없는 쪽이 실제 상황에 가깝다면 높은 점수를 줄 수 있습니다.\n블록 사이에는 잠시 쉬어도 됩니다." });
            return steps;
        }

        /// <summary>Experiment 2: the three events with their icons in front, the neutral ring, the countdown, then the devices behind.</summary>
        List<TutStep> Exp2Steps()
        {
            var all = AllSteps();
            Func<Transform> screen = () => monitor != null && monitor.icon != null ? monitor.icon.transform : rig.fixation;
            return new List<TutStep>
            {
                all.Find(x => x.title == "실험 방법 안내"),
                all.Find(x => x.scene == TutScene.Motor),
                new TutStep { title = "모니터와 구슬", scene = TutScene.AutoFront, monitor = true, stim = EventStimulus.Ball, target = screen,
                              body = "앞쪽 모니터에는 이번에 작동할 장치의 그림이 나옵니다.\n구슬 그림이 나오면 구슬이 떨어져 철판에 한 번 부딪힙니다.\n몇 번 지켜보세요." },
                new TutStep { title = "망치", scene = TutScene.AutoFront, monitor = true, stim = EventStimulus.Hammer, target = screen,
                              body = "망치 그림이 나오면\n망치가 철판을 여러 번 두드립니다." },
                new TutStep { title = "기계", scene = TutScene.AutoFront, monitor = true, stim = EventStimulus.Machine, target = screen,
                              body = "기계 그림이 나오면\n철판 위의 기계가 잠시 돌아가며 떨립니다." },
                new TutStep { title = "알려 주지 않는 시행", scene = TutScene.AutoFront, monitor = true, hideSource = true, cycle = true, target = screen,
                              body = "빈 고리 모양이 나오면 어떤 장치가 작동할지\n알려 주지 않는 것입니다.\n세 장치 중 하나가 작동합니다." },
                new TutStep { title = "카운트다운", scene = TutScene.AutoFront, monitor = true, cued = true, cycle = true, target = screen,
                              body = "숫자 3, 2, 1이 1초 간격으로 깜박입니다.\n1 다음 박자에 첫 충격이 생기거나 기계가 돌기 시작합니다.\n숫자가 없으면 시점을 미리 알려 주지 않습니다." },
                new TutStep { title = "등 뒤에 있는 장치", scene = TutScene.AutoRear, monitor = true, mix = true, cycle = true, target = screen,
                              body = "실험에서는 장치가 항상 등 뒤에 있습니다.\n돌아보지 말고 앞쪽 모니터를 보세요.\n그림과 숫자는 별개로 나옵니다. 장치가 작동해도 손에 진동이 오지 않을 수 있습니다." },
                RatingInstructions(),
                all.Find(x => x.ratingDemo),
                new TutStep { title = "준비 완료", body = "실험은 두 라운드로 진행하고, 라운드 사이에 쉬는 시간이 있습니다.\n\n이제 시행을 시작합니다.\n잘 모르겠으면 실험자에게 물어보세요." },
            };
        }

        /// <summary>Automatic monitor tutorial, with or without the countdown.</summary>
        void UpdateMonitorTutorial(TutStep st, double now)
        {
            if (!rig.Released && _tutCueAt < 0 && now >= _tutNext)
            {
                bool known = st.mix ? UnityEngine.Random.value < 0.5f : !st.hideSource;
                bool cued = st.mix ? UnityEngine.Random.value < 0.5f : st.cued;
                double at = now + (cued ? 3.2 : UnityEngine.Random.Range(2f, 4.5f));
                rig.ScheduleAuto(at - rig.FallSeconds, true, !IsExp1);
                if (monitor != null && st.monitor)
                {
                    if (!monitor.gameObject.activeSelf) monitor.gameObject.SetActive(true);
                    monitor.Show(TutStim(st), known);
                    monitor.Countdown(at, cued);
                }
                _tutCueAt = now;
            }
            if (rig.ImpactTime > 0 && now - rig.ImpactTime > rig.EventDurationSec + 1.5)
            {
                if (st.cycle) { _tutStim++; SetTutScene(st.scene, TutStim(st)); }
                rig.ResetEvent();
                haptics.ResetSignals();
                if (monitor != null) monitor.Clear();
                _tutCueAt = -1;
                _tutNext = now + 1.0;
            }
        }

        EventStimulus TutStim(TutStep st) => st.cycle ? EventStudyPlan.Pilot3Stimuli[_tutStim % EventStudyPlan.Pilot3Stimuli.Length] : st.stim;

        void StartTutorial()
        {
            _tut = TutorialSteps();
            _state = State.Tutorial;
            _tutRightWas = true;
            GoToStep(0);
        }

        void GoToStep(int i)
        {
            _tutStep = i;
            _tutDrops = 0;
            _tutStim = 0;
            _tutCueAt = -1;
            _tutNext = Time.timeAsDouble + 1.0;
            _armedAt = Time.unscaledTime + 0.8f;
            var st = _tut[i];
            SetTutScene(st.scene, TutStim(st));
            HideWorld(st.ratingDemo);
            ShowTutPage();
        }

        void EndTutorial()
        {
            SetTutScene(TutScene.None);
            HideWorld(false);
            if (_pointer != null) _pointer.gameObject.SetActive(false);
            _tut = null;
            Enter(State.Intro);
        }

        void SetTutScene(TutScene scene, EventStimulus stim = EventStimulus.Ball)
        {
            rig.StopMotor(true);
            rig.Cue(false);
            haptics.gateHand = haptics.gateEnv = 0f;
            haptics.Silence();
            if (monitor != null) monitor.Clear();
            if (scene == TutScene.None) return;
            var t = new EventTrial
            {
                number = 0, blockName = "tutorial", kind = EventTrialKind.Practice, connectivity = EventConnectivity.Disconnected,
                causation = scene == TutScene.SelfFront || scene == TutScene.SelfHidden ? EventCausation.Self
                          : scene == TutScene.Unknown ? EventCausation.Unknown : EventCausation.External,
                triggerHidden = scene == TutScene.SelfHidden || scene == TutScene.Unknown || (UsesMonitor && scene != TutScene.SelfFront),
                visibility = scene == TutScene.AutoRear || mode == Mode.RearPilot ? EventVisibility.OutOfView : EventVisibility.InView,
                device = scene == TutScene.Motor ? EventDeviceState.Operating : EventDeviceState.Idle,
                environmentHaptics = scene != TutScene.Motor, stimulus = stim,
                sound = mode == Mode.Pilot2, // the tutorial lets the participant hear the impact once
            };
            ConfigureRig(t);
            if (IsExp1 && scene == TutScene.SelfFront) monitor.Show(stim, false);
            haptics.ResetSignals();
            haptics.gateHand = scene == TutScene.Motor ? 1f : 0f;
            haptics.gateEnv = scene == TutScene.Motor ? 0f : 1f;
            if (scene == TutScene.Motor) rig.StartMotor();
        }

        void UpdateTutorial(bool leftTrigger)
        {
            var st = _tut[_tutStep];
            double now = Time.timeAsDouble;

            // the device: a drop every few seconds (automatic), or on the participant's left trigger
            if (UsesMonitor && st.monitor) UpdateMonitorTutorial(st, now);
            else if (st.scene != TutScene.None && st.scene != TutScene.Motor)
            {
                bool self = st.scene == TutScene.SelfFront || st.scene == TutScene.SelfHidden;
                bool unknown = st.scene == TutScene.Unknown;
                bool cued = self || (!unknown && ExternalPress); // pilot 3: the automatic drop asks for no press
                if (!rig.Released && _tutCueAt < 0 && now >= _tutNext)
                {
                    _tutCueAt = now;
                    if (cued) rig.Cue(true);
                    else if (!unknown && !self) rig.Cue(true, true); // pilot 3 External: blue, nothing to press
                    if (unknown) rig.ScheduleAuto(now + UnityEngine.Random.Range(0.8f, 2.6f), true, false); // no arm, no lamp
                    else if (!self) rig.ScheduleAuto(now + 1.4);
                }
                if (cued && _tutCueAt > 0 && leftTrigger)
                {
                    rig.PressButton();
                    if (self && !rig.Released) rig.Release();
                }
                if (self && _tutCueAt > 0 && !rig.Released && now - _tutCueAt > pressReminderSec)
                {
                    _tutCueAt = now - 0.001; // blink again after another interval
                    rig.Remind();
                }
                if (rig.Released && _tutCueAt > 0)
                {
                    rig.Cue(false);
                    _tutCueAt = -2; // released, waiting for the impact
                }
                if (rig.ImpactTime > 0 && now - rig.ImpactTime > 2.5)
                {
                    if (self) { _tutDrops++; ShowTutPage(); }
                    if (st.cycle) { _tutStim++; SetTutScene(st.scene, TutStim(st)); }
                    rig.ResetEvent();
                    haptics.ResetSignals(); // the ball jumps back up: the next frame is the new reference
                    _tutCueAt = -1;
                    _tutNext = now + (self ? 1.0 : 1.5);
                }
            }

            if (st.ratingDemo) ShowTutPage(); // the knob moves by itself
            UpdatePointer(st);

            bool right = RightTriggerHeld();
            bool next = right && !_tutRightWas && Time.unscaledTime >= _armedAt && (!st.needsDrop || _tutDrops > 0);
            _tutRightWas = right;
            if (DesktopInput.KeyDown(KeyCode.Return)) next = true;
            if (DesktopInput.KeyDown(KeyCode.Backspace) && _tutStep > 0) { GoToStep(_tutStep - 1); return; }
            if (!next) return;
            if (_tutStep + 1 < _tut.Count) GoToStep(_tutStep + 1);
            else EndTutorial();
        }

        void ShowTutPage()
        {
            var st = _tut[_tutStep];
            string count = $"{_tutStep + 1} / {_tut.Count}";
            if (st.ratingDemo)
            {
                var realism = Array.Find(items, x => x.key == "realism") ?? items[0];
                float v = 50f + 40f * Mathf.Sin(Time.unscaledTime * 1.3f);
                _screen.ShowSlider("예시: 시행이 끝나면 이렇게 보입니다", realism.question, v, realism.low, realism.high,
                                   $"스틱을 좌우로 움직여 조절하고, 트리거로 확인합니다.\n막대의 시작 위치는 매번 무작위로 정해집니다.\n오른손 트리거: 다음      {count}");
                return;
            }
            string footer = st.needsDrop && _tutDrops == 0
                ? $"노란 불이 켜지면 왼손 트리거를 당겨 보세요      {count}"
                : st.needsDrop ? $"잘했습니다! 한 번 더 해 보거나 오른손 트리거로 넘어가세요      {count}"
                : $"오른손 트리거: 다음      {count}";
            _screen.ShowText(st.title, st.body, footer);
        }

        // ------------------------------------------------------------------ arrow

        void UpdatePointer(TutStep st)
        {
            var target = st.target != null ? st.target() : null;
            if (target == null || st.ratingDemo)
            {
                if (_pointer != null) _pointer.gameObject.SetActive(false);
                return;
            }
            EnsurePointer();
            _pointer.gameObject.SetActive(true);
            float t = Time.unscaledTime;
            var head = Camera.main != null ? Camera.main.transform : null;
            Vector3 p = target.position + Vector3.up * (0.07f + 0.025f * (1f + Mathf.Sin(t * 5f)));
            _pointer.transform.position = p;
            if (head != null)
            {
                Vector3 look = p - head.position;
                look.y = 0f;
                if (look.sqrMagnitude > 1e-6f) _pointer.transform.rotation = Quaternion.LookRotation(look, Vector3.up);
            }
            _pointer.color = Color.Lerp(new Color(1f, 0.85f, 0.1f), new Color(1f, 0.5f, 0.05f), 0.5f + 0.5f * Mathf.Sin(t * 6f));
        }

        void EnsurePointer()
        {
            if (_pointer != null) return;
            var go = new GameObject("[Tutorial Arrow]") { layer = 5 }; // UI layer: the lens cameras never see it
            _pointer = go.AddComponent<TextMesh>();
            var font = Font.CreateDynamicFontFromOSFont(new[] { "Malgun Gothic", "맑은 고딕", "Arial" }, 96);
            _pointer.font = font;
            go.GetComponent<MeshRenderer>().sharedMaterial = font.material;
            _pointer.text = "▼";
            _pointer.color = new Color(1f, 0.78f, 0.2f); // the accent colour of the participant's screen
            _pointer.fontSize = 96;
            _pointer.characterSize = 0.0022f;
            _pointer.anchor = TextAnchor.LowerCenter;
            _pointer.alignment = TextAlignment.Center;
        }

        // ------------------------------------------------------------------ rating view

        /// <summary>Rating screens: the headset shows only the UI layer (question and scale) on a dark background.</summary>
        void HideWorld(bool hide)
        {
            if (_screen != null) _screen.SetBoard(!hide);
            if (hide)
            {
                var c = Camera.main;
                if (c == null || _hiddenCam != null) return;
                _hiddenCam = c;
                _savedMask = c.cullingMask;
                _savedClear = c.clearFlags;
                _savedBackground = c.backgroundColor;
                c.cullingMask = 1 << 5;
                c.clearFlags = CameraClearFlags.SolidColor;
                c.backgroundColor = new Color(0.04f, 0.04f, 0.05f);
            }
            else if (_hiddenCam != null)
            {
                _hiddenCam.cullingMask = _savedMask;
                _hiddenCam.clearFlags = _savedClear;
                _hiddenCam.backgroundColor = _savedBackground;
                _hiddenCam = null;
            }
        }

        void TutorialGui()
        {
            GUILayout.BeginHorizontal();
            GUI.enabled = _state == State.Intro || _state == State.Ready;
            if (GUILayout.Button("Tutorial", GUILayout.Height(24f))) StartTutorial();
            GUI.enabled = _state == State.Tutorial;
            if (GUILayout.Button("Next step (Enter)", GUILayout.Height(24f))) { if (_tutStep + 1 < _tut.Count) GoToStep(_tutStep + 1); else EndTutorial(); }
            if (GUILayout.Button("End tutorial", GUILayout.Height(24f))) EndTutorial();
            GUI.enabled = true;
            if (_state == State.Tutorial && _tut != null) GUILayout.Label($"tutorial step {_tutStep + 1} / {_tut.Count}: {_tut[_tutStep].title}", _style);
            GUILayout.EndHorizontal();
        }
    }
}
