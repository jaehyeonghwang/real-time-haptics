# 실험 1·2 진행 방법

두 실험은 같은 상황에서 **철판 진동을 추가하면 손의 감각이 얼마나 더 현실적으로 느껴지는가**를 측정한다. 기본 지표는 한 참가자의 같은 조건에서 구한 `ΔR = 현실감(On) − 현실감(Off)`다. 양수이면 철판 진동을 켠 쪽의 평점이 높다.

## 공통 렌더링 규칙

> 공구와 철판을 각각 고정 카메라로 보고, 두 영상의 위상 변화에서 같은 방법으로 진동을 만든다. On 시행에서만 철판 진동을 더한다.

공구와 철판의 진폭을 각각 `H`, `E`라고 한다. 두 값 모두 매 프레임 64 × 64 영상의 위상 가속도와 진폭 포락선으로 계산한다. 기본 씬에서는 위상의 시간축 2차 차분을 사용한다. 철판 카메라는 철판만 보므로 구슬이 떨어지는 동안 철판이 정지해 있으면 `E = 0`이다.

| 조건 | 오른손 | 왼손 |
| --- | --- | --- |
| On | g × (H + E) | g × E |
| Off | g × H | 0 |

공통 게인 `g`의 기본값은 0.5다. H와 E가 각각 최대 1이므로 두 신호가 겹쳐도 합산 진폭은 1 이하다. Off에서도 두 신호 모두 계산하고 기록한다. 물체 종류, 발생 원인, 위치, 예고, 충돌 시각은 진동 계산에 사용하지 않는다. 충돌 시각은 장면 애니메이션과 기록 검증에만 사용한다.

## 시작하기

Unity에서 [EventStudy 씬](../../Assets/HapticLens/Scenarios/EventStudy.unity)을 열고 Play를 누른다. 실험자 화면에서 참가자 번호와 실험 모드를 고른다. 처음에는 후면 파일럿이 선택되어 있다.

| 버튼 | 본 시행 | 선택 연습 | 설계 버전 |
| --- | --- | --- | --- |
| **Exp 1 rear pilot (24)** | 자동 A·B 각 12회, 후면 고정 | 4회, 기본 꺼짐 | `E1v3-rear` |
| **Experiment 1 (72)** | 직접·자동 A·자동 B 각 24회, 정면·후면 | 6회, 기본 켜짐 | `E1v3` |
| **Experiment 2 (48)** | 24회씩 두 라운드, 후면 고정 | 4회, 기본 켜짐 | `E2v2` |

1. 본인이 파일럿을 할 때는 `show trial details on desktop`을 끈 상태로 둔다. 실험 1의 시행 순서, 자극, On/Off 및 실시간 진폭이 세션 도중에 표시되지 않는다. `tutorial`은 응답을 저장하지 않는 안내이고 `practice`는 분석에서 제외하는 연습 시행이다.
2. `Test impact`로 구슬, 망치, 기계를 차례로 확인한다. 오른손 공구 진동과 양손의 철판 진동을 확인한다. 필요하면 공통 게인을 낮추고 세션 도중에는 유지한다.
3. `Start session`으로 시작한다. 안내에서 오른손 트리거로 넘어간다. 준비 화면은 기본 2초다. 오른손 공구를 받침 위에 두고 정면 모니터를 본다. 뒤를 돌아보지 않는다. 헤드셋 없이 진행하는 경우 우측 상단의 `Controls`로 실험자 패널을 열고 닫는다.
4. 매 시행 후 손의 감각이 실제 상황과 얼마나 비슷했는지 0~100으로 평가하고, 공구 자체의 진동 외에 철판 쪽 진동을 느꼈는지 답한다. 스틱 좌우로 조절하고 트리거로 확인한다. B는 이전 문항으로 돌아간다. 데스크톱에서는 방향키, Enter, Backspace를 쓴다. 직접 작동에는 왼손 트리거 또는 스페이스를 쓴다.
5. 진행 중 `R`을 누르면 시행을 중단하고 같은 조건으로 다시 시작한다. 재시도 프레임 기록은 별도 파일로 남는다. 세션을 재개할 때는 같은 모드, 참가자 번호, 연습 설정, 게인을 유지하고 `first trial`에 연습을 포함한 시행 번호를 입력한다.

