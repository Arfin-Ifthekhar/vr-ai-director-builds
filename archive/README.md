# Archive: earlier semester work

Work from before VR AI Director became a stand-alone streaming app (September – November 2026). It is kept so you can see how the project developed and reuse parts of it. Nothing here is built or tested by the current scripts.

Only source code, documents and small data are included. Left out: screen recordings, Android APKs, Unity `Library`/`Temp` folders, the 265 MB intermediate video work folder, and Unity's own Karting Microgame template (it is Unity's, not ours; get it from the Unity Asset Store / Unity Hub learning projects).

| Folder | What it is | Start with |
|---|---|---|
| `01-project-plan` | Gantt chart and task list for the semester | `Project_Gantt.pdf` |
| `02-week3-4-angle-scorer` | Weeks 3–4: features that rate a camera angle (framing, occlusion, motion) and a scorer that picks shots; results on recorded data, including North Star telemetry | `README.md`, `W3-W4_report.html` |
| `03-autodirector-unity-package` | The original AutoDirector Unity package `com.capstone.autodirector`: camera rig, rule-based and learned directors, switching, program output, MJPEG web streamer, telemetry logger, tests, Karting and North Star samples. `Runtime/Integration/VRAIDirectorLink.cs` here is an older copy; the current one is `build-service/AutoDirector-link/VRAIDirectorLink.cs` | `com.capstone.autodirector/README.md` |
| `04-autodirector-ml-training` | Python pipeline that trains the learned director from labelled telemetry, evaluates it and checks rater agreement | `README.md`, `train.py`, `evaluate.py` |
| `05-karting-integration` | Our changes to the Karting Microgame: race setup script and the edited main scene | `AutoDirectorKarting/KartingRaceSetup.cs` |
| `06-pilot-data-2026-10-13` | Four pilot telemetry sessions (JSON lines, 10 Hz) and the trained model with its report | `model/report.md` |
| `07-assignment3` | Assignment 3: web dashboard test against a mock game server, director evaluation with figures, telemetry schema, report | `README.txt`, `Assignment3_Report.pdf` |
| `08-planb-quest3-standalone` | Plan B: the Karting game running stand-alone on Quest 3 with in-headset web streaming | `README.txt`, `PlanB_Quest3_Standalone_Guide.pdf` |
| `09-early-docs` | Karting runbook, demo plan and script, status notes, web-stream notes, AutoDirector tutorials, workflow overview | `08_karting_runbook.md` |
