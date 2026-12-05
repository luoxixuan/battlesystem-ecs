# Simulation owner-thread contract

Each battle world ticks and mutates on one owner thread. This is the same model
on desktop, Android and WebAssembly; there is no parallel execution toggle.
Independent worlds need not share an owner. In Debug the first Tick binds the
world and the owner-thread checks are compiled out of Release. Initialize an
unbound world on one thread at a time; a host may hand off a world only at a
quiescent boundary using the internal owner-reset mechanism where applicable.

Callers must deliver input, enqueue gameplay commands, subscribe, and read or
mutate live ECS stores on the owner thread. A host with network or background
producers should queue immutable input outside the world and drain it on the
owner before the appropriate gameplay boundary. Off-thread readers must consume
host-published snapshots, not the mutable store arrays. The core has no
cross-thread ingress queue.

Callbacks may re-enter gameplay APIs on the same owner; this does not permit a
nested Tick. Preserve the existing snapshots, ordering and boundary semantics.
Per-process configuration caches and framework pools are not world-local state
and retain their own synchronization.
