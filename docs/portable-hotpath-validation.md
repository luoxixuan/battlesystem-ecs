# Portable combat hot-path candidates

This branch ports three changes from the isolated v2.1/v2.2 benchmark onto
the stock engine: reset only touched dense occupancy counters, direct calls
for small/single-thread movement and burrow loops, and skip formatting
pickup strings for the built-in console logger only when it is disabled.
Large multi-core loops retain the original parallel dispatch. A custom
renderer or an enabled logger still receives the same messages.

The following numbers come from the isolated benchmark, not from a build of
this branch. PC .NET timings/cache counters are not an acceptance criterion.
The Android data is MuMu ARM64; browser data is desktop Edge WebAssembly, not
mobile Web or a mini-game device.

- v2.1 at 500 moving enemies: clears 36,027 -> 268 B per tick; clean whole-tick
  timings were effectively unchanged in both measured runtimes.
- v2.2 replaces 1,000 per-entity delegate invocations per 500-enemy tick
  across two sites, but isolated timing improvements are small and mixed.
- Skipping disabled pickup log formatting wins four of four rotated clean
  pairs in each runtime at cap 500: MuMu 1.776 -> 1.634 ms and Edge WASM
  0.822 -> 0.771 ms (medians of arm means). Replay digests match, zero drops.
- Per-thread allocation bytes were unavailable in both target runtimes.
  PC .NET allocation observations are diagnostic only.

APK, Web build output and temporary profiling data are not part of Git.
