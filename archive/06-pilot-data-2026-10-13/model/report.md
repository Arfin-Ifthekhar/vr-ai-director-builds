# AutoDirector training report

- Data: 3 sessions, split by-session; train/val/test ticks = 425/419/2077
- Label sources used: manual
- Games: karting; label lag 0.4 s
- Model: hidden layers [16]

## Per-tick agreement with the human director (test set)

| Method | Top-1 agreement |
|---|---|
| Random | 0.250 |
| Always most frequent camera | 0.408 |
| Rule-based director | 0.056 |
| **Learned model** | **0.408** |

Log-loss of the model: 1.340

## Agreement in the 3 s after an event

| Event | Ticks | Model | Rule |
|---|---|---|---|
| Overtake | 431 | 0.448 | 0.063 |

## Simulated stream (after the anti-flicker SwitchController)

| | Agreement with human | Cuts/min | Mean shot (s) |
|---|---|---|---|
| Learned model | 0.475 | 0.3 | 113.9 |
| Rule-based | 0.179 | 7.6 | 7.6 |
| Human director | - | 3.7 | 15.2 |

## Confusion matrix (rows = human, columns = model)

| | Wide | Follow | Orbit | CloseUp |
|---|---|---|---|---|
| Wide | 0 | 399 | 0 | 0 |
| Follow | 0 | 848 | 0 | 0 |
| Orbit | 0 | 588 | 0 | 0 |
| CloseUp | 0 | 242 | 0 | 0 |
