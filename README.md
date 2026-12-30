# Real-Time HapticLens for Held Objects (Unity / VR)

VR에서 **손에 쥔 물체를 매 프레임 추적**하면서, 그 물체(또는 물체의 기능 부위)에서 보이는 움직임을
**HapticLens 방법론**(John & Seifi, CHI 2026 — *Interactive Vibrotactile Haptic Generation from Spatially Localized Video Motion*)으로
진동 신호로 바꿔 **실시간으로** 컨트롤러/액추에이터에 출력하는 Unity 프로젝트입니다.

원본 HapticLens는 저장된 비디오 전체를 오프라인으로 처리하고, 사용자가 영상 속 영역(ROI)을 지정합니다.
이 프로젝트는 같은 알고리즘을 **GPU 스트리밍(인과적) 구현**으로 옮기고, 영상 대신 "손에 든 물체를 바라보는 렌즈 카메라"를 입력으로,
사용자 지정 ROI 대신 "물체의 어포던스가 정의한 기능 부위"를 ROI로 사용합니다.

- Unity **6000.5.0f1**, Built-in RP, XR Interaction Toolkit 3.5, OpenXR 1.17 (PC VR + Meta Quest 설정 완료)
- 데모 씬: `Assets/HapticLens/Demo/HapticLensDemo.unity` — 어포던스가 다른 예시 물체 12종
- 헤드셋 없이도 데스크톱 시뮬레이터로 바로 테스트 가능
- [실험 1·2 진행 방법과 phase-based 렌더링 규칙](Tools/event_study/README.md)
- [꼬마 좀비 묘지: 보이는 것만 진동하는 VR 총 게임](Tools/zombie_game/README.md)

---

## 1. 파이프라인

```
 [XR grab]──► HeldObjectTracker ──► HapticLensLens (렌즈 카메라)            매 분석 틱 (기본 60 Hz)
                                     · 눈 위치에서 물체를 겨냥, FOV를 물체에 맞춤
                                     · 물체만 렌더(배경/손 제거), N×N (기본 128)
                                     · 어포던스 영역 → ROI (extract_point / radius)
                                            │
                     GPU (HapticLensMotion.compute / HapticLensFFT.compute)
   luma(YIQ Y) → FFT → complex steerable pyramid (half-octave, 8 방향)
   → 대역별 위상 → 시간 필터 (Acceleration: DoG / Linear: band-pass)
   → shift correction + unwrap (Acceleration) → 방향 가중합 = 2D 움직임장
   → ROI 통계 (평균/RMS, 전역 평균 차감)                     ── async readback ──┐
                                                                                 ▼
   MotionSignalExtractor : signal_at_coords (gui.py 와 동일한 정규화, 슬라이딩 윈도우)
   HapticSignalSynthesizer : envelope = min-max(s),  f = 220 + 180·Δs   (create_hap_signal)
                                            │
            ┌───────────────────────────────┼───────────────────────────────┐
   XRIHapticPlayerOutput            AudioActuatorOutput              HapticLensRecorder
   (진폭+주파수 → 컨트롤러)        (sin(φ)·env 를 오디오 레이트로 →   (프레임별 CSV)
                                     VCA/LRA 액추에이터, 손별 채널)
```

### HapticLens 원본 ↔ 이 프로젝트 대응

| HapticLens (Python) | 내용 | Unity |
|---|---|---|
| `steerable_pyramid.py` `get_filters` (half_octave: 8 orient., 2 filt/oct, twidth 0.75) | 복소 steerable pyramid 필터 | `Runtime/Core/SteerablePyramidFilters.cs` |
| `pyramid_utils.build_level_batch` | 대역 분해 (FFT 도메인) | `HapticLensFFT.compute`, `ApplyFilters` |
| `acceleration_based.make_temporal_kernel` (DoG, motion_freq 4 Hz) | 위상 가속도 시간 필터 | `TemporalKernels.cs`, `TemporalAccel` |
| `AccelBased.shift_correction`, `phase_unwrap` | 레벨 간 위상 보정 | `CombineMotion` (`ShiftCorrect`, `PhaseUnwrapRef`) |
| `phase_accels_sum += einsum(... motion_dirs)` | 2D 움직임장 | `CombineMotion` |
| `gui.py` 정규화 · `subtract_global_avg` · `get_average/rms_in_radius` · `use_ang_extraction` | ROI 신호 추출 | `ReduceStats` + `MotionSignalExtractor.cs` |
| `haptic.create_hap_signal` (8 kHz, 220 Hz ± 180·accel, 0.05 floor) | 진동 파형 합성 | `HapticSignalSynthesizer.cs` + `AudioActuatorOutput.cs` |
| 사용자가 영상에서 클릭한 ROI | 공간적으로 국소화된 영역 | 물체의 `HapticLensTarget.focusRegion` (어포던스 영역) |

