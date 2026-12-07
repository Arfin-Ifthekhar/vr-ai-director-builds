# Arfin — Week 3–4 deliverables (ML Ranking)

| Week | Plan item | Deliverable |
|---|---|---|
| W3 | Define angle-quality features: visibility, framing, motion | `docs/W3_angle_quality_features.md`, `unity/CameraQualityProbe.cs`, `scorer/rig_config.json` |
| W4 | Prototype a simple angle scorer on logged data | `scorer/angle_scorer.py`, `scorer/video_features.py`, `results/` , `W3-W4_report.html` |

## Run it

```bash
pip install pandas numpy matplotlib opencv-python
cd scorer

# 1) score every candidate camera on the telemetry log (+ robustness check)
python angle_scorer.py --csv ../data/NorthStarTelemetry.csv --out ../results --sensitivity 300

# 2) same, restricted to the three cameras that exist today
python angle_scorer.py --csv ../data/NorthStarTelemetry.csv --out ../results/existing_3_cameras \
    --cameras PLAYER,LEFT_DIRECTOR,RIGHT_DIRECTOR --sensitivity 300

# 3) image-based features from a recording (Game-view crop in recording pixels)
python video_features.py --video ../data/recording.mp4 --crop 600,220,1860,1320 --fps 5 --start 8 \
    --segments "8:21.9:LEFT_DIRECTOR,21.9:31.3:PLAYER,31.3:62.9:RIGHT_DIRECTOR" --out ../results

# later: features measured in Unity, weights learned from Sherzod's ratings
python angle_scorer.py --csv ../data/NorthStarTelemetry.csv --probe camera_quality_X.csv --ratings ratings.csv
```

## Results files
- `results/summary.json`: headline numbers (mean score, cuts, line crossings, sensitivity)
- `results/angle_features_long.csv`: every feature for every camera at every timestep
- `results/shot_selection.csv`: logged camera vs scorer's choice per timestep
- `results/per_camera_feature_means.csv`, `results/*.png`: charts used in the report
- `results/video_features_*.csv`, `results/video_summary.json`: blackout/motion measurements from the recording

## Caveats
Rig offsets and keypoints in `rig_config.json` are **estimated** from the recording. TRAILING/WIDE are proposed angles that have not been built yet, so their occlusion is a prior (0.8), not a measurement. The log is 1 Hz. See section 0 of the W3 doc.
