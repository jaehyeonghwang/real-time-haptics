using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR;

namespace HapticLens
{
    /// <summary>
    /// The Study 1 / pilot workplace: a U-shaped bench around the participant, a power tool in the right hand (it
    /// follows the right controller), a drop button on the bench under the left hand, and the impact rig (steel plate,
    /// hopper with a steel ball, pendulum hammer, automatic dispenser arm) that the experiment places per trial:
    /// <list type="bullet">
    /// <item>Visibility: in front (in view while the participant looks at the marker on the bench) or behind (the same
    /// spot mirrored, out of view). The scene makes no sound: the cue is the lamp, the event is seen or not.</item>
    /// <item>Connectivity: the rig stands on a bench piece that closes the bench (Connected) or on its own pedestal in
    /// a gap of the bench (Disconnected; the pilot uses this only).</item>
    /// <item>Causation: Self = the left trigger (the drop button) opens the hopper / latch; External = the dispenser
    /// arm does it on its own schedule (the button only records). A label on the button panel and the arm's lamp say
    /// which.</item>
    /// <item>Device: the tool's motor runs (reciprocating jolts at 5 Hz, a spinning chuck) or not.</item>
    /// </list>
    /// Every motion is scripted (no physics) so that every trial shows, and the lens sees, exactly the same event.
    /// The rig is the only thing on <see cref="eventLayer"/>, the tool the only thing on <see cref="handLayer"/>
    /// (<see cref="EventStudyHaptics"/>).
    /// </summary>
    public class EventStudyRig : MonoBehaviour
    {
        // Only the moving plate is in the new experiments' phase image. The other
        // parts of the apparatus remain visible to the participant on eventLayer.
        public const int PlateLayer = 28;
        [Header("Participant")]
        public Camera head;
        public Transform leftHand, rightHand;
        [Tooltip("Where each hand belongs at the start of a trial: the left on the drop button, the right (with the tool) over the tool rest.")]
        public Transform leftTarget, rightTarget;
        [Tooltip("A hand counts as in place within this distance of its target, metres (headset only).")]
        public float handTolerance = 0.25f;
        public Transform fixation;
        [Tooltip("Looking at the marker: head forward within this angle of it, degrees.")]
        public float fixationToleranceDeg = 25f;

        [Header("Impact rig")]
        public Transform plateRig;
        public Transform plate;
        public Transform ball;
        [Tooltip("Local y (in plateRig) of the ball's centre resting on the plate.")]
        public float ballRestY = 0.05f;
        public Transform hopperFlap;
        public Transform pendulum;
        [Tooltip("The pendulum with its gantry (hidden when a session uses the ball only).")]
        public GameObject pendulumAssembly;
        public float pendulumRaisedDeg = 65f;
        public Transform latch;
        public Transform autoArm;
        public float autoArmParkedDeg = -40f, autoArmPressDeg = 25f;
        public Renderer autoLamp;
        [Range(0, 31)] public int eventLayer = 29;

        [Header("Pilot 3 stimuli: ball (single impact), hammer (repeated impact), machine (continuous vibration)")]
        [Tooltip("Hopper tube, flap and ball: shown in ball (and pendulum) trials.")]
        public GameObject ballAssembly;
        public GameObject hammerAssembly, machineAssembly;
        [Tooltip("The hammer's pivot: the head rests on the plate, +x rotation lifts it.")]
        public Transform hammer;
        public float hammerLiftDeg = 35f;
        [Tooltip("Time between strikes, seconds (the first strike one period after the start).")]
        public float hammerPeriod = 0.28f;
        public int hammerStrikes = 5;
        [Tooltip("Plate ringing amplitude, metres, per hammer strike.")]
        public float hammerRing = 0.005f;
        [Tooltip("The machine standing on the plate, and its eccentric rotor (spins about its local y).")]
        public Transform machine, machineRotor;
        [Tooltip("Rotor speed = vibration frequency, Hz.")]
        public float machineHz = 12f;
        public float machineSec = 1.6f, machineSpinUp = 0.15f;
        [Tooltip("Vibration amplitude, metres: the plate (vertical) and the machine body (circular, horizontal).")]
        public float machinePlate = 0.0025f, machineShake = 0.0015f;

