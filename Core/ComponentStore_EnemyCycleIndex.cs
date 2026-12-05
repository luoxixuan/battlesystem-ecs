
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
            get { AssertOwnerThread(); _InvulnerabilitySlotsEscaped = true; return EnemyInvulnFramesLeftSlots; }
            set { AssertOwnerThread(); _InvulnerabilitySlotsEscaped = true; EnemyInvulnFramesLeftSlots = value; }
        }
        internal bool MayHaveInvulnerabilityEnemies => _InvulnerabilitySlotsEscaped || _trackedInvulnerabilityCount != 0;
        internal void SetEnemyInvulnerabilityFrames(int id, int value)
        {
            int old = EnemyInvulnFramesLeftSlots[id];
            EnemyInvulnFramesLeftSlots[id] = value;
            if ((old > 0) != (value > 0))
                _trackedInvulnerabilityCount += value > 0 ? 1 : -1;
        }

        private bool _PhaserSlotsEscaped;
        private int _trackedPhaserCount;
        internal bool[] EnemyIsPhaserSlots = new bool[MAX_ENTITIES];
        // Legacy clients can still write the raw array. Once a reference escapes,
        // the scheduler never trusts the incremental count for this component again.
        public bool[] EnemyIsPhaser
        {
            get { AssertOwnerThread(); _PhaserSlotsEscaped = true; return EnemyIsPhaserSlots; }
            set { AssertOwnerThread(); _PhaserSlotsEscaped = true; EnemyIsPhaserSlots = value; }
        }
        internal bool MayHavePhaserEnemies => _PhaserSlotsEscaped || _trackedPhaserCount != 0;
        internal void SetPhaserPresence(int id, bool value)
        {
            bool old = EnemyIsPhaserSlots[id];
            if (old == value) return;
            EnemyIsPhaserSlots[id] = value;
            _trackedPhaserCount += value ? 1 : -1;
        }

        private bool _BlinkerSlotsEscaped;
        private int _trackedBlinkerCount;
        internal bool[] EnemyIsBlinkerSlots = new bool[MAX_ENTITIES];
        // Legacy clients can still write the raw array. Once a reference escapes,
        // the scheduler never trusts the incremental count for this component again.
        public bool[] EnemyIsBlinker
        {
            get { AssertOwnerThread(); _BlinkerSlotsEscaped = true; return EnemyIsBlinkerSlots; }
            set { AssertOwnerThread(); _BlinkerSlotsEscaped = true; EnemyIsBlinkerSlots = value; }
        }
        internal bool MayHaveBlinkerEnemies => _BlinkerSlotsEscaped || _trackedBlinkerCount != 0;
        internal void SetBlinkerPresence(int id, bool value)
        {
            bool old = EnemyIsBlinkerSlots[id];
            if (old == value) return;
            EnemyIsBlinkerSlots[id] = value;
            _trackedBlinkerCount += value ? 1 : -1;
        }

        private bool _LeaperSlotsEscaped;
        private int _trackedLeaperCount;
        internal int[] EnemyLeaperArchetypeSlots = new int[MAX_ENTITIES];
        // Legacy clients can still write the raw array. Once a reference escapes,
        // the scheduler never trusts the incremental count for this component again.
        public int[] EnemyLeaperArchetype
        {
            get { AssertOwnerThread(); _LeaperSlotsEscaped = true; return EnemyLeaperArchetypeSlots; }
            set { AssertOwnerThread(); _LeaperSlotsEscaped = true; EnemyLeaperArchetypeSlots = value; }
        }
        internal bool MayHaveLeaperEnemies => _LeaperSlotsEscaped || _trackedLeaperCount != 0;
        internal void SetEnemyLeaperArchetype(int id, int value)
        {
            int old = EnemyLeaperArchetypeSlots[id];
            EnemyLeaperArchetypeSlots[id] = value;
            if ((old != 0) != (value != 0))
                _trackedLeaperCount += value != 0 ? 1 : -1;
        }

    }
}
