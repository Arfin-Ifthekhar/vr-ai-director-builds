# AutoDirector training

Learns which of the 4 cameras a human director would pick. Needs only Python 3.9+ and numpy (`pip install -r requirements.txt`).

```bash
# 1. Check the install (gradient check, JSON round trip, writes parity_cases.json for the C# test)
python test_pipeline.py

# 2. (optional) pipeline check on made-up data. NOT a result.
python -m autodirector_ml.synthetic --out data_synthetic --sessions 6 --minutes 12
python train.py data_synthetic --out model_synth

# 3. real run: point at the folder of .jsonl files copied from the game's persistentDataPath/AutoDirector
python train.py path/to/sessions --out model_out

# 4. copy model_out/autodirector_model.json to <game>/Assets/StreamingAssets/ (or assign it as a TextAsset)
#    and set AutoDirectorController.brain = Learned.  F7 toggles rule/learned at runtime.
```

Extra options and tools:

```bash
python train.py sessions --label-lag 0.4            # humans react late: pair the situation at t with the key pressed at t+0.4 s (compare val loss at 0 / 0.3 / 0.6)
python train.py sessions --game northstar            # train on one game only (meta "game" = TelemetryLogger.gameName)
python train.py sessions --exclude-game karting      # hold a game out
python evaluate.py --model model_out/autodirector_model.json sessions --game karting --out eval_karting   # cross-game transfer / new sessions
python kappa.py A.jsonl B.jsonl                      # two humans on the same play: the agreement ceiling (Cohen's kappa + CI)
python kappa.py A.jsonl --vs-model model.json        # human vs model, chance-corrected (also --vs-rule)
python study_analysis.py --ratings ratings.csv --preferences preferences.csv   # viewer study stats (see docs/05)
python test_tools.py                                 # tests for all of the above (made-up data)
```

`model_out/report.md` compares the model with random, most-frequent-camera and the rule-based director, per event type,
and after the anti-flicker switcher (what viewers actually see).

Files: `autodirector_ml/schema.py` (feature spec, mirrored in `FeatureEncoder.cs`), `data.py` (loader/splits),
`model.py` (numpy MLP + export), `switching.py` (mirror of SwitchController), `synthetic.py`, `rule_port.py`.

See `../../docs/03_training_and_data_collection.md` in the project folder for the data-collection protocol.