### 실시간화하면서 바뀐 점 (연구 시 반드시 인지할 것)

| 항목 | 원본(오프라인) | 이 구현(실시간) | 이유 |
|---|---|---|---|
| 정규화 | 클립 전체 min/max | 슬라이딩 윈도우(`normalizationWindowSec`, `envelopeWindowSec`) + 하한 `minMotionRange` | 미래 프레임을 알 수 없음 |
| Linear 모드 시간 필터 | 전체 클립 FFT band-pass | 인과 IIR band-pass(1–11 Hz) | 인과성 |
| 위상 히스토리 unwrap | 1.5π 넘으면 ±2π 1회 보정 | **연속 unwrap (기본)** / `referencePhaseUnwrap` 으로 원본 규칙 | 원본 규칙은 계속 도는 부품(드릴, 팬)에서 한 바퀴마다 2π 튐 → 가짜 진동 |
| 진폭 마스크 | 없음 | `amplitudeMask` = 0.004 (0 = 원본) | 렌더된 고립 물체의 평평한/검은 배경은 위상이 무작위 → 잡음이 전역 정규화를 망침 |
| Δs (주파수 매핑) | 비디오 프레임당 차분 | 30 fps 기준 차분으로 환산(`derivativeReferenceFps`) | 분석 레이트와 무관하게 같은 매핑 |
| 주파수 범위 | 클램프 없음 | 40–400 Hz 클램프 | 음수 주파수 방지 |
| 업샘플링 | 클립 전체 cubic 보간 | 프레임 간 선형 램프 | 인과성 |
| 모션 확대 영상 | 생성 | 생성 안 함 | 햅틱에는 불필요 (`phase_mag`, `sigma` 미사용) |

---

## 2. 시작하기

1. Unity Hub에서 이 폴더를 **Unity 6000.5.0f1**로 엽니다.
2. `Assets/HapticLens/Demo/HapticLensDemo.unity`를 열고 Play.

### 데스크톱 (헤드셋 없이)
| 입력 | 동작 |
|---|---|
| 좌클릭 | 커서 아래 물체 잡기 / 놓기 (오른손으로 간주) |
| Space (누름) | 트리거 — 드릴, 칫솔, 스프레이 등 작동 |
| X (누름) | 손 흔들기 — 딸랑이, 물병 |
| C | 내려치기 — 망치 |
| 휠 / Q·E / R·F | 손 거리 / 롤 / 피치 |
| WASD, 우클릭 드래그 | 이동, 시점 |
| F1 / Backspace | HUD 토글 / 물체 원위치 |

HUD 왼쪽 위에 **렌즈 영상**, **움직임장**(색 = 방향, 밝기 = 크기, 노란 상자 = ROI), 신호/진폭/주파수 그래프가 표시됩니다.
`AudioActuatorOutput`가 켜져 있어 스피커로도 진동 파형(220 Hz 근방)이 들립니다(볼륨 0.4).

