using System;
using System.Collections.Generic;

namespace BattleSystemECS.Core.GAS
{
    public enum AttributeDomain { Combat, Defense, Resource, Economy, Movement }
    public enum AttributeUnit { Scalar, Points, Percent, Tiles, Currency }

    public readonly struct AttributeDefinition
    {
        public readonly AttributeKey Key;
        public readonly string Name;
        public readonly AttributeDomain Domain;
        public readonly float DefaultValue, Minimum, Maximum;
        public readonly AttributeUnit Unit;
        public readonly bool AllowsModifiers;
        /// <summary>百分比因子下限，默认 0：两个 −60% 得到 0 而不是 −0.20。</summary>
        public readonly float PercentFloor;
        public AttributeDefinition(AttributeKey key, string name, AttributeDomain domain, float defaultValue,
            AttributeUnit unit = AttributeUnit.Scalar, float minimum = float.NegativeInfinity,
            float maximum = float.PositiveInfinity, bool allowsModifiers = true, float percentFloor = 0f)
        {
            if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("Attribute name is required", nameof(name));
            if (float.IsNaN(minimum) || float.IsNaN(maximum) || minimum > maximum)
                throw new ArgumentOutOfRangeException(nameof(minimum), "Attribute range is invalid");
            if (float.IsInfinity(defaultValue)) throw new ArgumentOutOfRangeException(nameof(defaultValue));
            if (float.IsNaN(defaultValue) || defaultValue < minimum || defaultValue > maximum) throw new ArgumentOutOfRangeException(nameof(defaultValue));
            if (float.IsNaN(percentFloor) || float.IsInfinity(percentFloor) || percentFloor < 0f)
                throw new ArgumentOutOfRangeException(nameof(percentFloor));
            Key = key; Name = name; Domain = domain; DefaultValue = defaultValue; Unit = unit;
            Minimum = minimum; Maximum = maximum; AllowsModifiers = allowsModifiers;
            PercentFloor = percentFloor;
        }
        public float Clamp(float value) => Math.Min(Maximum, Math.Max(Minimum, value));
    }

    /// <summary>Immutable registry for the attributes exposed by the compatibility projection.</summary>
    public sealed class AttributeSchema
    {
        private readonly IReadOnlyDictionary<AttributeKey, AttributeDefinition> _definitions;
        public AttributeSchema(IEnumerable<AttributeDefinition> definitions)
        {
            var map = new Dictionary<AttributeKey, AttributeDefinition>();
            foreach (var definition in definitions ?? throw new ArgumentNullException(nameof(definitions)))
                if (!map.TryAdd(definition.Key, definition)) throw new ArgumentException("Duplicate attribute key", nameof(definitions));
            _definitions = new System.Collections.ObjectModel.ReadOnlyDictionary<AttributeKey, AttributeDefinition>(map);
        }
        public IReadOnlyDictionary<AttributeKey, AttributeDefinition> Definitions => _definitions;
        public AttributeDefinition Get(AttributeKey key) => _definitions.TryGetValue(key, out var value) ? value : throw new KeyNotFoundException(key.ToString());
        public bool TryGet(AttributeKey key, out AttributeDefinition definition) => _definitions.TryGetValue(key, out definition);
        public static AttributeSchema Default { get; } = new AttributeSchema(new[] {
            new AttributeDefinition(new AttributeKey(0), "AttackDamage", AttributeDomain.Combat, 0f, AttributeUnit.Points, 0f),
            new AttributeDefinition(new AttributeKey(1), "AttackRange", AttributeDomain.Movement, 0f, AttributeUnit.Tiles, 0f),
            new AttributeDefinition(new AttributeKey(2), "MaxHealth", AttributeDomain.Resource, 0f, AttributeUnit.Points, 0f, float.PositiveInfinity, false),
            new AttributeDefinition(new AttributeKey(3), "CurrentHealth", AttributeDomain.Resource, 0f, AttributeUnit.Points, 0f, float.PositiveInfinity, false),
            new AttributeDefinition(new AttributeKey(4), "Gold", AttributeDomain.Economy, 0f, AttributeUnit.Currency, 0f, float.PositiveInfinity, false),
            new AttributeDefinition(new AttributeKey(5), "CritRate", AttributeDomain.Combat, 0f, AttributeUnit.Percent, 0f, 1f),
            new AttributeDefinition(new AttributeKey(6), "BuffStrength", AttributeDomain.Combat, 0f, AttributeUnit.Percent, 0f),
            new AttributeDefinition(new AttributeKey(7), "Mana", AttributeDomain.Resource, 0f, AttributeUnit.Points, 0f, float.PositiveInfinity, false),
            new AttributeDefinition(new AttributeKey(8), "DamageOutputMultiplier", AttributeDomain.Combat, 1f, AttributeUnit.Scalar, 0f),
            new AttributeDefinition(new AttributeKey(9), "Shield", AttributeDomain.Resource, 0f, AttributeUnit.Points, 0f, float.PositiveInfinity, false)
            ,new AttributeDefinition(new AttributeKey(10), "Armor", AttributeDomain.Defense, 0f, AttributeUnit.Percent, 0f, 1f)
        });
    }