기본 저장 위치는 Windows에서 `%USERPROFILE%\AppData\LocalLow\DefaultCompany\real-time-haptics\HapticLensLogs\event_study\P번호_날짜_시각`이다. 실제 경로는 실험자 화면에 표시된다. 세션의 `plan.csv`가 실제 배정 순서이고 `trials.csv`가 수행 기록이다. 후면 파일럿과 본 실험은 별도로 분석한다. 이전 실험 1은 `older pilots → E1 v2 (108)`에서 선택할 수 있다.

## 실험 1의 조건

구슬 낙하, 망치 5회 타격, 기계 작동을 공구 정지·작동과 철판 진동 On·Off에 교차한다. 모든 시행에서 사건이 일어난다. 소리는 끄고 작업대와 철판은 분리한다. 정면 모니터 왼쪽에는 항상 같은 고리를 표시한다.

| `initiation` | 조작 | 시각 기록 |
| --- | --- | --- |
| `AutoCued` | 오른쪽 타일에 3·2·1이 0.5초씩 보이고 다음 박자에 첫 접촉 또는 기계 작동이 시작된다. | `event_at`은 예정된 사건 시각, `cue_s`는 첫 숫자가 뜬 시각 |
| `AutoUncued` | 같은 장면에서 숫자 없이 장치가 작동한다. 두 자동 조건 모두 버튼과 자동 팔, 예고 램프를 숨긴다. | `event_at`은 예정된 사건 시각, `cue_s`는 빈칸 |
| `Self` | 직접 작동 블록에서는 왼쪽 버튼과 모니터의 노란 불이 켜진 뒤 왼손 트리거로 작동시킨다. | `go_at`은 예정된 노란 불 시각, `cue_s`는 실제 표시 시각, `press_s`는 실제 입력 시각 |

- 후면 파일럿은 두 자동 조건의 12쌍만 포함한다. 본 실험은 위치 두 곳과 직접 작동까지 포함해 36쌍이다. 세 블록 중 직접 작동 블록의 위치는 참가자 두 명마다 바뀐다.
- 자동 A와 B에서는 같은 위치·공구·자극의 사건 시각을 3~8초 중 하나로 맞춘다. 시각은 숫자 예고 유무와 On/Off에 걸쳐 같다. 자동 B는 A의 On/Off를 뒤집는다. 직접 작동은 두 시행의 노란 불 시각을 맞추고 실제 작동 시각은 참가자 입력에 맡긴다. 연속된 홀수·짝수 참가자끼리 첫 On/Off 배정을 뒤집는다.
- 모든 자극의 질문은 사건 시작 3.6초 뒤에 표시한다. 이때 기준은 실제 첫 충격 또는 기계 작동 시작을 기록한 `impact_s`다. 이 시각은 진동을 켜는 데 사용하지 않는다.

## 실험 2의 조건

후면 자동 작동 장면에서 그림만, 숫자만, 둘 다, 둘 다 없는 경우를 비교한다. 각 조합은 매 라운드에 3~8초를 한 번씩 쓰고 On 3회와 Off 3회로 구성한다. 두 번째 라운드에서 같은 상황의 On·Off를 뒤집어 총 24쌍을 만든다. 단서 조건은 제공한 정보를 뜻한다. 실제 인지 여부는 별도 측정이 필요하다.

## 분석

Python 환경에 NumPy, pandas 2.2 이상, SciPy가 필요하다. PowerShell에서 `$session`에 세션 폴더 경로를 지정한다. 중단 후 재개한 폴더는 시간 순서로 나열한다.