### VR
- **PC VR (Quest Link / Air Link / SteamVR)**: OpenXR 로더와 Touch / Touch Plus / Touch Pro / Index / Vive 프로파일이 이미 설정돼 있습니다. 그대로 Play.
  - 레이저로 잡은 물체는 손으로 끌려와 손잡이(grip point) 위치에 쥐어집니다(`XRIGrabBridge.pullToHand`).
  - 컨트롤러 모델은 숨기고 레이저와 작은 손 위치 표시만 남깁니다(`XRControllerVisualHider`).
  - 물체를 잡고 있는 동안 옆에 패널이 떠서 렌즈 영상(진동의 유일한 입력), 움직임 지도와 ROI, 신호·진폭·주파수 그래프를 보여 줍니다(`HapticLensVRPanel`, UI 레이어라서 렌즈 영상에는 찍히지 않음).
  Windows 그래픽 API는 **Direct3D 11**로 고정했습니다. 6000.5.0f1의 기본값인 Direct3D 12로 Quest Link를 쓰면 Play 시작 시 VR 화면용 텍스처를 만들다 에디터가 GPU 장치 오류로 종료되었습니다.
- **Quest 단독 빌드**: Build Settings에서 Android로 전환 (Android 모듈 필요). OpenXR + Meta Quest feature, IL2CPP/ARM64는 설정돼 있습니다. 성능을 위해 `analysis.resolution = R64` 권장.
- **A 버튼(오른손) / X 버튼(왼손)으로 잡고**, 트리거로 사용합니다. **오른손 조이스틱으로 이동**, 왼손 조이스틱은 순간이동(앞으로 밀기)과 스냅 회전입니다(`XRInputLayout`, Inspector에서 그립 / XRI 기본 배치로 되돌릴 수 있음). 잡은 손의 컨트롤러로 진동이 나갑니다.
- **B 버튼(오른손, 데스크톱은 B 키)으로 실험 조건을 순환**합니다 (`PipelinePresetSwitcher`, Inspector에서 목록 수정 가능).
  모든 조건은 **64×64, DoG 8 Hz**이고 **진동은 화면(HapticLens 곡선)에서만** 나옵니다. 빠진 구성요소만 다릅니다. `set`으로 목록을 고릅니다.

  `Ablation` (기본):

  | 조건 | 설정 | 빠진 것 |
  |---|---|---|
  | A0 Full | GatedHybrid + MultiView | 없음 (엔진 게이트 안의 화면 곡선) |
  | A1 -Gate | Baseline + MultiView | 게이트 (화면 곡선 상시 출력) |
  | A2 -MultiView | GatedHybrid + ObjectCentered | 3방향 뷰 (단일 뷰) |
  | R Eye view | Baseline + HeadView, `isolateTarget` 끔 | 전부 (장면 전체를 머리 시점으로, 원본 HapticLens 방식) |

  `Conditions`: Eye view / Baseline (object view) / Baseline (MultiView) / Proposed (MultiView).

  시작할 때 현재 설정과 맞는 조건(없으면 첫 조건)을 적용합니다(`applyOnStart`).

  바꿀 때 눈앞에 조건 이름이 잠깐 뜨고, VR 패널 머리줄에도 표시됩니다. 레코더의 `condition` 열이 조건 이름으로 바뀌고 `preset` 이벤트 행이 남습니다(`setRecorderCondition`).
- XRI 리그의 기본 호버/선택 진동(SimpleHapticFeedback)은 꺼서, 컨트롤러에는 HapticLens 파이프라인이 만든 진동만 나갑니다(`XRIHapticPlayerOutput.exclusive`).

---

## 2-1. 파이프라인 모드: Baseline / GatedHybrid

`HapticLensController.mode`(Inspector, Play 중에도 전환 가능)로 고릅니다. 기본값은 **GatedHybrid**입니다.

| 모드 | 동작 |
|---|---|
| **Baseline** | 첫 버전 그대로. 잡은 물체의 HapticLens 프레임이 곧바로 출력으로 갑니다(연속, 영상만, 필터 지연만큼 늦음). |
| **GatedHybrid** | 아래 그림 구조. 엔진 이벤트는 게이트만 열고, 진동(진폭·주파수)은 **HapticLens 화면 곡선에서만** 나옵니다. 게이트가 닫혀 있으면 영상이 무엇을 보여도 진동하지 않습니다. `HapticHybridSynth.engineOnset`을 켜면 이벤트 세기를 같은 프레임에 시작 진동으로도 내보냅니다(화면에서 나오지 않은 진동, 약 0.1 s 빠름). |

