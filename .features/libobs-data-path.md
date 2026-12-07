# libobs data path needs a trailing separator (2026-11-20, released in 0.4.5)

## Problem
On the first Windows PC to run the app (0.4.4), System health showed "D3D11 video initialization failed (libobs code -1)". Because of this, the video engine never started: no preview, no capture, no audio devices, and no going live.

## Cause
libobs 33 finds its shader effects with `check_path(file, data_path)`, which joins `path + file` with no separator (libobs/obs-internal.h:203).
- The app called `obs_add_data_path(Path.Combine(root, "data", "libobs"))` with no trailing separator.
- So libobs looked for `...\data\libobsdefault.effect`, didn't find it, and `obs_init_graphics` returned OBS_VIDEO_FAIL (-1).
- libobs's built-in fallback, `../../data/libobs/`, is relative to the working directory, which only works when OBS runs from `bin/64bit`.

## Change
- `src/VRAIDetector.Media/EmbeddedMediaEngine.cs`: new `LibobsDataPath(root)` returns the folder with a trailing separator, and is used for `obs_add_data_path`.
- New test `tests/VRAIDetector.Media.Tests/LibobsDataPathTests.cs`: each of the 11 effects libobs 33 loads at start-up must be found by plain concatenation, using the shipped runtime. All 11 cases fail without the fix.
- Module data paths needed no change: `obs_find_module_file` adds its own '/'.

## Not verified
Real Windows start-up. Other D3D11 or encoder problems may show up only after this one is fixed.

## Originals
`.features/originals-2026-11-20/before-libobs-data-path.tgz`

## Released as 0.4.5 (2026-11-20)
- **Version bump:** originals in `.features/originals-2026-11-20/before-0.4.5-bump.tgz`.
- **Tests before building:** App 43, GameIntegration 80, Media 39, Services 73 (1 skipped), GameBuilder 19, backend 55.
- **Build:** `verify-release.py` passed.
- **Installer:** sha256 `c775e4b9…7bfc`, 72,970,387 bytes. Worker version 5b13a8bc.
- **Downloaded back from the live site:** the installer, the DeveloperKit and the Game Builder all match SHA256SUMS. `/v1/app-release` reports 0.4.5.
