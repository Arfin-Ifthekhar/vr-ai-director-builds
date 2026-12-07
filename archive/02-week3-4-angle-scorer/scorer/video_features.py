#!/usr/bin/env python3
"""
video_features.py  -  image-based angle-quality features from a screen/OBS recording.

Complements angle_scorer.py: the CSV says WHERE the camera is, the video shows WHAT the
spectator actually saw. This is how we caught the PLAYER-camera blackout in the
2026-10-02 recording, which no telemetry column reveals.

Per sampled frame of the Game-view region it measures
  dark_frac      share of pixels with luminance < 0.08     -> occlusion / blackout proxy (visibility)
  sharpness      variance of the Laplacian (normalised)    -> clarity proxy (framing)
  shift_px_s     global image shift between frames, px/s  -> apparent camera motion (motion / comfort)
  diff_mean      mean absolute frame difference (0-1)      -> flicker / visual change (motion)
and summarises them per labelled camera segment.

Usage
-----
python video_features.py --video rec.mp4 --crop 600,220,1860,1320 --fps 5 --start 8 \
    --segments "8:21.5:LEFT_DIRECTOR,21.5:30.5:PLAYER,30.5:63:RIGHT_DIRECTOR" --out ../results

--crop is x,y,w,h of the Game view in the recording's pixel coordinates. For OBS clips that
capture only the Game view, omit --crop.
"""
import argparse
import json
import os
import subprocess

import cv2
import numpy as np
import pandas as pd


def frames(video, fps, start, crop, width=640):
    vf = [f"fps={fps}"]
    if crop:
        x, y, w, h = crop
        vf.insert(0, f"crop={w}:{h}:{x}:{y}")
    vf.append(f"scale={width}:-2")
    cmd = ["ffmpeg", "-v", "error", "-ss", str(start), "-i", video, "-vf", ",".join(vf),
           "-f", "image2pipe", "-vcodec", "png", "-"]
    data = subprocess.run(cmd, capture_output=True, check=True).stdout
    sig = b"\x89PNG\r\n\x1a\n"
    parts = data.split(sig)[1:]
    for p in parts:
        img = cv2.imdecode(np.frombuffer(sig + p, np.uint8), cv2.IMREAD_COLOR)
        if img is not None:
            yield img


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--video", required=True)
    ap.add_argument("--crop", default=None)
    ap.add_argument("--fps", type=float, default=5)
    ap.add_argument("--start", type=float, default=0)
    ap.add_argument("--segments", default=None, help="start:end:LABEL,... in seconds of the original video")
    ap.add_argument("--dark", type=float, default=0.08)
    ap.add_argument("--out", default="results")
    a = ap.parse_args()
    os.makedirs(a.out, exist_ok=True)
    crop = tuple(int(v) for v in a.crop.split(",")) if a.crop else None

    rows, prev = [], None
    for i, img in enumerate(frames(a.video, a.fps, a.start, crop)):
        t = a.start + i / a.fps
        g = cv2.cvtColor(img, cv2.COLOR_BGR2GRAY).astype(np.float32) / 255.0
        dark_frac = float((g < a.dark).mean())
        sharp = float(cv2.Laplacian(g, cv2.CV_32F).var())
        if prev is not None:
            win = cv2.createHanningWindow(g.shape[::-1], cv2.CV_32F)
            (dx, dy), _ = cv2.phaseCorrelate(prev, g, win)
            shift = float(np.hypot(dx, dy) * a.fps)
            diff = float(np.abs(g - prev).mean())
        else:
            shift, diff = np.nan, np.nan
        rows.append(dict(t=round(t, 3), dark_frac=dark_frac, sharpness=sharp,
                         shift_px_s=shift, diff_mean=diff, width_px=g.shape[1]))
        prev = g
    df = pd.DataFrame(rows)

    if a.segments:
        df["camera"] = "UNLABELLED"
        for seg in a.segments.split(","):
            s, e, lab = seg.split(":")
            df.loc[(df.t >= float(s)) & (df.t < float(e)), "camera"] = lab
    df.to_csv(os.path.join(a.out, "video_features_per_frame.csv"), index=False)

    # automatic blackout detection (frames where most of the view is dark)
    df["blackout"] = df.dark_frac > 0.4
    runs, cur = [], None
    for t, b in zip(df.t, df.blackout):
        if b and cur is None:
            cur = [t, t]
        elif b:
            cur[1] = t
        elif cur is not None:
            runs.append(cur)
            cur = None
    if cur is not None:
        runs.append(cur)

    summary = {"blackout_intervals_s": [[round(s, 2), round(e + 1 / a.fps, 2)] for s, e in runs]}
    if a.segments:
        seg = df.groupby("camera").agg(frames=("t", "size"), dark_frac=("dark_frac", "mean"),
                                       sharpness=("sharpness", "median"),
                                       shift_px_s=("shift_px_s", "median"),
                                       diff_mean=("diff_mean", "median")).round(4)
        seg["visibility_proxy"] = (1 - seg.dark_frac).round(3)
        seg.to_csv(os.path.join(a.out, "video_features_per_camera.csv"))
        summary["per_camera"] = json.loads(seg.to_json(orient="index"))
    json.dump(summary, open(os.path.join(a.out, "video_summary.json"), "w"), indent=2)
    print(json.dumps(summary, indent=2))


if __name__ == "__main__":
    main()