```
ContactHook (충돌, 충격량) ─┐
ParticleHook (파티클 시작) ─┼─▶ HapticGate (같은 프레임 반응) ─┐
ActivationHook (트리거)* ──┘                                    ├─▶ HapticSynth ─▶ 출력 (손별 진폭, 주파수)
HandCamera (64×64, MultiView) ─▶ FeaturePass (몇 프레임 지연) ──┘    출력 = 게이트 × 화면 곡선
```
\* ActivationHook은 원래 스케치에 없는 추가 항목입니다. 없으면 드릴·선풍기처럼 트리거로 움직이는 물체는 게이트가 열리지 않습니다. `HapticHybridSynth.activation`을 끄면 스케치와 똑같이 동작합니다.

- **엔진에서 받는 값**
  - `ContactHook`: 물리 충돌의 충격량. 손에 든 물체는 키네마틱이라 충돌 콜백이 없어서, 매 프레임 침투 검사를 하고 질량 × 접근 속도로 충격량을 구합니다. 데모의 딸랑이 구슬, 망치 타격은 시뮬레이션 스크립트가 직접 보고합니다.
  - `ParticleHook`: 방출 시작(지속 이벤트)과 버스트.
  - `ActivationHook`: 트리거 값.
  - 그 밖의 데모 이벤트(Custom): 심장 박동, 화면 재생 중, 액체 출렁임.
- **화면에서 뽑는 값**: `handCamera` 설정(기본 64×64, `MultiView` = 물체 둘레 직교 카메라 3대, DoG 8 Hz → 필터 지연 약 67 ms). `HandCentered`(쥔 지점 주변 반경 0.2 m)로 바꿀 수 있음.
- **합성** (`HapticHybridSynth`): 출력 = 게이트 × 화면 곡선 (`engineOnset`을 켜면 max(시작 진동, 게이트 × 화면 곡선)).
  - 게이트는 단발 이벤트 뒤 `tailWindowSec`(0.6 s) 동안, 지속 이벤트는 이어지는 동안 + `sustainReleaseSec` 동안 열립니다.
  - 게이트는 **화면 프레임이 보여 주는 시각**(캡처 시각 − 필터 지연)에서 평가합니다(`alignGateToScreen`). 그래서 이벤트 장면부터 통과하고, 이벤트 이전 장면은 통과하지 않습니다. 대신 진동은 이벤트 후 약 필터 지연 + readback(약 0.1 s) 뒤에 시작합니다.
  - `engineOnset`을 켜면 시작 진동(엔진 값)이 화면 곡선이 따라올 때까지 유지되다가 `onsetFadeSec`로 줄어듭니다.
- **기록**: 엔진 이벤트는 `engine_contact` 같은 이벤트 행으로, 실제로 보낸 진동은 `output` 행으로 남습니다(signal = 화면 꼬리, envelope = 엔진 시작 진동, derivative = 게이트, note = 우세한 쪽).
- **VR 패널**: 그래프의 흰 선이 실제로 보낸 진폭이고, 아래 줄에 게이트 상태가 표시됩니다.

### 렌즈 카메라 프레이밍 (`LensMode`)
Baseline은 `HapticLensLens.mode`, GatedHybrid는 `HapticLensController.handCamera.lensMode`로 고릅니다.

| 모드 | 카메라 | 영상에 들어가는 움직임 |
|---|---|---|
| ObjectCentered | 눈 위치에서 물체를 겨누고 물체 크기에 맞춰 확대 | 물체 자체의 움직임(회전 부품 등). 물체·손의 이동은 상쇄됨 |
| HandCentered | 눈 위치에서 쥔 지점을 겨누고 반경 고정 | 손 주변의 움직임. 손 이동은 상쇄됨 |
| HeadView | 머리 자세 그대로, 화각 고정 | 머리 움직임 + 물체/손 이동 + 물체 움직임 |
| **WorldFixed** | 월드에 고정. `worldAnchor`를 지정하면 그 위치, 비우면 잡은 뒤 0.35 s 동안 물체를 따라가다가 그 자세로 고정 | 원본 HapticLens(고정 카메라 영상)와 같음. 손을 흔들거나 물체를 휘두르는 움직임도 진동이 됨 |

