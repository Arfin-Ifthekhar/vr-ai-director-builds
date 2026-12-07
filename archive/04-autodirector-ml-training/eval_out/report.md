# AutoDirector evaluation (external data)

- Data: 1 sessions, 2077 labelled ticks, none used for training. Model file: autodirector_model.json
- Label sources used: manual
- Games: karting; label lag 0.4 s
- Model: hidden layers [32, 16]

## Per-tick agreement with the human director (test set)

| Method | Top-1 agreement |
|---|---|
| Random | 0.250 |
| Always most frequent camera | 0.408 |
| Rule-based director | 0.056 |
| **Learned model** | **0.309** |

Log-loss of the model: 1.366

## Agreement in the 3 s after an event

| Event | Ticks | Model | Rule |
|---|---|---|---|
| Overtake | 431 | 0.327 | 0.063 |

## Simulated stream (after the anti-flicker SwitchController)

| | Agreement with human | Cuts/min | Mean shot (s) |
|---|---|---|---|
| Learned model | 0.311 | 0.3 | 113.9 |
| Rule-based | 0.179 | 7.6 | 7.6 |
| Human director | - | 3.7 | 15.2 |

## Confusion matrix (rows = human, columns = model)

| | Wide | Follow | Orbit | CloseUp |
|---|---|---|---|---|
| Wide | 3 | 189 | 194 | 13 |
| Follow | 26 | 244 | 546 | 32 |
| Orbit | 5 | 204 | 362 | 17 |
| CloseUp | 19 | 27 | 164 | 32 |
