Assignment 3 - control room and director plan (Karting VR)
Written 2026-10-16. Read the report (Docs) first; this file only says how to run things.

What is verified and what is not
- Verified: dashboard (dashboard_test/admin.html) in Chrome against the replay server; director tests (director_tests).
- Type-checked only (never run in Unity): everything under AutoDirector/ (ExhaustiveTelemetry, admin API in WebStreamer/MjpegHttpServer, KartingAdapter changes).
- Not built: the Quest APK with the dashboard, 1080p/24 fps.

Try the dashboard without Unity or a headset
  cd dashboard_test
  python3 -m pip install pillow
  python3 mock_game_server.py --port 8080
  open http://127.0.0.1:8080/admin
(The pictures are labelled stand-in diagrams; the numbers replay the real pilot sessions in pilot_data/.)

Repeat the director test
  copy director_tests/director_eval.py into AutoDirector/AutoDirector/training/ (needs autodirector_ml and numpy)
  python3 director_eval.py <folder with session_*.jsonl> --out eval_a3

AutoDirector/com.capstone.autodirector is the full updated package (new: Runtime/Core/TelemetryModel.cs,
Runtime/Telemetry/ExhaustiveTelemetry.cs, Runtime/Resources/AutoDirector/admin.html; changed: WebStreamer, MjpegHttpServer,
AutoDirectorController, Samples~/Karting/KartingAdapter.cs). It does not replace your existing Desktop AutoDirector folder.
telemetry_schema.csv lists all 319 columns.