WorldFixed에서 주의할 점:
- 큰 이동(프레임당 여러 픽셀)은 위상 기반 분석의 가정(작은 움직임)을 벗어나서 잡음이 생깁니다.
- 물체가 화면 밖으로 나가면 출력이 0이 됩니다.
- 물체가 작게 찍혀 해상도가 낮아집니다. `worldPadding`(기본 3)으로 여유 범위를 조절합니다.

| 모드 | 카메라 | 영상에 들어가는 움직임 |
|---|---|---|
| **MultiView** | 물체 중심을 둘러싼 직교 카메라 3대(X 옆, Y 위, Z 앞). 뷰마다 HapticLens 파이프라인이 따로 돌고, 정규화된 신호를 `multiViewCombine`(Max / Rms / Mean)으로 합침 | `multiViewAxes = ObjectLocal`(기본): 카메라가 물체에 붙어 휘두르기·회전은 상쇄되고 내부 움직임(구슬, 액체, 회전 척)만 남음. 어느 축 방향 움직임이든 최소 두 뷰의 화면 평면에 들어감. `World`: 이동만 상쇄, 회전은 남음 |

MultiView에서 주의할 점:
- 사용자의 시점이 아니라 물체 기준 시각 정보입니다(원래 HapticLens와 다른 조건).
- GPU 연산과 메모리가 3배입니다(Baseline 128²·4 Hz에서 약 350 MB, 하이브리드 64²·8 Hz에서 약 45 MB). 지연은 뷰를 같은 명령 버퍼에서 처리하므로 거의 같습니다.
- ObjectLocal에서는 물체 루트 전체가 흔들리는 움직임(예: 망치 진동을 루트 회전으로 만든 경우)도 상쇄됩니다. 그런 물체는 `World`를 쓰세요.
- VR 패널은 3×2 격자(위: 뷰 영상, 아래: 모션 필드)로 바뀌고, 각 뷰의 신호 값이 표시됩니다. CSV의 `frame` 행 note에 `views X=… Y=… Z=…`가 기록됩니다.
- 설정 위치: `HapticLensLens`의 `multiViewAxes`, `multiViewCombine`, `multiViewDistance`(물체 반경의 배수, 기본 3).

## 3. 예시 물체 (어포던스)

`HapticLensTarget`이 물체의 어포던스(파지 유형, 사용 행동, 쥐는 지점, **기능 부위 = HapticLens ROI**)를 기술합니다.
모든 움직이는 부위에는 위상 기반 분석이 잡을 수 있도록 줄무늬/체커 텍스처가 있습니다(무늬 없는 단색 회전체는 "보이는 움직임"이 없습니다).

| # | 물체 | 파지 (grasp) | 행동 | ROI (기능 부위) | 보이는 움직임 |
|---|---|---|---|---|---|
| 1 | Power Drill | Power (피스톨 그립) | Trigger | 척 | 척/비트 회전(가감속) + 모터 하우징 9 Hz 떨림 |
| 2 | Electric Toothbrush | Precision | Trigger | 브러시 헤드 | 헤드 11 Hz 회전 진동 |
| 3 | Hand Mixer | Hook (위 손잡이) | Trigger | 비터 | 역회전 비터 2개 + 본체 떨림 |
| 4 | Spray Can | Cylindrical | Trigger | 노즐 앞 | 노즐 눌림 + 분사 입자 |
| 5 | Handheld Fan | Power | Trigger | 날개 | 날개 회전 + 불균형 흔들림 |
| 6 | Crank Grinder | Power (몸통) | Crank | 크랭크 | 크랭크 1.2 rev/s + 몸통 진동 |
| 7 | Hammer | Power (손잡이 끝) | Strike | 머리 | 충격 시 머리 감쇠 진동 + 먼지 |
| 8 | Clear Rattle | Power (막대) | Shake | 투명 챔버 | 흔들면 구슬 6개가 튐 (물리) |
| 9 | Water Bottle | Cylindrical | Shake | 수면 | 기울이면/흔들면 물 출렁임 |
| 10 | Smartphone | Precision | Autonomous | 화면 | 화면 속 튀는 공 "영상" (HapticLens 원래 용례). 트리거 = 일시정지. `VideoClip`을 넣으면 실제 영상 재생 |
| 11 | Squishy Heart | Spherical | Autonomous | 전체 | 박동(lub-dub), 트리거로 심박 증가 |
| 12 | Wooden Block | Power | None | 전체 | 없음 — **통제 조건** |

