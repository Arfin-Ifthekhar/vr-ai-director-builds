# Demo plan and script: AutoDirector in the Karting desktop scene

This file plans the seven days before the demo, gives a five-minute spoken and on-screen script, lists what the project can and cannot honestly claim, and sets out a backup plan if Unity or the headset misbehaves. It assumes the steps in `08_karting_runbook.md` and the checks in `10_karting_todo_chatgpt_unity_tasks.md`. The demo date is not stated in the project files, so the days are numbered Day 1 to Day 7, with Day 7 as the demo day. Nothing has been run in Unity yet, so every "done when" line is something to observe, not something already true. The demo uses the desktop scene only; the headset is not part of it.

## 1. Seven-day plan

**Day 1: get the game running.** Covers K1 to K3 in `10_...`.
- Clone the game, open it in 2022.3.37f1, add the package, import the Karting sample, set up MainScene with menu 3, press Play.
- *Done when:* Play runs in MainScene with no red errors in the Console, and the 2x2 grid is visible.

**Day 2: drive and watch the opponents.** Covers K4 and K5.
- Drive one lap on the keyboard. Take screenshots of the opponents at about 10 s and 60 s.
- Write down anything that does not work (for example the throttle issue in section 7 of `08`).
- *Done when:* one lap has been driven, two opponent screenshots exist, and every problem found is written in the worklog with its evidence.

**Day 3: the racing loop and an automatic run.** Covers K6 and K7.
- Check the yellow loop against the road. If it is wrong, record a new loop with F10 and apply the fix in section 10 of `08`.
- Run the player on autopilot for 5 minutes and check the log.
- *Done when:* `check_log.py` prints `OK: structurally valid` for a 5-minute autopilot run, and the kart stays on the road for most of it (or the off-road spots are recorded).

**Day 4: labelled sessions (a human does this).** Covers K8. This day cannot be done by ChatGPT or by the assistant: a person has to sit at the keyboard and press F1 to F4.
- Record three labelled sessions. Use 5 minutes for the first three, which is for testing. Start the real data collection after this day.
- *Done when:* three `.jsonl` files exist, each passes `check_log.py`, and each has `manual` rows in its `sources` count.

**Day 5: train, then run the learned model.** Covers K9, K10 and the Learned part of `08` section 15.
- Train on the Karting sessions with `--game karting`. Read `report.md` in full before you quote any number.
- Copy the model into StreamingAssets, switch to Learned with F7 or the Brain field, and run it for 3 minutes.
- Optional if time allows: K11, the VR scene check, which only records what happens without a headset.
- *Done when:* the model file and `report.md` exist, Learned mode prints `[AutoDirector] Learned model loaded.`, and the run finishes without errors.

**Day 6: rehearse and record the backup.** No new features.
- Record the backup videos (section 4 below). Do two full rehearsals of the script in section 2, each within 5 minutes.
- Prepare the results page: `demo_report.py` if it exists by then, otherwise the table from `report.md`.
- *Done when:* two rehearsals run inside 5 minutes each, and the backup videos are saved on two devices.

**Day 7: demo day.** Freeze the copy: make no code or scene changes after the morning check.
- Morning: run the desktop scene once. Decide go or no-go 30 minutes before the demo, using section 4.
- *Done when:* the demo has been given, and the claims in section 3 were read out or shown.

## 2. Five-minute live demo script

Each row is one step. "Say" is spoken, plain English. "Show" is what is on screen. Times are targets, not requirements.

| Time | Say | Show |
|---|---|---|
| 0:00 to 0:30 | "A live stream of a VR or driving game needs someone to switch cameras all the time. This project tries to make that switching automatic, and it is a student project." | Title slide, then the Game view of MainScene |
| 0:30 to 1:15 | "The director has four spectator cameras: Wide, Follow, Orbit and CloseUp. It picks one for the stream." | The 2x2 grid live. Point at the green outline on the live tile. Press F8 to hide and show the grid once. |
| 1:15 to 2:15 | "The first brain is rule-based. It is a set of hand-written scores, and it is the baseline the learned one has to beat." | Press F9 for the clean program view. Let it run about 20 seconds, then press F9 to return to the grid. |
| 2:15 to 3:15 | "The second brain is a small neural network trained on labels from one person's choices. Here I switch to it live." | Press F7 to switch to Learned. Point at the overlay (`AUTO (Learned)`). Point at the grid. |
| 3:15 to 4:00 | "This is an overtake. [Point to it.] The director cut to [camera] at that moment. (If it did not, say so.)" | The pre-selected overtake moment from the rehearsal (see section 4, the backup clip). Do not rely on a live overtake. |
| 4:00 to 4:30 | "These are the numbers from training. The sample is N sessions, from one labeller, and these are held-out results." | The results page (`demo_report.py`, if it exists) or the table from `report.md`. Show the sample size on the same screen. |
| 4:30 to 5:00 | "Here is what this does not show yet." | The list in section 3, "cannot claim" part. Read at least three items out loud. |