    public readonly struct AttributeModifierHandle : IEquatable<AttributeModifierHandle>
    {
        internal readonly long Id; internal AttributeModifierHandle(long id) { Id = id; }
        public bool IsValid => Id > 0;
        public bool Equals(AttributeModifierHandle other) => Id == other.Id;
        public override bool Equals(object obj) => obj is AttributeModifierHandle other && Equals(other);
        public override int GetHashCode() => Id.GetHashCode();
    }

    /// <summary>唯一属性解释器：每次 dirty 聚合都从 base 重算，避免浮点逆运算误差。</summary>
    public sealed class AttributeAggregator
    {
        private sealed class Modifier { public AttributeModifierHandle Handle; public AttributeKey Key; public AttributeModifierOp Op; public float Magnitude; public int Priority; public float Captured; public SnapshotPolicy Snapshot; public long Sequence; }
        private readonly AttributeSchema _schema;
        private readonly Dictionary<(int, AttributeKey), float> _base = new Dictionary<(int, AttributeKey), float>();
        private readonly Dictionary<(int, AttributeKey), float> _computed = new Dictionary<(int, AttributeKey), float>();
        private readonly Dictionary<(int, AttributeKey), List<Modifier>> _modifiers = new Dictionary<(int, AttributeKey), List<Modifier>>();
        private readonly HashSet<(int, AttributeKey)> _dirty = new HashSet<(int, AttributeKey)>();
        private readonly List<(int, AttributeKey)> _pending = new List<(int, AttributeKey)>();
        // Union of live base, computed, dirty and modifier slots, indexed by entity.
        // Common entity/key pairs need one bit, with exact sparse keys for everything else.
        private ulong[] _ownedKeys = Array.Empty<ulong>();
        private readonly Dictionary<int, HashSet<AttributeKey>> _sparseOwnedKeys = new Dictionary<int, HashSet<AttributeKey>>();
        private long _nextId, _sequence;
        // 热路径镜像：schema 定义按 key 数组缓存；_base 的稠密镜像（entity × key，值 + 存在位），
        // 每帧对全部实体的 SetBase 在值未变时免字典查询直接返回。_base 仍是唯一事实源，
        // 镜像只在 SetBase / ClearEntity（_base 仅有的两处写入）随之同步；超出范围的 key/entity 走原路径。
        private const int MaxMirroredKeys = 64;
        private const int MaxMirroredEntities = 1 << 20;
        private readonly AttributeDefinition[] _definitionByKey;
        private readonly bool[] _hasDefinition;
        private readonly int _keyStride;
        private float[] _mirrorBase = Array.Empty<float>();
        private bool[] _mirrorPresent = Array.Empty<bool>();
        public AttributeAggregator(AttributeSchema schema = null)
        {
            _schema = schema ?? AttributeSchema.Default;
            int stride = 0;
            foreach (var pair in _schema.Definitions)
                if ((uint)pair.Key.Value < MaxMirroredKeys && pair.Key.Value + 1 > stride) stride = pair.Key.Value + 1;
            _keyStride = stride;
            _definitionByKey = new AttributeDefinition[stride];
            _hasDefinition = new bool[stride];
            foreach (var pair in _schema.Definitions)
                if ((uint)pair.Key.Value < (uint)stride) { _definitionByKey[pair.Key.Value] = pair.Value; _hasDefinition[pair.Key.Value] = true; }
        }
        public int DirtyCount => _dirty.Count;
        public void SetBase(int entityId, AttributeKey key, float value)
        {
            int mirror = MirrorIndex(entityId, key);
            if (mirror >= 0)
            {
                var next = _definitionByKey[key.Value].Clamp(value);
                if (mirror < _mirrorPresent.Length && _mirrorPresent[mirror] && _mirrorBase[mirror].Equals(next)) return;
                var mirroredSlot = (entityId, key);
                _base[mirroredSlot] = next; MarkDirty(entityId, key);
                WriteMirror(mirror, next);
                return;
            }
            var d = _schema.Get(key); var slot = (entityId, key); var clamped = d.Clamp(value); if (_base.TryGetValue(slot, out var previous) && previous.Equals(clamped)) return; _base[slot] = clamped; MarkDirty(entityId, key);
        }
        private int MirrorIndex(int entityId, AttributeKey key)
        {
            if ((uint)key.Value >= (uint)_keyStride || !_hasDefinition[key.Value] || (uint)entityId >= MaxMirroredEntities) return -1;
            return entityId * _keyStride + key.Value;
        }
        private void WriteMirror(int index, float value)
        {
            if (index >= _mirrorPresent.Length)
            {
                int size = Math.Max(index + 1, Math.Max(256, _mirrorPresent.Length * 2));
                Array.Resize(ref _mirrorBase, size);
                Array.Resize(ref _mirrorPresent, size);
            }
            _mirrorBase[index] = value;
            _mirrorPresent[index] = true;
        }
        private void ClearMirror(int entityId)
        {
            if ((uint)entityId >= MaxMirroredEntities) return;
            int start = entityId * _keyStride;
            int end = Math.Min(start + _keyStride, _mirrorPresent.Length);
            for (int i = start; i < end; i++) _mirrorPresent[i] = false;
        }
        public AttributeModifierHandle AddModifier(int entityId, ModifierDefinition definition, float capturedMagnitude = float.NaN)
        {
            var d = _schema.Get(definition.Attribute); if (!d.AllowsModifiers) throw new InvalidOperationException("Attribute does not allow modifiers");
            // 未定义运算（含已退役的旧 Multiply=1）不得进账本。
            if (definition.Operation != AttributeModifierOp.Add && definition.Operation != AttributeModifierOp.Percent
                && definition.Operation != AttributeModifierOp.Override)
                throw new InvalidOperationException("Unsupported modifier operation " + (int)definition.Operation + "; use Add/Percent/Override");
            var id = new AttributeModifierHandle(++_nextId); var value = definition.Snapshot == SnapshotPolicy.CaptureOnApply && !float.IsNaN(capturedMagnitude) ? capturedMagnitude : definition.Magnitude;
            var m = new Modifier { Handle = id, Key = definition.Attribute, Op = definition.Operation, Magnitude = definition.Magnitude, Captured = value, Snapshot = definition.Snapshot, Priority = definition.Priority, Sequence = ++_sequence };
            var slot = (entityId, definition.Attribute); if (!_modifiers.TryGetValue(slot, out var list)) _modifiers[slot] = list = new List<Modifier>(); list.Add(m); MarkDirty(entityId, definition.Attribute); return id;
        }
        public bool RemoveModifier(int entityId, AttributeModifierHandle handle) { foreach (var pair in _modifiers) if (pair.Key.Item1 == entityId) { var index = pair.Value.FindIndex(m => m.Handle.Equals(handle)); if (index >= 0) { MarkDirty(entityId, pair.Key.Item2); pair.Value.RemoveAt(index); return true; } } return false; }
        public bool RefreshModifier(int entityId, AttributeModifierHandle handle, float magnitude) =>
            RefreshModifier(entityId, handle, magnitude, float.NaN);
        /// <summary>
        /// 原地改幅度。CaptureOnApply 也更新 Captured（叠层 Replace）；capturedMagnitude 为 NaN 时 Captured 跟 Magnitude。
        /// </summary>
        public bool RefreshModifier(int entityId, AttributeModifierHandle handle, float magnitude, float capturedMagnitude)
        {
            foreach (var pair in _modifiers)
            {
                if (pair.Key.Item1 != entityId) continue;
                var modifiers = pair.Value;
                for (int i = 0; i < modifiers.Count; i++)
                {
                    var modifier = modifiers[i];
                    if (!modifier.Handle.Equals(handle)) continue;
                    modifier.Magnitude = magnitude;
                    modifier.Captured = float.IsNaN(capturedMagnitude) ? magnitude : capturedMagnitude;
                    MarkDirty(entityId, pair.Key.Item2);
                    return true;
                }
            }
            return false;
        }
        public void MarkDirty(int entityId, AttributeKey key)
        {
            if (!_dirty.Add((entityId, key))) return;
            if ((uint)entityId < MaxMirroredEntities && (uint)key.Value < MaxMirroredKeys)
            {
                if (entityId >= _ownedKeys.Length)
                    Array.Resize(ref _ownedKeys, Math.Max(entityId + 1, Math.Max(32, _ownedKeys.Length * 2)));
                _ownedKeys[entityId] |= 1UL << key.Value;
                return;
            }

            if (!_sparseOwnedKeys.TryGetValue(entityId, out var keys))
                _sparseOwnedKeys.Add(entityId, keys = new HashSet<AttributeKey>());
            keys.Add(key);
        }
        /// <summary>基值是否等于 Clamp(value)（含存在性）；供 Debug 同步核对使用。</summary>
        internal bool BaseMatches(int entityId, AttributeKey key, float value)
            => _base.TryGetValue((entityId, key), out var current) && current.Equals(_schema.Get(key).Clamp(value));
        public void AggregateDirty() { _pending.Clear(); foreach (var slot in _dirty) _pending.Add(slot); _dirty.Clear(); for (int i = 0; i < _pending.Count; i++) Aggregate(_pending[i].Item1, _pending[i].Item2); }
        public void ClearEntity(int entityId)
        {
            if ((uint)entityId < (uint)_ownedKeys.Length)
            {
                ulong keys = _ownedKeys[entityId];
                for (int key = 0; keys != 0; key++, keys >>= 1)
                    if ((keys & 1UL) != 0) ClearSlot(entityId, new AttributeKey(key));
                _ownedKeys[entityId] = 0;
            }

            if (_sparseOwnedKeys.TryGetValue(entityId, out var sparse))
            {
                foreach (var key in sparse) ClearSlot(entityId, key);
                _sparseOwnedKeys.Remove(entityId);
            }
            ClearMirror(entityId);
        }