자기 물체 추가: 오브젝트 선택 → **HapticLens ▸ Make Selected Objects Trackable** → `HapticLensTarget`에서 `gripPoint`(+Z = 컨트롤러 전방), `focusRegion`, `focusRadius` 지정.

---

## 4. 연구용 파라미터 (`HapticLens` 오브젝트 ▸ `HapticLensController`)

**Analysis**
- `algorithm`
  - `AccelerationPhase` (HapticLens GUI 기본): **움직임의 변화**(시작/정지, 진동, 충격)에 반응. 일정 속도 회전은 ≈0.
  - `LinearPhase`: **움직임 자체(속도)**에 반응. 일정하게 도는 드릴/팬에서 지속 진동이 필요하면 이쪽.
- `resolution` 64/128/256, `pyramid` Half/FullOctave, `analysisRateHz` (기본 60; 헤드셋 주사율의 약수 권장)
- `motionFreqHz` (기본 4 = 원본): DoG 커널 길이 → **필터 지연**을 결정 (아래 표)
- `amplitudeMask`, `referencePhaseUnwrap`, `includeFinestLevelQuirk` — 원본 재현 vs 실시간 강건성

**Extraction** — `roiSource` (AffordanceRegion / WholeObject), `subtractGlobalAverage`, `rmsInsteadOfMean`, `useAngleExtraction`, 정규화 윈도우, `minMotionRange` (컨트롤러 컴포넌트 우클릭 ▸ **Calibrate Noise Floor (3 s)**: 물체를 가만히 들고 실행)

**Synthesis** — `envelopeMode` (SlidingMinMax = 원본 / Absolute = 물체 간 비교용), 220 Hz / 180 Hz, 노이즈 게이트, 출력 게인

**Lens** (`HapticLensLens`) — `mode`
- `MultiView` (기본): 물체 둘레 직교 카메라 3대, 신호를 합침 (위 렌즈 프레이밍 표 참고).
- `ObjectCentered`: 물체를 화면 중앙에 고정 → 손 이동은 제거, **물체 고유의 움직임**만.
- `HeadView`: 머리 시점 고정 FOV, ROI가 물체를 따라 이동 → 손/팔 움직임도 포함 (원본의 "고정 영상 위 영역"에 가장 가까움).
- `isolateTarget`: 물체만 렌더 (배경·손 제거). 끄면 배경 움직임도 ROI에 섞입니다.

### 지연 시간 (60 Hz 분석 기준)
원본 논문의 <20 ms는 **미리 계산된 신호의 재생 지연**입니다. 실시간 분석에서는 인과 시간 필터의 지연이 추가됩니다.

| 설정 | 커널 | 필터 지연 |
|---|---|---|
| Acceleration, motionFreq 4 Hz (원본) | 17 프레임 | ≈133 ms |
| Acceleration, motionFreq 8 Hz | 9 프레임 | ≈67 ms |
| Acceleration, motionFreq 15 Hz | 5 프레임 | ≈33 ms |
| Linear (1–11 Hz IIR) | — | ≈15 ms 내외 |

여기에 async readback 1–2 프레임(≈17–33 ms)이 더해집니다. 시각-촉각 비동기 지각 임계(≈50–100 ms)를 고려해 실험 조건을 설계하세요.
HUD와 CSV에 필터 지연과 readback 지연이 기록됩니다.

### 데이터 기록
`HapticLensRecorder` (기본 off → `recordOnStart` 체크, `sessionId`, `condition` 입력). `persistentDataPath/HapticLensLogs/*.csv`에
프레임마다 시간, 지연, 물체/파지/행동/트리거 값, 손, ROI, 움직임 통계, signal, envelope, Δs, 주파수, 진폭이 기록되고 grab/release 이벤트와 `Mark("...")` 마커가 들어갑니다.

