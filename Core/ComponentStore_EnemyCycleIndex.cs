using System.Threading;

namespace BattleSystemECS.Core
{
    public partial class ComponentStore
    {
        private bool _InvulnerabilitySlotsEscaped;
        private int _trackedInvulnerabilityCount;
        internal int[] EnemyInvulnFramesLeftSlots = new int[MAX_ENTITIES];
        // Legacy clients can still write the raw array. Once a reference escapes,
        // the scheduler never trusts the incremental count for this component again.
        public int[] EnemyInvulnFramesLeft
        {
            get { Volatile.Write(ref _InvulnerabilitySlotsEscaped, true); return EnemyInvulnFramesLeftSlots; }
            set { Volatile.Write(ref _InvulnerabilitySlotsEscaped, true); EnemyInvulnFramesLeftSlots = value; }
        }
        internal bool MayHaveInvulnerabilityEnemies => Volatile.Read(ref _InvulnerabilitySlotsEscaped) || Volatile.Read(ref _trackedInvulnerabilityCount) != 0;
        internal void SetEnemyInvulnerabilityFrames(int id, int value)
        {
            int old = Interlocked.Exchange(ref EnemyInvulnFramesLeftSlots[id], value);
            if ((old > 0) != (value > 0))
                Interlocked.Add(ref _trackedInvulnerabilityCount, value > 0 ? 1 : -1);
        }

        private bool _PhaserSlotsEscaped;
        private int _trackedPhaserCount;
        internal bool[] EnemyIsPhaserSlots = new bool[MAX_ENTITIES];
        // Legacy clients can still write the raw array. Once a reference escapes,
        // the scheduler never trusts the incremental count for this component again.
        public bool[] EnemyIsPhaser
        {
            get { Volatile.Write(ref _PhaserSlotsEscaped, true); return EnemyIsPhaserSlots; }
            set { Volatile.Write(ref _PhaserSlotsEscaped, true); EnemyIsPhaserSlots = value; }
        }
        internal bool MayHavePhaserEnemies => Volatile.Read(ref _PhaserSlotsEscaped) || Volatile.Read(ref _trackedPhaserCount) != 0;
        internal void SetPhaserPresence(int id, bool value)
        {
            bool old = EnemyIsPhaserSlots[id];
            if (old == value) return;
            EnemyIsPhaserSlots[id] = value;
            Interlocked.Add(ref _trackedPhaserCount, value ? 1 : -1);
        }

        private bool _BlinkerSlotsEscaped;
        private int _trackedBlinkerCount;
        internal bool[] EnemyIsBlinkerSlots = new bool[MAX_ENTITIES];
        // Legacy clients can still write the raw array. Once a reference escapes,
        // the scheduler never trusts the incremental count for this component again.
        public bool[] EnemyIsBlinker
        {
            get { Volatile.Write(ref _BlinkerSlotsEscaped, true); return EnemyIsBlinkerSlots; }
            set { Volatile.Write(ref _BlinkerSlotsEscaped, true); EnemyIsBlinkerSlots = value; }
        }
        internal bool MayHaveBlinkerEnemies => Volatile.Read(ref _BlinkerSlotsEscaped) || Volatile.Read(ref _trackedBlinkerCount) != 0;
        internal void SetBlinkerPresence(int id, bool value)
        {
            bool old = EnemyIsBlinkerSlots[id];
            if (old == value) return;
            EnemyIsBlinkerSlots[id] = value;
            Interlocked.Add(ref _trackedBlinkerCount, value ? 1 : -1);
        }

        private bool _LeaperSlotsEscaped;
        private int _trackedLeaperCount;
        internal int[] EnemyLeaperArchetypeSlots = new int[MAX_ENTITIES];
        // Legacy clients can still write the raw array. Once a reference escapes,
        // the scheduler never trusts the incremental count for this component again.
        public int[] EnemyLeaperArchetype
        {
            get { Volatile.Write(ref _LeaperSlotsEscaped, true); return EnemyLeaperArchetypeSlots; }
            set { Volatile.Write(ref _LeaperSlotsEscaped, true); EnemyLeaperArchetypeSlots = value; }
        }
        internal bool MayHaveLeaperEnemies => Volatile.Read(ref _LeaperSlotsEscaped) || Volatile.Read(ref _trackedLeaperCount) != 0;
        internal void SetEnemyLeaperArchetype(int id, int value)
        {
            int old = Interlocked.Exchange(ref EnemyLeaperArchetypeSlots[id], value);
            if ((old != 0) != (value != 0))
                Interlocked.Add(ref _trackedLeaperCount, value != 0 ? 1 : -1);
        }

    }
}