        [Header("Placement")]
        public Transform frontMount, rearMount;
        public GameObject frontBridge, rearBridge, frontStand, rearStand;

        [Header("Tool (right hand) and drop button (left hand)")]
        public Transform tool;
        public Transform motorHousing;
        public Transform flywheel;
        public Vector3 flywheelAxis = Vector3.forward;
        public Transform buttonCap;
        public Renderer cueLamp;
        [Tooltip("The drop button on the left (housing, cap, lamp): hidden in trials with the button hidden.")]
        public GameObject triggerDevice;
        [Tooltip("Cue lamp next to the marker in front: used instead of the button's lamp when the button is hidden.")]
        public Renderer markerCueLamp;
        public Transform statusAnchor;
        [Range(0, 31)] public int handLayer = 30;

        [Header("Motion")]
        public float plateRingHz = 9f;
        public float plateRingTau = 0.25f;
        [Tooltip("Plate ringing amplitude, metres, for a strength-1 impact (ball / pendulum).")]
        public float ballRing = 0.006f, pendulumRing = 0.01f;
        public float ballRestitution = 0.4f;
        public float pendulumSwingSec = 0.3f;
        public float motorJoltHz = 5f;
        public float motorJolt = 0.004f;
        public float flywheelRevPerSec = 3.3f;

        [Header("Sound (pilot 2: only in trials with sound)")]
        [Tooltip("Plays the impacts at the plate (3D). Created at start when empty.")]
        public AudioSource impactAudio;
        [Range(0f, 1f)] public float impactVolume = 0.9f;
        /// <summary>Impacts are audible in this trial (set by Configure from the trial).</summary>
        public bool SoundOn { get; set; }

        // ------------------------------------------------------------------ state

        public EventTrial Trial { get; private set; }
        public bool Released { get; private set; }
        public double ReleaseTime { get; private set; } = -1;
        /// <summary>Time of the first impact (-1 before).</summary>
        public double ImpactTime { get; private set; } = -1;
        public double PlannedImpactTime => Released ? ReleaseTime + FirstImpactDelay : -1;
        public float MotorLevel { get; private set; }
        public bool AutoScheduled => _autoAt > 0;
        public bool CueLit { get; private set; }

        public bool HeadOnFixation
        {
            get
            {
                if (head == null || fixation == null) return true;
                var h = head.transform;
                return Vector3.Angle(h.forward, fixation.position - h.position) <= fixationToleranceDeg;
            }
        }

        /// <summary>The plate's centre inside the head camera's view (with a margin).</summary>
        public bool PlateInView => InHeadView(plate);

        public bool InHeadView(Transform target)
        {
            if (head == null || target == null || !target.gameObject.activeInHierarchy) return false;
            var v = head.WorldToViewportPoint(target.position);
            return v.z > 0f && v.x > 0.03f && v.x < 0.97f && v.y > 0.03f && v.y < 0.97f;
        }

        /// <summary>Left hand on the drop button, right hand (the tool) over the tool rest.</summary>
        public bool HandsInPlace
        {
            get
            {
                if (!XRSettings.isDeviceActive) return true; // desktop test
                return LeftInPlace && RightInPlace;
            }
        }

        public bool LeftInPlace => !XRSettings.isDeviceActive || TriggerHidden || Near(leftHand, leftTarget);

        /// <summary>The drop button is not shown in this trial (the left hand need not be at it).</summary>
        public bool TriggerHidden { get; private set; }

        Renderer ActiveCue => TriggerHidden && markerCueLamp != null ? markerCueLamp : cueLamp;
        public bool RightInPlace => !XRSettings.isDeviceActive || Near(rightHand, rightTarget);

        bool Near(Transform a, Transform b) => a != null && b != null && a.gameObject.activeInHierarchy && Vector3.Distance(a.position, b.position) <= handTolerance;

