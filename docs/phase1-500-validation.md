# Battle ECS 500-cap Phase 1 validation

This change covers allocation and unnecessary scanning only. It does not change spatial cell storage, snapshot epochs, or chain/grid ownership.

- The typed spawn path uses the configured base type without parsing a display string. Regular wave display names are generated lazily and retain their existing visible format. The original AddEnemy string overload still accepts old callers. Deliberately special spawn paths may still use it.
- Serial small batches are unchanged; the parallel movement entry point reuses its delegate. The four active counters avoid scans only while the engine controls writes. A reference to a legacy mutable array forces a conservative fallback.
- The path modifier list preserves ascending ID order. Grid ranges and dirty markers read only the live cell count, so stale tail IDs are unreachable. The null and console buses declare no position-event interest. Spawning clears only the current entity's trap cooldown record.

## Independent player validation

In the isolated player the D configuration (direct small-batch dispatch, quiet disabled console logs) is held fixed. Only Phase 1 changes. No experimental snapshot sharing, death pipeline, or event-clear changes are enabled.

| Xiaomi Android ARM64 Non-Development IL2CPP | D mean ms | Phase 1 mean ms | D P99 ms | Phase 1 P99 ms |
| --- | ---: | ---: | ---: | ---: |
| 500 cap (8 paired rounds) | 1.10661 | 1.10068 | 1.70815 | 1.70875 |
| 80 cap (8 paired rounds) | 0.73326 | 0.70488 | 0.84140 | 0.80645 |

Values are medians of the per-round statistics. The 500-cap timing was effectively flat; the 80-cap paired mean decreased 4.57%, with 7 of 8 wins. Each arm has 120 warmup and 600 measured ticks, moving and replenished enemies, seed 42, and 20 towers. The stopwatch covers the simulation tick only, not refill, loading, rendering or UI. The benchmark already skipped null position events and stale grid payload clears in both arms; those are not credited as its timing gain. This is an experimental A/B, not a performance claim for a full Unity game.

500-cap state/death/extended digests: 2584A4186A3A9911 / 439BABCC99790390 / 1D530B32D7297A58; grid, damage, resource, event and abort counters zero. 332 Release unit tests passed.

Allocation diagnostics are separate from clean timing. On the same phone, a Development build measuring the 600-tick Unity frame including refill reported 8,398,773 -> 5,507,857 bytes (median, 8 paired rounds). This is not a non-instrumented runtime allocation measurement or a per-method allocation attribution. The Phase 2 pre-audit and hardware refill acceptance are separate.
