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