        /// <summary>Head yaw relative to the direction of the marker (degrees, + right).</summary>
        public float HeadYawFromFixation
        {
            get
            {
                if (head == null || fixation == null) return 0f;
                Vector3 f = Vector3.ProjectOnPlane(head.transform.forward, Vector3.up);
                Vector3 g = Vector3.ProjectOnPlane(fixation.position - head.transform.position, Vector3.up);
                return Vector3.SignedAngle(g, f, Vector3.up);
            }
        }

        struct Impact { public float at, strength; public bool played; }

        readonly List<Impact> _impacts = new List<Impact>();
        Vector3 _ballStart, _plateRest, _housingRest, _capRest;
        double _pressedAt = -1;
        Quaternion _plateRot, _housingRot, _flapRot, _latchRot, _pendulumRot, _armRot, _hammerRot, _machineRot, _rotorRest, _flywheelRest;
        Vector3 _machineRest;
        Color _cueColor = CueColor;
        TextMesh _status;
        MaterialPropertyBlock _mpb; // created on first use: Unity objects cannot be made in a field initializer
        double _autoAt = -1, _motorTime;
        bool _motorOn, _cueOn;
        double _blinkUntil = -1;
        float FirstImpactDelay => Trial.stimulus == EventStimulus.Ball ? BallFallSec
            : Trial.stimulus == EventStimulus.Hammer ? hammerPeriod
            : Trial.stimulus == EventStimulus.Machine ? MachineOnset : pendulumSwingSec;
        // For the machine the start of the spin-up is the event, with no fall time.
        const float MachineOnset = 0f;
        float BallFallSec => Mathf.Sqrt(2f * Mathf.Max(0.01f, _ballStart.y - ballRestY) / 9.81f);

        static readonly Color LampOff = new Color(0.15f, 0.15f, 0.16f);
        static readonly Color CueColor = new Color(1f, 0.82f, 0.15f);
        static readonly Color SelfColor = new Color(0.35f, 0.9f, 0.45f);
        static readonly Color AutoColor = new Color(0.35f, 0.65f, 1f);

        void Awake()
        {
            if (head == null) head = Camera.main;
            _ballStart = ball.localPosition;
            _plateRest = plate.localPosition;
            _plateRot = plate.localRotation;
            if (motorHousing != null) { _housingRest = motorHousing.localPosition; _housingRot = motorHousing.localRotation; }
            if (hopperFlap != null) _flapRot = hopperFlap.localRotation;
            if (latch != null) _latchRot = latch.localRotation;
            _pendulumRot = pendulum.localRotation;
            if (autoArm != null) _armRot = autoArm.localRotation;
            if (hammer != null) _hammerRot = hammer.localRotation;
            if (machine != null) { _machineRest = machine.localPosition; _machineRot = machine.localRotation; }
            if (machineRotor != null) _rotorRest = machineRotor.localRotation;
            if (flywheel != null) _flywheelRest = flywheel.localRotation;
            if (buttonCap != null) _capRest = buttonCap.localPosition;

            if (statusAnchor != null)
            {
                var go = new GameObject("Status Label") { layer = 5 };
                go.transform.SetParent(statusAnchor, false);
                _status = go.AddComponent<TextMesh>();
                var font = Font.CreateDynamicFontFromOSFont(new[] { "Malgun Gothic", "맑은 고딕", "Apple SD Gothic Neo", "Noto Sans CJK KR", "Arial" }, 64);
                _status.font = font;
                go.GetComponent<MeshRenderer>().sharedMaterial = font.material;
                _status.fontSize = 64;
                _status.characterSize = 0.0028f;
                _status.anchor = TextAnchor.MiddleCenter;
                _status.alignment = TextAlignment.Center;
            }
            ResetEvent();
            SetLamp(cueLamp, LampOff);
            SetLamp(markerCueLamp, LampOff);
            SetLamp(autoLamp, LampOff);
            SetupAudio();
        }

