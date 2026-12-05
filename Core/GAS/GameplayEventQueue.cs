using System;
using System.Diagnostics;
using System.Buffers;

namespace BattleSystemECS.Core.GAS
{
    /// <summary>Owner-thread event queue. Publication and consumption follow the gameplay boundaries.</summary>
    public sealed class GameplayEventQueue
    {
        internal interface IBufferPool
        {
            GameplayEvent[] Rent(int minimumLength);
            void Return(GameplayEvent[] buffer, bool clearArray);
        }

        private sealed class SharedBufferPool : IBufferPool
        {
            internal static readonly SharedBufferPool Instance = new SharedBufferPool();
            public GameplayEvent[] Rent(int minimumLength) => ArrayPool<GameplayEvent>.Shared.Rent(minimumLength);
            public void Return(GameplayEvent[] buffer, bool clearArray) => ArrayPool<GameplayEvent>.Shared.Return(buffer, clearArray);
        }

        private const ulong DigestOffset = 14695981039346656037UL;
        private const ulong DigestPrime = 1099511628211UL;
        private readonly CommandBuffer<GameplayEvent> _buffer;
        private readonly IBufferPool _bufferPool;
#if DEBUG
        private ComponentStore _owner;
        private readonly int _standaloneOwnerThread = Environment.CurrentManagedThreadId;
#endif

        [Conditional("DEBUG")]
        internal void AttachOwner(ComponentStore owner)
        {
#if DEBUG
            if (owner == null) throw new ArgumentNullException(nameof(owner));
            if (_owner != null && !ReferenceEquals(_owner, owner))
                throw new InvalidOperationException("Gameplay event queue already belongs to a different world.");
            _owner = owner;
#endif
        }

        [Conditional("DEBUG")]
        private void AssertOwnerThread()
        {
#if DEBUG
            if (_owner != null)
                _owner.AssertOwnerThread();
            else if (_standaloneOwnerThread != Environment.CurrentManagedThreadId)
                throw new InvalidOperationException("Gameplay event queue accessed from a non-owner thread.");
#endif
        }
        private ulong _sequenceDigest = DigestOffset;
        private long _publishedCount;
        private int _reservedCriticalSlots;
        private bool _digestEnabled;
        internal bool DigestEnabled
        {
            get { AssertOwnerThread(); return _digestEnabled; }
            set { AssertOwnerThread(); _digestEnabled = value; }
        }
        public GameplayEventQueue(int capacity, int reserved = 0) : this(capacity, reserved, SharedBufferPool.Instance) { }
        internal GameplayEventQueue(int capacity, int reserved, IBufferPool bufferPool)
        {
            _buffer = new CommandBuffer<GameplayEvent>(capacity, reserved);
            _bufferPool = bufferPool ?? throw new ArgumentNullException(nameof(bufferPool));
        }
        public int Count { get { AssertOwnerThread(); return _buffer.Count; } }
        public int PeakCount { get { AssertOwnerThread(); return _buffer.PeakCount; } }
        public int Capacity => _buffer.Capacity;
        public int Reserved => _buffer.Reserved;
        public int OverflowCount { get { AssertOwnerThread(); return _buffer.OverflowCount; } }
        public CommandRejection LastRejection { get { AssertOwnerThread(); return _buffer.LastRejection; } }
        /// <summary>累计成功发布事实的确定性摘要；Clear 不会抹掉历史摘要。</summary>
        public ulong SequenceDigest { get { AssertOwnerThread(); return _sequenceDigest; } }
        public long PublishedCount { get { AssertOwnerThread(); return _publishedCount; } }
        private Action _beforeBatchPublish;
        internal Action BeforeBatchPublish
        {
            get { AssertOwnerThread(); return _beforeBatchPublish; }
            set { AssertOwnerThread(); _beforeBatchPublish = value; }
        }
        internal bool TryPublishBatch(GameplayEvent[] values, bool critical = false)
        {
            AssertOwnerThread();
            if (values == null) throw new System.ArgumentNullException(nameof(values));
            if (values.Length == 0) return true;
            BeforeBatchPublish?.Invoke();
            if (!_buffer.CanAdd(values.Length + _reservedCriticalSlots, critical)) { _buffer.RecordCapacityRejection(critical); return false; }
            for (int i = 0; i < values.Length; i++)
                if (!_buffer.TryAdd(values[i], critical)) return false;
            _publishedCount += values.Length;
            if (DigestEnabled) for (int i = 0; i < values.Length; i++) AddToDigest(values[i]);
            return true;
        }