### 출력 장치
- `XRIHapticPlayerOutput` (기본): XRI `HapticImpulsePlayer`로 진폭+주파수 전송. 주파수 반영 여부는 런타임/컨트롤러에 따라 다릅니다(대부분 진폭만).
- `XRControllerHapticOutput`: 패키지 없이 동작하는 진폭 전용 (기본 비활성).
- `AudioActuatorOutput`: 원본과 같은 `sin(φ)·envelope` 파형을 오디오 레이트로 생성 → 오디오 인터페이스 + 앰프 + VCA(예: Haptuator, Tectonic exciter)를 트래킹된 소품에 부착하는 연구 셋업에 적합. 왼손=채널 0, 오른손=채널 1.

---

## 5. 검증

`Tools/validation/` 참고. 이 PC(RTX 5070)에서 실행한 결과:

- **GPU 포트 정합성**: 원본 루프 구조를 그대로 옮긴 NumPy 전사본과 64×64·72프레임 합성 클립에서 움직임장 비교 →
  상대 L2 오차 **5.2×10⁻⁶**, ROI 신호 상관 1.000 (`referencePhaseUnwrap=1`, `amplitudeMask=0`).
  기본(연속 unwrap)에서는 상대 오차 0.18, ROI 신호 상관 0.997 (차이는 위상 노이즈가 큰 저진폭 픽셀에 집중).
- **엔드투엔드 스모크 테스트** (데모 씬 → 렌즈 → GPU → 신호): 정지 구간 ROI 움직임 0.0000, 동작 구간 드릴 1.03 / 팬 0.68 / 칫솔 4.14 / 믹서 0.64, 통제 물체 0.000.
  일정 속도 회전은 Acceleration에서 ≈0, Linear에서 8.04 (위 알고리즘 차이 확인).
- **GPU 비용** (동기 readback 포함 상한): 64² half-octave 0.34 ms, 128² half-octave 0.84 ms (GPU 메모리 110 MB), 128² full-octave 1.44 ms.

메뉴 **HapticLens ▸ Diagnostics**에서 스모크 테스트와 벤치마크를 다시 돌릴 수 있습니다.

> 원본 HapticLens 코드 자체(CuPy→NumPy)로 돌리는 비교(`--impl original`)는 스크립트만 준비돼 있고 아직 실행하지 않았습니다. `Tools/validation/README.md` 참고.

---

## 6. 폴더 구조

```
Assets/HapticLens/
  Runtime/Core/          알고리즘 (필터, 커널, GPU 파이프라인, 추출, 합성)
  Runtime/Resources/     compute shaders (FFT, motion)
  Runtime/Tracking/      HapticLensTarget(어포던스), HeldObjectTracker, HapticLensLens(렌즈 카메라)
  Runtime/Haptics/       출력 장치
  Runtime/Integration/   XRI grab/trigger 브리지, 데스크톱 시뮬레이터
  Runtime/Diagnostics/   CSV 기록, HUD
  Demo/                  씬, 12개 물체 프리팹, 물체 동작 스크립트
  Editor/                데모 빌더, 프로젝트 설정(XRI/OpenXR), 배치/검증 도구
Tools/validation/        Python 기준 구현과 비교 스크립트
```

배치 명령(Unity 실행 파일 경로는 환경에 맞게):
```
Unity -batchmode -projectPath . -executeMethod HapticLens.EditorTools.HapticLensBatch.Setup       # XRI 샘플 + OpenXR
Unity -batchmode -projectPath . -executeMethod HapticLens.EditorTools.HapticLensBatch.BuildDemo   # 데모 씬 재생성
Unity -batchmode -projectPath . -executeMethod HapticLens.EditorTools.HapticLensSmokeTest.Run     # GPU 필요 (-nographics 금지)
```

## 7. 라이선스 / 인용
알고리즘 부분은 MIT 라이선스인 [HapticLens](https://github.com/HapticLens-Interactive/HapticLens)를 옮긴 것입니다 — `THIRD_PARTY_NOTICES.md` 참고.
논문: Kevin John, Hasti Seifi. *HapticLens: Interactive Vibrotactile Haptic Generation from Spatially Localized Video Motion.* CHI 2026. https://doi.org/10.1145/3772318.3790269
