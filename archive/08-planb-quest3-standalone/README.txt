Plan B: Karting game + AI director running on the Meta Quest 3 itself (experiment)
- Guide:  PlanB_Quest3_Standalone_Guide.pdf  (install, play, open the page, tuning, status)
- APK/    Karting_AutoDirector_Quest3.apk  (built 14 Oct 2026, Unity 2022.3.37f1, arm64, OpenXR)
- PlanB_Quest3_source/  only the new files (scripts, editor tools, Quest scene) + the two edited game scripts
- Full buildable project copy: ~/UnityProjects/PlanB_Quest3_Standalone/VR_Karting_Quest3
The original projects were not changed. Not yet tested on a headset.

--- 2026-10-16 update (NOT yet built/tested) ---
Stream raised to 1920x1080 @ 24 fps with a native Android JPEG encoder.
Changed files are in PlanB_Quest3_source/Packages_edited_in_copy/Streaming (copy into
Packages/com.capstone.autodirector/Runtime/Streaming/) and PlanB_Quest3/Editor + Scenes.
The APK in APK/ is still the older 854x480 build.