```powershell
python -B Tools/event_study/analyze_pilot.py "$session" --out Library/EventStudyAnalysis
python -B Tools/event_study/analyze_pilot.py "$session" --exclude-gaze --out Library/EventStudyAnalysisFiltered
```

| 결과 파일 | 확인할 내용 |
| --- | --- |
| `exp1_cells.csv` | 참가자별 직접 작동·숫자 예고·무예고 × 위치 × 공구 × 자극별 On, Off 및 ΔR |
| `exp1_context_by_participant.csv`, `exp1_stimulus_by_participant.csv` | 맥락별·자극별 ΔR 및 완성된 쌍 수. 맥락별 표는 행당 3쌍 |
| `exp1_contrasts.csv` | 후면 파일럿은 후면에서 예고와 무예고의 ΔR 차이. 본 실험은 이 예고 효과의 후면 값에서 정면 값을 뺀 결과. `complete_mean`은 필요한 쌍이 모두 있을 때만 표시 |
| `exp1_detection.csv` | 철판 진동의 탐지율과 오경보율 |
| `pilot3_coverage.csv`, `pilot3_detection.csv` | 이전 108회 버전의 완성된 쌍 수와 두 오경보율 |
| `exp2_source_cue_by_participant.csv` | 참가자별 단서 네 조건의 ΔR. 완전한 자료는 행당 6쌍 |
| `exp2_contrasts.csv` | `timing only - source only`가 양수이면 그림만 있을 때보다 타이밍만 알렸을 때 진동의 이득이 더 큼 |
| `rendering_qc.csv` | On 누락, Off 출력, 조기 출력, 클리핑, 단서 노출 기록 |

`frames`의 `amp_hand`와 `amp_env`가 H와 E다. `env_command`는 게인을 적용한 철판 진동 명령이다. `env_onset_s`는 이 값이 0.05를 처음 넘은 시각이고 `env_onset_error_ms`는 장면의 사건 시각과의 차이다. 0.05는 로그 요약에만 쓰인다. `latency_ms`는 캡처부터 소프트웨어 명령 준비까지의 시간이고 `filter_delay_ms`는 시간 필터의 추정 지연이다. 실제 컨트롤러의 진동 시작 시각은 별도 측정이 필요하다. `gaze_ok`와 단서 노출 기록은 HMD 자세로 추정한 시야 정보다.

## 검증

```powershell
python -B -m unittest discover -s Tools/event_study -q
python -B Tools/event_study/analyze_pilot.py --simulate3 --out Library/EventStudySim1
python -B Tools/event_study/analyze_pilot.py --simulate-exp2 --out Library/EventStudySim2
```

[CheckStudyPlan.cs](CheckStudyPlan.cs)는 [EventStudyPlan.cs](../../Assets/HapticLens/Runtime/EventStudy/EventStudyPlan.cs)와 함께 컴파일해 참가자 번호 120개의 조건 균형과 재현성을 확인한다. 아래 검사는 프로젝트가 닫힌 상태에서 루트 폴더에서 실행한다. GPU 렌더링이 필요하다.

```powershell
& "C:\Program Files\Unity\Hub\Editor\6000.5.0f1\Editor\Unity.exe" -batchmode -force-d3d11 -projectPath "$PWD" -executeMethod HapticLens.EditorTools.EventStudyCheck.Run -logFile "$PWD\Logs\EventStudyCheck.log"
```

데스크톱 검사는 장면 시간을 초당 72프레임으로 진행하고 컨트롤러 출력을 분리한다. 후면 24회와 본 실험 72회 전체, 이전 실험 1과 실험 2의 대표 조건을 실행한다. 충돌 이벤트 없이 움직인 철판의 위상 응답, 시행별 합산식, 사건 전 신호, 정지 상태, 카운트다운과 클리핑을 검사한다. 연습과 안내 화면만 검사할 때는 위 명령에 `-eventStudyPractice`를 추가한다. 결과는 `Library/EventStudyCheck`에 저장한다.
