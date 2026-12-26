# Experiment data

Raw logs of the region experiment (`RegionExperiment`), copied from
`%USERPROFILE%\AppData\LocalLow\DefaultCompany\real-time-haptics\HapticLensLogs\experiment`.

One folder per session, `P<nn>_<yyyyMMdd_HHmmss>`:

| File | Content |
|---|---|
| `session.txt` | settings of the session (conditions, design, trial length, questionnaire items) |
| `plan.csv` | trial order of the participant |
| `trials.csv` | one row per trial: condition, ratings (1-7), response times, name of the haptics log |
| `regions_P<nn>_T<trial>_<scene>_<condition>_*.csv` | per-frame haptics log of the trial (all region signals, amplitudes, ground truth, tool and trigger levels) |

| Session | Conditions | Note |
|---|---|---|
| `P01_20261221_110925` | Eye, Hand, Around, World | first pilot, before the Switch condition |

Analysis: `python Tools/regions/work_rest.py Data/experiment/<session>` (also `event_contrast.py`, `adaptive_sim.py`,
`compare_regions.py`).

## Event study

Raw logs of the event study (`EventStudyExperiment`, scene `Assets/HapticLens/Scenarios/EventStudy.unity`), copied from
`%USERPROFILE%\AppData\LocalLow\DefaultCompany\real-time-haptics\HapticLensLogs\event_study`, in `Data/event_study/`.

| File | Content |
|---|---|
| `session.txt` | mode, design, block order, timing and haptics settings, questionnaire items |
| `plan.csv` | trial order of the participant |
| `trials.csv` | one row per trial: condition, timing of cue / press / release / impact, gaze, ratings, response times |
| `blocks.csv` | block checks (study 1 only) |
| `frames/T<trial>_<code>.csv` | per-frame haptics log of the trial (hand and environment signals, gates, output to each hand, gaze) |
| `interview.txt` | interview sheet after the session |
| `*.json` | result summaries written after the session |

| Session | Mode | Trials | Note |
|---|---|---|---|
| `P01_20261226_165432` | Pilot 1 | 48 main | Causation x Visibility x Device x EnvHaptics, 3 rounds; `pilot_results.json` |
| `P01_20261226_180245` | Pilot 3 (first version) | 21 main | ball only, 3 rounds planned; stopped in round 1; `pilot3_interim.json` |
| `P03_20261226_182616` | Pilot 3 | 1-44 | first part, old timing (2.5 s baseline, waits for hands and gaze) |
| `P03_20261226_184106` | Pilot 3 | 45-47 | restart with the old timing, run again in the next part (not used) |
| `P03_20261226_184613` | Pilot 3 | 45-111 | the cue 5 s after the last answer; `P03_results.json` and `P03_compact.json` cover all three parts |
| `P01_20261226_201751` | Experiment 2 (first version) | practice, 5-11 | 96-trial version (env haptics On / Off), 4 questions; stopped at trial 11 |
| `P01_20261226_202340` | Experiment 2 (first version) | 8-100 | restart with 2 questions (realism, detection); `P01_exp2_results.json` covers trials 5-7 of the first part and this part (trial 49: detection answer corrected to 예, the participant reported a slip) |

Pilot 3 is Experiment 1 in the setup panel. Experiment 2 (mechanism) now has the env haptic always on (48 trials); the
two sessions above are from the earlier 96-trial version with On / Off.

`pilot3_design.json`: the Pilot 3 design (Causal context x Visibility x Device x Event-haptic x Stimulus, 108 trials).

Analysis: `python Tools/event_study/analyze_pilot.py Data/event_study/<session> [...]` (several parts of one participant:
give them in time order, the last run of a trial counts).