        internal bool TryPublishBatch(in GameplayEvent first, bool critical)
        {
            AssertOwnerThread();
            BeforeBatchPublish?.Invoke();
            if (!_buffer.CanAdd(1 + _reservedCriticalSlots, critical)) { _buffer.RecordCapacityRejection(critical); return false; }
            AppendOne(first, critical);
            return true;
        }

        internal bool TryPublishBatch(in GameplayEvent first, in GameplayEvent second, bool critical)
        {
            AssertOwnerThread();
            BeforeBatchPublish?.Invoke();
            if (!_buffer.CanAdd(2 + _reservedCriticalSlots, critical)) { _buffer.RecordCapacityRejection(critical); return false; }
            AppendOne(first, critical);
            AppendOne(second, critical);
            return true;
        }

        internal bool TryPublishBatch(in GameplayEvent first, in GameplayEvent second, in GameplayEvent third, bool critical)
        {
            AssertOwnerThread();
            BeforeBatchPublish?.Invoke();
            if (!_buffer.CanAdd(3 + _reservedCriticalSlots, critical)) { _buffer.RecordCapacityRejection(critical); return false; }
            AppendOne(first, critical);
            AppendOne(second, critical);
            AppendOne(third, critical);
            return true;
        }

        internal static GameplayEventReservation TryReserveAtomic(GameplayEventQueue firstQueue, int firstCount,
            GameplayEventQueue secondQueue, int secondCount, GameplayEventReservation reusable = null)
        {
            if (firstQueue == null || secondQueue == null) throw new ArgumentNullException();
            if (ReferenceEquals(firstQueue, secondQueue)) throw new ArgumentException("queues must differ");
            if (firstCount < 0 || secondCount < 0) throw new ArgumentOutOfRangeException();
            firstQueue.AssertOwnerThread();
            secondQueue.AssertOwnerThread();
            firstQueue.BeforeBatchPublish?.Invoke();
            secondQueue.BeforeBatchPublish?.Invoke();
            if (reusable != null)
            {
                reusable.PrepareReusableBuffers(firstCount, secondCount);
                if (!TryReserve(firstQueue, firstCount, secondQueue, secondCount)) return null;
                reusable.Begin(firstQueue, firstCount, secondQueue, secondCount);
                return reusable;
            }
            GameplayEvent[] firstBuffer = null;
            GameplayEvent[] secondBuffer = null;
            try
            {
                firstBuffer = firstQueue._bufferPool.Rent(Math.Max(1, firstCount));
                secondBuffer = secondQueue._bufferPool.Rent(Math.Max(1, secondCount));
            }
            catch
            {
                if (firstBuffer != null) firstQueue._bufferPool.Return(firstBuffer, true);
                if (secondBuffer != null) secondQueue._bufferPool.Return(secondBuffer, true);
                throw;
            }
            if (TryReserve(firstQueue, firstCount, secondQueue, secondCount))
                return new GameplayEventReservation(firstQueue, firstCount, firstBuffer,
                    secondQueue, secondCount, secondBuffer);
            firstQueue._bufferPool.Return(firstBuffer, true);
            secondQueue._bufferPool.Return(secondBuffer, true);
            return null;
        }

        private static bool TryReserve(GameplayEventQueue firstQueue, int firstCount,
            GameplayEventQueue secondQueue, int secondCount)
        {
            if (!firstQueue._buffer.CanAdd(firstCount + firstQueue._reservedCriticalSlots, true) ||
                !secondQueue._buffer.CanAdd(secondCount + secondQueue._reservedCriticalSlots, true)) return false;
            firstQueue._reservedCriticalSlots += firstCount;
            secondQueue._reservedCriticalSlots += secondCount;
            return true;
        }

        internal sealed class GameplayEventReservation : IDisposable
        {
            private GameplayEventQueue _firstQueue, _secondQueue;
            private GameplayEvent[] _first, _second;
            private int _firstLength, _secondLength;
            private int _firstCount, _secondCount;
            private int _state;
            private readonly bool _reusable;

            // A single owner keeps this reservation between death batches.
            internal GameplayEventReservation(int firstCapacity, int secondCapacity)
            {
                _first = new GameplayEvent[firstCapacity];
                _second = new GameplayEvent[secondCapacity];
                _reusable = true;
                _state = 2;
            }