        private void ClearSlot(int entityId, AttributeKey key)
        {
            var slot = (entityId, key);
            _base.Remove(slot);
            _computed.Remove(slot);
            _dirty.Remove(slot);
            // Keep the list in its slot: the same entity ID may immediately be reused.
            if (_modifiers.TryGetValue(slot, out var modifiers)) modifiers.Clear();
        }
        public void ClearAllComputed() { _computed.Clear(); }
        public void MarkAllDirty()
        {
            foreach (var pair in _base) MarkDirty(pair.Key.Item1, pair.Key.Item2);
            foreach (var pair in _modifiers) MarkDirty(pair.Key.Item1, pair.Key.Item2);
        }
        public float GetComputed(int entityId, AttributeKey key, float fallback = 0f) { if (_dirty.Contains((entityId, key))) AggregateDirty(); return _computed.TryGetValue((entityId, key), out var value) ? value : fallback; }
        /// <summary>
        /// Lumio 公式：aggregated = (Base + ΣAdd) × max(PercentFloor, 1 + ΣPercent)；
        /// 有 winning Override 则覆盖（Add / Percent 全忽略），最后 Clamp。同 priority 时 Sequence 更大者胜。
        /// </summary>
        // Every Aggregate call consumes a previously indexed dirty slot.
        private void Aggregate(int entityId, AttributeKey key)
        {
            var slot = (entityId, key);
            var definition = _schema.Get(key);
            float baseValue = _base.TryGetValue(slot, out var b) ? b : definition.DefaultValue;
            float add = 0f;
            float percent = 0f;
            bool hasOverride = false;
            int overridePriority = int.MinValue;
            long overrideSequence = long.MinValue;
            float overrideValue = 0f;
            if (_modifiers.TryGetValue(slot, out var list))
            {
                for (int i = 0; i < list.Count; i++)
                {
                    var m = list[i];
                    float magnitude = m.Snapshot == SnapshotPolicy.CaptureOnApply ? m.Captured : m.Magnitude;
                    if (m.Op == AttributeModifierOp.Override)
                    {
                        if (m.Priority > overridePriority || (m.Priority == overridePriority && m.Sequence > overrideSequence))
                        {
                            hasOverride = true;
                            overridePriority = m.Priority;
                            overrideSequence = m.Sequence;
                            overrideValue = magnitude;
                        }
                    }
                    else if (m.Op == AttributeModifierOp.Add)
                        add += magnitude;
                    else if (m.Op == AttributeModifierOp.Percent)
                        percent += magnitude;
                    else
                        throw new InvalidOperationException("Unsupported modifier operation in Aggregate");
                }
            }
            float value = hasOverride
                ? overrideValue
                : (baseValue + add) * Math.Max(definition.PercentFloor, 1f + percent);
            _computed[slot] = definition.Clamp(value);
        }
    }

