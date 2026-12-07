# Prism Studio — UI/UX mockup

Light mode only, as requested. This is a presentation prototype; metrics, footage, accounts, and live actions are simulated.

## Screens and states

1. **Studio** — Program preview, camera angles, live controls, local performance and dock.
2. **Game library** — Supported catalog, ready state, game details and launch actions.
3. **AI director** — Style selection, camera smoothing and director decision history.
4. **Camera rules** — Enabled angles, manual selection and geometry entry point.
5. **Director behavior** — Horizon, visibility, event priority and fallback controls.
6. **Director presets** — Action, exploration and conversation presets.
7. **Audio mixer** — Independent channels, volume, mute, meters and master output.
8. **Audio devices** — Application capture, headset microphone and monitoring.
9. **Audio processing** — Noise suppression, limiter, voice priority and disconnect behavior.
10. **Broadcast details** — Metadata, visibility, category and channel preview.
11. **Broadcast output** — 720p30 floor, encoder, bitrate, reconnect and local recording.
12. **YouTube channel** — Account state, permissions, channel switching and disconnect.
13. **Session library** — History, recording status, filtering and session reports.
14. **Empty state** — A useful starting point for a new broadcast.
15. **System health** — Local latency, frame cadence, pipeline and recovery states.
16. **General settings** — Readiness checks, notifications, restoration and recording.
17. **Appearance & accessibility** — Light materials, reduced transparency, reduced motion and larger text.
18. **Keyboard shortcuts** — Direct access to cameras, automation, search and microphone.
19. **Local storage** — Recording location, reports, export and reset preferences.
20. **Creator account** — Personal workspace, YouTube link and product information.
21. **Screen map** — All primary pages and interaction states in one place.
22. **Design system** — Actions, status, switches, sliders, material and icon family.
23. **Welcome & onboarding** — First-run introduction and setup sequence.
24. **Preflight checks** — Game, video, local delay, audio and channel readiness.
25. **Connect YouTube** — Account selection and authorization handoff preview.
26. **Camera geometry** — Field of view, distance and wall avoidance.
27. **Network recovery** — Preserve the local preview during a YouTube interruption.
28. **Device recovery** — Replace an unavailable microphone without losing game audio.
29. **Performance recovery** — Reduce spectator effects while preserving the quality floor.
30. **End-stream confirmation** — Explicit confirmation and recording summary.
31. **Removal confirmation** — Clear destructive action and retained local recordings.
32. **Go-live review** — Final title, visibility and local recording choice.
33. **Live studio** — Live state, clear end-stream control, independent local preview.
34. **Session summary** — Recording, performance summary and director timeline.
35. **Notification popover** — Concise status updates with a clear-all action.
36. **Account popover** — Workspace, appearance and account shortcuts.
37. **Command search** — Searchable navigation with matching results.
38. **Compact studio** — Responsive layout preserving navigation and critical controls.
39. **Accessible appearance** — Reduced transparency and larger supporting text.

## Interactive journeys

- Studio → Go live → preflight → final review → live state → end confirmation → session report.
- Game library → game details → studio preview.
- AI director → style, camera enablement, smoothing, hold time, behavior and geometry sheet.
- Audio mixer → channel toggles, volume, device selection, processing and sound check.
- Broadcast → metadata, output preferences, YouTube connect/disconnect.
- Settings → general, light appearance, accessibility, keyboard shortcuts, storage and account.
- Screen map → all pages, dialogs, account popover, notifications and recovery previews.

## Interaction and layout checks

- Main pages and subpages rendered without JavaScript runtime errors.
- The complete simulated go-live/end-stream journey was exercised.
- Navigation and command search were checked; stale state restoration was corrected.
- Main layouts checked at 1024, 768, 375 and 320 CSS pixels with no horizontal overflow detected.
- Reduced transparency and larger-text controls were exercised.
- Light-only appearance replaced the earlier dark-mode option.

## Visual direction

See Design_Philosophy.md for the Luminous Precision direction developed using Anthropic canvas-design. The PDF includes a clickable contents page and full-screen studies.