            internal GameplayEventReservation(GameplayEventQueue firstQueue, int firstCount, GameplayEvent[] first,
                GameplayEventQueue secondQueue, int secondCount, GameplayEvent[] second)
            {
                _first = first;
                _second = second;
                Begin(firstQueue, firstCount, secondQueue, secondCount);
            }

            internal void PrepareReusableBuffers(int first, int second)
            {
                if (!_reusable || _state != 2) throw new InvalidOperationException("reservation is already active");
                if (_first.Length < first) Array.Resize(ref _first, Math.Max(first, _first.Length * 2));
                if (_second.Length < second) Array.Resize(ref _second, Math.Max(second, _second.Length * 2));
            }

            internal void Begin(GameplayEventQueue firstQueue, int firstCount, GameplayEventQueue secondQueue, int secondCount)
            {
                _firstQueue = firstQueue;
                _secondQueue = secondQueue;
                _firstLength = firstCount;
                _secondLength = secondCount;
                _firstCount = 0;
                _secondCount = 0;
                _state = 0;
            }
            [Conditional("DEBUG")]
            private void AssertOwnerThread()
            {
                _firstQueue.AssertOwnerThread();
                _secondQueue.AssertOwnerThread();
            }

            internal void StageFirst(GameplayEvent value)
            {
                AssertOwnerThread();
                if (_state != 0 || _firstCount >= _firstLength) throw new InvalidOperationException("first reservation exceeded");
                _first[_firstCount++] = value;
            }

            internal void StageSecond(GameplayEvent value)
            {
                AssertOwnerThread();
                if (_state != 0 || _secondCount >= _secondLength) throw new InvalidOperationException("second reservation exceeded");
                _second[_secondCount++] = value;
            }

            internal void Commit()
            {
                AssertOwnerThread();
                if (_state == 2) return;
                if (_firstCount != _firstLength || _secondCount != _secondLength) throw new InvalidOperationException("reservation was not fully staged");
                if (_state != 0) return;
                _state = 1;
                try { Complete(true); }
                finally { ReturnBuffers(); _state = 2; }
            }

            public void Dispose()
            {
                AssertOwnerThread();
                if (_state != 0) return;
                _state = 1;
                try { Complete(false); }
                finally { ReturnBuffers(); _state = 2; }
            }

            private void Release() { _firstQueue._reservedCriticalSlots -= _firstLength; _secondQueue._reservedCriticalSlots -= _secondLength; }
            private void ReturnBuffers()
            {
                if (_reusable)
                {
                    Array.Clear(_first, 0, _firstCount);
                    Array.Clear(_second, 0, _secondCount);
                    return;
                }
                _firstQueue._bufferPool.Return(_first, true);
                _secondQueue._bufferPool.Return(_second, true);
            }
            private void Complete(bool commit)
            {
                try
                {
                    if (commit)
                    {
                        _firstQueue.Append(_first, _firstLength, true);
                        _secondQueue.Append(_second, _secondLength, true);
                    }
                }
                finally { Release(); }
            }
        }

        private void Append(GameplayEvent[] values, int count, bool critical)
        {
            for (int i = 0; i < count; i++)
            {
                if (!_buffer.TryAdd(values[i], critical)) throw new InvalidOperationException("queue reservation violated");
                _publishedCount++;
                if (DigestEnabled) AddToDigest(values[i]);
            }
        }
        private void AppendOne(in GameplayEvent value, bool critical)
        {
            if (!_buffer.TryAdd(value, critical)) throw new InvalidOperationException("queue capacity check violated");
            _publishedCount++;
            if (DigestEnabled) AddToDigest(value);
        }
        // Admission was preflighted for the whole run, including outstanding
        // critical reservations. Between check and append no user code can run.
        internal void AppendPreflightedCritical(in GameplayEvent fact)
        {
            AssertOwnerThread();
            Debug.Assert(_beforeBatchPublish == null && _buffer.CanAdd(1 + _reservedCriticalSlots, true));
            _buffer.AppendPreflighted(in fact);
            _publishedCount++;
            if (_digestEnabled) AddToDigest(fact);
        }

