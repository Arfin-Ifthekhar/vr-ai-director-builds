# AutoDirector training report

- Data: 6 sessions, split by-session; train/val/test ticks = 28800/7200/7200
- Label sources used: manual
- Model: hidden layers [32, 16]

## Per-tick agreement with the human director (test set)

| Method | Top-1 agreement |
|---|---|
| Random | 0.250 |
| Always most frequent camera | 0.314 |
| Rule-based director | 0.448 |
| **Learned model** | **0.662** |

Log-loss of the model: 0.733

## Agreement in the 3 s after an event

| Event | Ticks | Model | Rule |
|---|---|---|---|
| SpeakerChanged | 279 | 0.731 | 0.455 |
| Hit | 248 | 0.875 | 0.726 |
| Teleport | 93 | 0.817 | 0.667 |
| Interaction | 217 | 0.571 | 0.456 |
| Lap | 62 | 1.000 | 0.339 |
| Overtake | 124 | 0.597 | 0.137 |
| Custom | 186 | 0.677 | 0.398 |

## Simulated stream (after the anti-flicker SwitchController)

| | Agreement with human | Cuts/min | Mean shot (s) |
|---|---|---|---|
| Learned model | 0.701 | 7.4 | 8.0 |
| Rule-based | 0.563 | 3.8 | 15.7 |
| Human director | - | 8.7 | 6.9 |

## Confusion matrix (rows = human, columns = model)

| | Wide | Follow | Orbit | CloseUp |
|---|---|---|---|---|
| Wide | 1391 | 459 | 309 | 85 |
| Follow | 255 | 1629 | 281 | 99 |
| Orbit | 144 | 86 | 1211 | 4 |
| CloseUp | 213 | 151 | 346 | 537 |

> **Synthetic data.** This run only validates the pipeline. The 'human' is a made-up function.