    /// <summary>
    /// Represents a named, modifiable attribute (e.g., MaxHealth, AttackDamage, Gold).
    /// BaseValue is the base value; CurrentValue includes all modifiers applied this frame.
    /// </summary>
    public struct GameplayAttribute
    {
        public float BaseValue;
        public float CurrentValue; // after modifiers applied

        public GameplayAttribute(float baseValue) { BaseValue = baseValue; CurrentValue = baseValue; }

        public void ApplyModifier(float modifier) { CurrentValue += modifier; }
        public void RemoveModifier(float modifier) { CurrentValue -= modifier; }
        public void ResetToBase() { CurrentValue = BaseValue; }
    }

    /// <summary>
    /// Attribute sets define which attributes an entity has.
    /// Multiple entities can share the same AttributeSetDefinition; data lives in per-entity GASComponent.
    /// </summary>
    public static class AttributeSetDefinitions
    {
        // Player attributes
        public const int ATTACK_DAMAGE = 0;
        public const int ATTACK_RANGE = 1;
        public const int MAX_HEALTH = 2;
        public const int CURRENT_HEALTH = 3;
        public const int GOLD = 4;
        public const int CRIT_RATE = 5;
        public const int BUFF_STRENGTH = 6;
        public const int PLAYER_ATTRIBUTE_COUNT = 7;

        // Enemy attributes
        public const int ENEMY_HEALTH = 0;
        public const int ENEMY_DAMAGE = 1;
        public const int ENEMY_GOLD_REWARD = 2;
        public const int ENEMY_ATTRIBUTE_COUNT = 3;

        public static string PlayerAttributeName(int index) => index switch {
            ATTACK_DAMAGE => "AttackDamage",
            ATTACK_RANGE => "AttackRange",
            MAX_HEALTH => "MaxHealth",
            CURRENT_HEALTH => "CurrentHealth",
            GOLD => "Gold",
            CRIT_RATE => "CritRate",
            BUFF_STRENGTH => "BuffStrength",
            _ => $"Unknown_{index}"
        };
    }
}