        /// <summary>A 3D source on the plate and a procedural "steel ball on steel plate" clip: a short noise click
        /// and the plate's inharmonic partials, each decaying on its own.</summary>
        void SetupAudio()
        {
            if (impactAudio == null) impactAudio = plate.gameObject.AddComponent<AudioSource>();
            impactAudio.playOnAwake = false;
            impactAudio.spatialBlend = 1f;
            impactAudio.dopplerLevel = 0f;
            impactAudio.rolloffMode = AudioRolloffMode.Logarithmic;
            impactAudio.minDistance = 0.6f;
            impactAudio.maxDistance = 8f;
            int rate = AudioSettings.outputSampleRate > 0 ? AudioSettings.outputSampleRate : 48000;
            int n = (int)(rate * 0.6f);
            var data = new float[n];
            float[] hz = { 1180f, 2370f, 3460f, 5210f, 7020f, 8900f };
            float[] tau = { 0.22f, 0.14f, 0.09f, 0.06f, 0.035f, 0.02f };
            float[] amp = { 1f, 0.75f, 0.55f, 0.4f, 0.25f, 0.15f };
            var rng = new System.Random(5);
            float peak = 1e-6f;
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)rate, v = 0f;
                for (int k = 0; k < hz.Length; k++) v += amp[k] * Mathf.Exp(-t / tau[k]) * Mathf.Sin(2f * Mathf.PI * hz[k] * t + k);
                v += 1.5f * Mathf.Exp(-t / 0.002f) * (float)(rng.NextDouble() * 2.0 - 1.0); // contact click
                v *= Mathf.Clamp01(t / 0.0005f);
                data[i] = v;
                peak = Mathf.Max(peak, Mathf.Abs(v));
            }
            for (int i = 0; i < n; i++) data[i] *= 0.9f / peak;
            impactAudio.clip = AudioClip.Create("Steel Impact", n, 1, rate, false);
            impactAudio.clip.SetData(data, 0);
        }

        void PlayImpact(float strength)
        {
            if (!SoundOn || strength <= 0f || impactAudio == null || impactAudio.clip == null) return;
            impactAudio.pitch = 1f + 0.03f * (strength - 0.5f);
            impactAudio.PlayOneShot(impactAudio.clip, impactVolume * Mathf.Sqrt(Mathf.Clamp01(strength))); // bounces stay audible
        }

        // ------------------------------------------------------------------ trial control

        /// <summary>Sets the scene for a trial (rig placement, support, labels) and resets the event.</summary>
        public void Configure(EventTrial t)
        {
            Trial = t;
            SoundOn = t.sound;
            TriggerHidden = t.triggerHidden;
            if (triggerDevice != null) triggerDevice.SetActive(!t.triggerHidden);
            if (markerCueLamp != null) markerCueLamp.gameObject.SetActive(t.triggerHidden && t.causation != EventCausation.Unknown);
            bool front = t.visibility == EventVisibility.InView;
            var mount = front ? frontMount : rearMount;
            if (mount != null) plateRig.SetPositionAndRotation(mount.position, mount.rotation);
            bool connected = t.connectivity == EventConnectivity.Connected;
            // the bench is whole except where the rig stands on its own pedestal
            if (frontBridge != null) frontBridge.SetActive(!front || connected);
            if (rearBridge != null) rearBridge.SetActive(front || connected);
            if (frontStand != null) frontStand.SetActive(front && !connected);
            if (rearStand != null) rearStand.SetActive(!front && !connected);
            bool self = t.causation == EventCausation.Self, external = t.causation == EventCausation.External;
            if (autoArm != null) autoArm.gameObject.SetActive(external);
            if (autoLamp != null) autoLamp.gameObject.SetActive(external);
            SetLamp(autoLamp, external ? AutoColor : LampOff);
            if (ballAssembly != null) ballAssembly.SetActive(t.stimulus == EventStimulus.Ball || t.stimulus == EventStimulus.Pendulum);
            if (hammerAssembly != null) hammerAssembly.SetActive(t.stimulus == EventStimulus.Hammer);
            if (machineAssembly != null) machineAssembly.SetActive(t.stimulus == EventStimulus.Machine);
            if (_status != null)
            {
                bool ball = t.stimulus == EventStimulus.Ball;
                string subj = ball ? "구슬이" : "진자가", obj = ball ? "구슬을" : "진자를";
                // pilot 3 (no press in External): one wording for the three stimuli of a block
                _status.text = !ExternalPress
                    ? self ? "직접 작동\n노란 불이 켜지면 왼손 트리거로\n버튼을 눌러 장치를 작동시키세요."
                           : "자동 작동\n파란 불이 켜지면 곧 장치가\n레버를 눌러 스스로 작동합니다.\n버튼은 누르지 않아도 됩니다."
                    : self ? $"직접 떨어뜨리기\n왼손 트리거로 버튼을 누르면\n{subj} 떨어집니다."
                    : $"자동으로 떨어짐\n장치가 {obj} 떨어뜨립니다.\n(버튼은 기록용입니다.)";
                _status.color = self ? SelfColor : AutoColor;
                _status.gameObject.SetActive(!t.triggerHidden);
            }
            StopMotor(true);
            _motorTime = 0;
            if (flywheel != null) flywheel.localRotation = _flywheelRest;
            if (motorHousing != null) motorHousing.SetLocalPositionAndRotation(_housingRest, _housingRot);
            Cue(false);
            ResetEvent();
        }

        public void ResetEvent()
        {
            Released = false;
            ReleaseTime = -1;
            ImpactTime = -1;
            _autoAt = -1;
            _autoRelease = _autoArm = true;
            _pressedAt = -1;
            _impacts.Clear();
            ball.localPosition = _ballStart;
            ball.gameObject.SetActive(true);
            plate.localPosition = _plateRest;
            plate.localRotation = _plateRot;
            if (hopperFlap != null) hopperFlap.localRotation = _flapRot;
            if (latch != null) latch.localRotation = _latchRot;
            pendulum.localRotation = _pendulumRot * Quaternion.Euler(pendulumRaisedDeg, 0f, 0f);
            if (hammer != null) hammer.localRotation = _hammerRot;
            if (machine != null) machine.SetLocalPositionAndRotation(_machineRest, _machineRot);
            if (machineRotor != null) machineRotor.localRotation = _rotorRest;
            if (autoArm != null) autoArm.localRotation = _armRot * Quaternion.Euler(autoArmParkedDeg, 0f, 0f);
        }

        public void StartMotor() => _motorOn = true;

        public void StopMotor(bool immediately = false)
        {
            _motorOn = false;
            if (immediately) MotorLevel = 0f;
        }

        /// <summary>Shows or hides the pendulum and its gantry (the pilot uses the ball only).</summary>
        public void ShowPendulum(bool on)
        {
            if (pendulumAssembly != null) pendulumAssembly.SetActive(on);
        }

        /// <summary>The drop button goes down (both causations: in External it only records).</summary>
        public void PressButton() => _pressedAt = Time.timeAsDouble;

        /// <summary>Self: the trigger was not pulled: the lit cue lamp blinks for a second.</summary>
        public void Remind() => _blinkUntil = Time.timeAsDouble + 1.0;

        /// <summary>The cue lamp: yellow = press now; <paramref name="auto"/> = blue, the device is about to act by itself
        /// (pilot 3 External: nothing to press).</summary>
        public void Cue(bool on, bool auto = false)
        {
            _blinkUntil = -1;
            _cueOn = on;
            CueLit = on;
            _cueColor = auto ? AutoColor : CueColor;
            SetLamp(cueLamp, LampOff);
            SetLamp(markerCueLamp, LampOff);
            SetLamp(ActiveCue, on ? _cueColor : LampOff);
        }

        /// <summary>External: the dispenser arm presses the lever and releases at <paramref name="at"/> (Time.timeAsDouble).</summary>
        public void ScheduleAuto(double at) => ScheduleAuto(at, true, true);

        /// <summary>Automatic event at <paramref name="at"/>: <paramref name="release"/> false = the arm presses the lever
        /// but nothing falls (No Impact); <paramref name="arm"/> false = no arm movement (Unknown cause).</summary>
        public void ScheduleAuto(double at, bool release, bool arm)
        {
            _autoAt = at;
            _autoRelease = release;
            _autoArm = arm;
        }

        bool _autoRelease = true, _autoArm = true;

        /// <summary>External trials: the participant also presses the button (recorded only). Pilot 3: no.</summary>
        public bool ExternalPress { get; set; } = true;

        /// <summary>Fall time of the ball from the hopper to the plate (the planned impact of a No Impact trial).</summary>
        public float FallSeconds => FirstImpactDelay;

        /// <summary>From the first impact (or the machine's onset) to the end of the event, seconds: the ball's last
        /// bounce, the hammer's last strike, the machine running down.</summary>
        public float EventDurationSec => Duration(Trial.stimulus);
        public float LongestEventSec => Mathf.Max(Duration(EventStimulus.Ball),
            Mathf.Max(Duration(EventStimulus.Hammer), Duration(EventStimulus.Machine)));

        float Duration(EventStimulus stimulus)
        {
            switch (stimulus)
            {
                case EventStimulus.Ball:
                    float r = ballRestitution;
                    return 2f * BallFallSec * r * (1f + r + r * r);
                case EventStimulus.Hammer: return Mathf.Max(0, hammerStrikes - 1) * hammerPeriod;
                case EventStimulus.Machine: return Mathf.Max(0f, machineSec - MachineOnset);
                default: return 0.25f;
            }
        }

        /// <summary>Opens the hopper (ball) or the latch (pendulum): the event starts now.</summary>
        public void Release() => ReleaseAt(Time.timeAsDouble);

        void ReleaseAt(double at)
        {
            if (Released) return;
            Released = true;
            ReleaseTime = at;
            _impacts.Clear();
            if (Trial.stimulus == EventStimulus.Ball)
            {
                float t = BallFallSec, v = 9.81f * t, s = 1f;
                for (int k = 0; k < 4; k++)
                {
                    _impacts.Add(new Impact { at = t, strength = s });
                    v *= ballRestitution;
                    s *= ballRestitution;
                    t += 2f * v / 9.81f;
                }
            }
            else if (Trial.stimulus == EventStimulus.Hammer)
            {
                for (int k = 1; k <= hammerStrikes; k++) _impacts.Add(new Impact { at = k * hammerPeriod, strength = 1f });
            }
            else if (Trial.stimulus == EventStimulus.Machine)
            {
                _impacts.Add(new Impact { at = MachineOnset, strength = 0f }); // marks the onset; the plate moves with the machine
            }
            else
            {
                _impacts.Add(new Impact { at = pendulumSwingSec, strength = 1f });
                _impacts.Add(new Impact { at = pendulumSwingSec + 0.25f, strength = 0.15f });
            }
        }

        // ------------------------------------------------------------------ animation

        void Update()
        {
            double now = Time.timeAsDouble;
            if (_autoAt > 0)
            {
                float lead = (float)(_autoAt - now);
                if (autoArm != null && _autoArm)
                {
                    // 0.45 s before the release the arm swings to the lever, presses it, and goes back
                    float u = lead > 0.45f ? 0f : lead > 0.05f ? 1f - (lead - 0.05f) / 0.4f : 1f;
                    if (Released) u = Mathf.Clamp01(1f - (float)(now - ReleaseTime) / 0.5f);
                    else if (!_autoRelease && lead < 0f) u = Mathf.Clamp01(1f + (float)lead / 0.5f);
                    autoArm.localRotation = _armRot * Quaternion.Euler(Mathf.Lerp(autoArmParkedDeg, autoArmPressDeg, Mathf.SmoothStep(0f, 1f, u)), 0f, 0f);
                }
                // Evaluate the animation at its scheduled time, even between two renders.
                if (!Released && _autoRelease && now >= _autoAt) ReleaseAt(_autoAt);
            }

            UpdateEvent(now);
            UpdateMotor();
            if (buttonCap != null)
            {
                float d = _pressedAt > 0 ? (float)(now - _pressedAt) : 1f;
                buttonCap.localPosition = _capRest - new Vector3(0f, d < 0.25f ? 0.012f : 0f, 0f);
            }
            if (_cueOn && _blinkUntil > 0)
            {
                bool lit = now >= _blinkUntil || (int)((_blinkUntil - now) * 8.0) % 2 == 0;
                CueLit = lit;
                SetLamp(ActiveCue, lit ? _cueColor : LampOff);
                if (now >= _blinkUntil) _blinkUntil = -1;
            }
        }

        void UpdateEvent(double now)
        {
            if (!Released) return;
            float s = (float)(now - ReleaseTime);

            if (Trial.stimulus == EventStimulus.Ball)
            {
                if (hopperFlap != null) hopperFlap.localRotation = _flapRot * Quaternion.Euler(0f, 0f, -75f * Mathf.Clamp01(s / 0.08f));
                ball.localPosition = new Vector3(_ballStart.x, BallHeight(s), _ballStart.z);
            }
            else if (Trial.stimulus == EventStimulus.Hammer)
            {
                if (hammer != null) hammer.localRotation = _hammerRot * Quaternion.Euler(HammerAngle(s), 0f, 0f);
            }
            else if (Trial.stimulus == EventStimulus.Pendulum)
            {
                if (latch != null) latch.localRotation = _latchRot * Quaternion.Euler(0f, 0f, 60f * Mathf.Clamp01(s / 0.06f));
                pendulum.localRotation = _pendulumRot * Quaternion.Euler(PendulumAngle(s), 0f, 0f);
            }

            // impacts: the first sets ImpactTime
            for (int k = 0; k < _impacts.Count; k++)
            {
                var im = _impacts[k];
                // Do not round elapsed time to float before comparing to the programmed
                // instant. That can advance contact one capture at a frame boundary.
                if (im.played || now < ReleaseTime + im.at) continue;
                im.played = true;
                _impacts[k] = im;
                if (k == 0) ImpactTime = ReleaseTime + im.at;
                PlayImpact(im.strength);
            }

            // plate ringing: the impacts' damped oscillations add up
            float amp = Trial.stimulus == EventStimulus.Ball ? ballRing : Trial.stimulus == EventStimulus.Hammer ? hammerRing : pendulumRing;
            float y = 0f, rx = 0f;
            foreach (var im in _impacts)
            {
                float d = (float)(now - (ReleaseTime + im.at));
                if (d < 0f) continue;
                float e = im.strength * Mathf.Exp(-d / plateRingTau);
                y += -amp * e * Mathf.Sin(2f * Mathf.PI * plateRingHz * d);
                rx += 2.5f * e * Mathf.Sin(2f * Mathf.PI * plateRingHz * 1.37f * d + 0.6f);
            }
            if (Trial.stimulus == EventStimulus.Machine)
            {
                // eccentric rotor: the body circles in the horizontal plane, the plate under it moves up and down
                float e = MachineEnvelope(s), ph = 2f * Mathf.PI * machineHz * s;
                y += machinePlate * e * Mathf.Sin(ph);
                rx += 1.2f * e * Mathf.Sin(ph + 1.1f);
                if (machine != null)
                    machine.SetLocalPositionAndRotation(
                        _machineRest + new Vector3(machineShake * e * Mathf.Cos(ph), y, machineShake * e * Mathf.Sin(ph)),
                        _machineRot * Quaternion.Euler(0.8f * e * Mathf.Sin(ph), 0f, 0.8f * e * Mathf.Cos(ph)));
                if (machineRotor != null) machineRotor.Rotate(Vector3.up, 360f * machineHz * e * Time.deltaTime, Space.Self);
            }
            plate.localPosition = _plateRest + new Vector3(0f, y, 0f);
            plate.localRotation = _plateRot * Quaternion.Euler(rx, 0f, 0.6f * rx);
        }

        /// <summary>Hammer lift (degrees, 0 = head on the plate) s seconds after the start: each period it rises smoothly,
        /// then falls (accelerating) and strikes at the end of the period; after the last strike it rests.</summary>
        float HammerAngle(float s)
        {
            float T = Mathf.Max(0.05f, hammerPeriod);
            int k = Mathf.FloorToInt(s / T);
            if (s < 0f || k >= hammerStrikes) return 0f;
            float u = s / T - k;
            if (u < 0.55f) return hammerLiftDeg * Mathf.SmoothStep(0f, 1f, u / 0.55f);
            float f = (u - 0.55f) / 0.45f;
            return hammerLiftDeg * (1f - f * f);
        }

        /// <summary>Machine vibration envelope: spins up, runs, runs down over the last 0.25 s.</summary>
        float MachineEnvelope(float s)
        {
            if (s < 0f || s > machineSec) return 0f;
            return Mathf.Clamp01(s / Mathf.Max(0.01f, machineSpinUp)) * Mathf.Clamp01((machineSec - s) / 0.25f);
        }

        /// <summary>Ball height (local y in the rig) s seconds after the release: free fall, then bounces with the
        /// restitution, then at rest.</summary>
        float BallHeight(float s)
        {
            float g = 9.81f, t1 = BallFallSec;
            if (s < t1) return _ballStart.y - 0.5f * g * s * s;
            float v = g * t1 * ballRestitution, t = t1;
            for (int k = 0; k < 3; k++)
            {
                float flight = 2f * v / g;
                if (s < t + flight)
                {
                    float d = s - t;
                    return ballRestY + v * d - 0.5f * g * d * d;
                }
                t += flight;
                v *= ballRestitution;
            }
            return ballRestY;
        }

        /// <summary>Pendulum angle from hanging on the plate (0) s seconds after the release: a quarter swing down,
        /// a small rebound, at rest.</summary>
        float PendulumAngle(float s)
        {
            float th = pendulumSwingSec, tr = 0.25f;
            if (s < th) return pendulumRaisedDeg * Mathf.Cos(0.5f * Mathf.PI * s / th);
            if (s < th + tr) return 9f * Mathf.Sin(Mathf.PI * (s - th) / tr);
            return 0f;
        }

        void UpdateMotor()
        {
            float target = _motorOn ? 1f : 0f;
            MotorLevel = Mathf.MoveTowards(MotorLevel, target, Time.deltaTime / 0.4f);
            if (MotorLevel > 0f) _motorTime += Time.deltaTime;
            if (motorHousing != null)
            {
                // reciprocating motor: a sharp jolt 5 times a second, decaying until the next (deterministic)
                float ph = (float)(_motorTime * motorJoltHz % 1.0);
                float jolt = Mathf.Exp(-ph * 9f) - 0.11f;
                float wob = Mathf.Sin((float)(_motorTime * 2 * Mathf.PI * 11.0)) * 0.3f;
                float a = motorJolt * MotorLevel;
                motorHousing.localPosition = _housingRest + new Vector3(0.3f * wob * a, (jolt + 0.2f * wob) * a, 0.5f * jolt * a);
                motorHousing.localRotation = _housingRot * Quaternion.Euler(60f * jolt * a, 0f, 40f * wob * a);
            }
            if (flywheel != null && MotorLevel > 0f)
                flywheel.Rotate(flywheelAxis, 360f * flywheelRevPerSec * MotorLevel * Time.deltaTime, Space.Self);
        }

        void SetLamp(Renderer r, Color c)
        {
            if (r == null) return;
            if (_mpb == null) _mpb = new MaterialPropertyBlock();
            r.GetPropertyBlock(_mpb);
            _mpb.SetColor("_Color", c);
            r.SetPropertyBlock(_mpb);
        }
    }
}