Notes for the presenter:
- "Side by side": live, the director shows one brain at a time. Switch with F7 and say so. For a true side-by-side, put the rule and learned clips next to each other in a video editor, and use that as the backup.
- Autopilot drives the kart, so no one has to drive during the demo. Turn **Autopilot Player** on before Play (section 9 of `08`).
- Do not press F1 to F4 during the demo unless you are showing manual labelling. Pressing a key forces a camera and makes the rest of the run a manual run.

## 3. What we can and cannot claim

Only claim an item if the matching check in `10_...` has a PASS and its evidence file exists.

**Can claim (after the checks pass):**
- The package adds four spectator cameras and a rule-based director to the Karting desktop scene. (K3 to K5)
- Each camera decision is logged, with its source (`rule`, `manual` or `model`). (K6)
- The pipeline runs end to end: logged sessions, then training, then a model file, then Learned mode in Unity. (K8 to K10, and the Learned run in `08`)
- A learned model trained on N sessions recorded by one person agreed with that person on X% of ticks on held-out sessions. Quote the numbers from `report.md`, and always give N and the labeller. Do not quote data from the simulated bot.

**Cannot claim (not done, or not possible with this project yet):**
- That viewers prefer the learned director. No viewer study has been run. The protocol is in `05_viewer_study_protocol.md`.
- That the director matches human taste, or that it matches a human director in general. There is one labeller and a few sessions.
- Anything about VR, a headset or Quest Link. Nothing has been tested with a headset.
- Frame rate, GPU cost or stream quality in VR. Nothing has been measured. See `07_headset_checklist_for_user.md`.
- That the demo bot's labels show anything about human performance. The bot is a made-up rule for testing the plumbing.
- That it works in NorthStar or on any other game. The NorthStar adapter has never been run, and the features have not been tested across games.
- That Karting Hit events work. `KartBounce` is not attached to any kart in this copy, so no Hit events are expected.
- That the director has a real steering wheel or real players in the loop. The demo uses autopilot.

**Known gaps to mention if asked:**
- Scores use geometry only (is the subject visible, framed, not blocked). They do not look at image content.
- The crossfade blends the last frame of the old camera. It is not a second live render.
- Lap events may not fire in MainScene because the desktop kart has no `Player` tag (see `08`, section 17).

## 4. Backup plan

Decide the level 30 minutes before the demo, and do not try to fix Unity on stage.

**Level 0, prepare (Day 6):**
- Record three clips with OBS, using F9 clean view: a 3-minute Rule run, a 3-minute Learned run from the same kind of race, and a 30-second overtake or crash moment.
- Keep copies on two devices, and keep the `report.md` and `check_log.py` output as PDF or text files.

**Level 1, Unity will not open or crashes:**
- Play the Rule and Learned clips. Say they were recorded before the demo and show the report.
- Show `report.md` and the `check_log.py` output in a terminal.

**Level 2, Learned mode fails live:**
- Run Rule only, and show the learned clip. Say the live learned run failed, and give the cause if known (for example, the Console warning from section 15 of `08`).

**Level 3, the Karting scene fails:**
- Use the package's own demo scene, which needs no game: Tools > AutoDirector > Add Director To Scene (Demo, no headset), then Play. Say clearly that this is the test scene in the package, not the Karting game.

**Level 4, headset or VR is involved:**
- Do not use it. The demo is desktop only. Say the headset part is not yet tested.

**Always:**
- Autopilot runs the race, so the presenter only needs to press F7 or F9.
- If the Console shows red errors during the demo, stop talking about the result and say so.