        public bool TryPublish(GameplayEvent value, bool critical = false)
        {
            AssertOwnerThread();
            if (!_buffer.CanAdd(1 + _reservedCriticalSlots, critical)) { _buffer.RecordCapacityRejection(critical); return false; }
            if (!_buffer.TryAdd(value, critical)) return false;
            _publishedCount++;
            if (DigestEnabled) AddToDigest(value);
            return true;
        }
        public bool CanPublish(int count, bool critical = false) { AssertOwnerThread(); return _buffer.CanAdd(count + _reservedCriticalSlots, critical); }
        public GameplayEvent Get(int index) { AssertOwnerThread(); return _buffer.Get(index); }
        /// <summary>Owner-thread view; do not retain the reference across queue mutation.</summary>
        internal ref readonly GameplayEvent GetSerialRef(int index)
        {
            AssertOwnerThread();
            return ref _buffer.GetRef(index);
        }

        public void Sort(System.Comparison<GameplayEvent> comparison) { AssertOwnerThread(); _buffer.Sort(comparison); }
        public bool TryMerge(GameplayEventQueue source, System.Comparison<GameplayEvent> comparison, bool critical = false)
        {
            if (source == null) throw new System.ArgumentNullException(nameof(source));
            if (ReferenceEquals(this, source)) throw new ArgumentException("source must differ from destination", nameof(source));
            AssertOwnerThread();
            source.AssertOwnerThread();
            return Merge(source, comparison, critical);
        }

        private bool Merge(GameplayEventQueue source, System.Comparison<GameplayEvent> comparison, bool critical)
        {
            int sourceCount = source._buffer.Count;
            if (!_buffer.CanAdd(sourceCount + _reservedCriticalSlots, critical)) { _buffer.RecordCapacityRejection(critical); return false; }
            if (!_buffer.TryMerge(source._buffer, comparison, critical)) return false;
            _publishedCount += sourceCount;
            if (DigestEnabled) for (int i = 0; i < sourceCount; i++) AddToDigest(source._buffer.Get(i));
            return true;
        }
        public void Clear() { AssertOwnerThread(); _buffer.Clear(); }
        public void RemovePrefix(int count) { AssertOwnerThread(); _buffer.RemovePrefix(count); }
        public void RemoveAt(int index) { AssertOwnerThread(); _buffer.RemoveAt(index); }
        public void ResetDiagnostics() { AssertOwnerThread(); _buffer.ResetDiagnostics(); }

        private void AddToDigest(in GameplayEvent value)
        {
            // 只有 Mutation 进 sequence digest；Initial/Replay 不得被当成又一次变化。
            if (value.Cause != GameplayEventCause.Mutation) return;
            unchecked
            {
                _sequenceDigest = Mix(_sequenceDigest, (ulong)value.Type);
                _sequenceDigest = Mix(_sequenceDigest, (ulong)value.Sequence);
                _sequenceDigest = Mix(_sequenceDigest, (ulong)value.ParentSequence);
                _sequenceDigest = Mix(_sequenceDigest, (ulong)value.Source.Index);
                _sequenceDigest = Mix(_sequenceDigest, (ulong)value.Source.Generation);
                _sequenceDigest = Mix(_sequenceDigest, (ulong)value.Target.Index);
                _sequenceDigest = Mix(_sequenceDigest, (ulong)value.Target.Generation);
                _sequenceDigest = Mix(_sequenceDigest, (ulong)value.Effect.Index);
                _sequenceDigest = Mix(_sequenceDigest, (ulong)value.Effect.Generation);
                _sequenceDigest = Mix(_sequenceDigest, (ulong)value.EffectDefinition.Value);
                _sequenceDigest = Mix(_sequenceDigest, (ulong)value.ProvenanceId);
                _sequenceDigest = Mix(_sequenceDigest, (ulong)value.ProvenanceDepth);
                _sequenceDigest = Mix(_sequenceDigest, (ulong)value.Reason);
                _sequenceDigest = Mix(_sequenceDigest, (ulong)value.OwnerPlayerId);
                _sequenceDigest = Mix(_sequenceDigest, (ulong)value.Flags);
                _sequenceDigest = Mix(_sequenceDigest, (ulong)value.Tag.Value);
                _sequenceDigest = Mix(_sequenceDigest, (ulong)value.ProducerIndex);
            }
        }

        private static ulong Mix(ulong hash, ulong value)
        {
            unchecked { return (hash ^ value) * DigestPrime; }
        }
    }
}
