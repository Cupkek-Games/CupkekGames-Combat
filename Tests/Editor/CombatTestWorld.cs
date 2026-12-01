using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Threading;
using UnityEditor;
using UnityEngine;
using CupkekGames.Cameras;
using CupkekGames.RPGStats;
using CupkekGames.TextPopup;
using CupkekGames.TimeSystem;
using CupkekGames.Units;

namespace CupkekGames.Combat.Tests
{
    /// <summary>
    /// A scene-free combat world for the package's tests: a clock, an attribute
    /// registry (HP, MP, ATK, the crit pair, evasion and the damage shares), an
    /// element table and settings, and units built
    /// from in-memory definitions. Assets the runtime keeps private are authored
    /// through <see cref="SerializedObject"/>, as the inspector would.
    /// </summary>
    internal sealed class CombatTestWorld
    {
        public const int MaxMP = 100;

        public readonly FakeCombatSettings Settings = new();
        public AttributeDefinitionSO HP { get; }
        public AttributeDefinitionSO MP { get; }
        public AttributeDefinitionSO ATK { get; }
        public AttributeDefinitionSO CritChance { get; }
        public AttributeDefinitionSO CritDmg { get; }
        public AttributeDefinitionSO Evasion { get; }
        public AttributeDefinitionSO DamageDealt { get; }
        public AttributeDefinitionSO DamageTaken { get; }

        private readonly TimeManager _time;
        private readonly List<Object> _owned = new();

        public CombatTestWorld()
        {
            GameObject clock = new GameObject("CombatTestWorld.Time");
            _owned.Add(clock);
            _time = clock.AddComponent<TimeManager>();

            HP = Own(Attribute("HP"));
            MP = Own(Attribute("MP"));
            ATK = Own(Attribute("ATK"));
            CritChance = Own(Attribute("CritChance"));
            CritDmg = Own(Attribute("CritDmg"));
            Evasion = Own(Attribute("Evasion"));
            DamageDealt = Own(Attribute("DamageDealt"));
            DamageTaken = Own(Attribute("DamageTaken"));

            CombatAttributeRegistrySO registry = Own(ScriptableObject.CreateInstance<CombatAttributeRegistrySO>());
            SerializedObject so = new SerializedObject(registry);
            SerializedProperty attributes = so.FindProperty("_attributes");
            SerializedProperty roles = so.FindProperty("_roles");
            (string role, AttributeDefinitionSO attribute)[] slots =
            {
                (CombatRoles.HP, HP), (CombatRoles.MP, MP), (CombatRoles.ATK, ATK),
                (CombatRoles.CritChance, CritChance), (CombatRoles.CritDmg, CritDmg), (CombatRoles.Evasion, Evasion),
                (CombatRoles.DamageDealt, DamageDealt), (CombatRoles.DamageTaken, DamageTaken),
            };
            attributes.arraySize = slots.Length;
            roles.arraySize = slots.Length;
            for (int i = 0; i < slots.Length; i++)
            {
                attributes.GetArrayElementAtIndex(i).objectReferenceValue = slots[i].attribute;
                SerializedProperty entry = roles.GetArrayElementAtIndex(i);
                entry.FindPropertyRelative("Role").stringValue = slots[i].role;
                entry.FindPropertyRelative("Attribute").objectReferenceValue = slots[i].attribute;
            }
            so.ApplyModifiedPropertiesWithoutUndo();

            Settings.Attributes = registry;
            Settings.ElementRelationshipTable = Own(ScriptableObject.CreateInstance<ElementRelationshipTableSO>());
        }

        public T Own<T>(T asset) where T : Object
        {
            _owned.Add(asset);
            return asset;
        }

        public ElementTypeDefinitionSO Element(string name)
        {
            ElementTypeDefinitionSO element = Own(ScriptableObject.CreateInstance<ElementTypeDefinitionSO>());
            element.name = name;
            return element;
        }

        /// <summary>Attacks in <paramref name="attacker"/> deal <paramref name="multiplier"/> against <paramref name="defender"/>.</summary>
        public void Relate(ElementTypeDefinitionSO attacker, ElementTypeDefinitionSO defender, float multiplier)
        {
            SerializedObject so = new SerializedObject(Settings.ElementRelationshipTable);
            SerializedProperty relationships = so.FindProperty("_relationships");
            int index = relationships.arraySize;
            relationships.arraySize = index + 1;
            SerializedProperty entry = relationships.GetArrayElementAtIndex(index);
            entry.FindPropertyRelative("Attacker").objectReferenceValue = attacker;
            entry.FindPropertyRelative("Defender").objectReferenceValue = defender;
            entry.FindPropertyRelative("DamageMultiplier").floatValue = multiplier;
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        /// <summary>An initialised unit of <paramref name="team"/> with its base health and attack, in its element.</summary>
        public CombatUnit Unit(string key, int team = 0, int level = 1, float hp = 100f, float atk = 20f,
            ElementTypeDefinitionSO element = null, params IUnitFeature[] features)
        {
            CombatAttributesDefinition combat = new CombatAttributesDefinition { Element = element };
            combat.BaseAttributes.SetValue(HP, hp);
            combat.BaseAttributes.SetValue(ATK, atk);

            UnitDefinitionSO definition = Own(ScriptableObject.CreateInstance<UnitDefinitionSO>());
            definition.name = key;
            definition.AddDefinition(combat);

            CombatUnit unit = new CombatUnit(new CombatUnitReference(team, key, level), Settings, null, _time, definition);
            foreach (IUnitFeature feature in features) unit.AddFeature(feature);
            unit.Initialize();
            return unit;
        }

        /// <summary>Sets <paramref name="unit"/>'s base <paramref name="attribute"/> (its definition is its own).</summary>
        public void Set(CombatUnit unit, AttributeDefinitionSO attribute, float value)
            => unit.CombatData.BaseAttributes.SetValue(attribute, value);

        /// <summary>A fight around <paramref name="field"/>: its event stream, popups recorded, seeded random numbers.</summary>
        public FakeCombatManager Manager(FakeUnitManager field = null, int seed = 1)
        {
            GameObject events = new GameObject("CombatTestWorld.Events");
            _owned.Add(events);
            return new FakeCombatManager(field ?? new FakeUnitManager(), events.AddComponent<EventDatabaseCombat>(), new CombatRandom(seed));
        }

        /// <summary>An effect that multiplies one attribute, authored as the inspector would.</summary>
        public AttributeEffect Multiply(AttributeDefinitionSO attribute, float multiplier)
        {
            EffectHost host = Own(ScriptableObject.CreateInstance<EffectHost>());
            SerializedObject so = new SerializedObject(host);
            SerializedProperty entries = so.FindProperty("Effect._entries");
            entries.arraySize = 1;
            SerializedProperty entry = entries.GetArrayElementAtIndex(0);
            entry.FindPropertyRelative("AttributeKey.Key").stringValue = attribute.name;
            entry.FindPropertyRelative("Multiplier").floatValue = multiplier;
            so.ApplyModifiedPropertiesWithoutUndo();
            return host.Effect;
        }

        public void Dispose()
        {
            foreach (Object owned in _owned)
            {
                if (owned != null) Object.DestroyImmediate(owned);
            }

            _owned.Clear();
        }

        private static AttributeDefinitionSO Attribute(string name)
        {
            AttributeDefinitionSO attribute = ScriptableObject.CreateInstance<AttributeDefinitionSO>();
            attribute.name = name;
            return attribute;
        }
    }

    /// <summary>Plain settings: no base values, full damage through defense, 100 mana.</summary>
    internal sealed class FakeCombatSettings : ICombatSettings
    {
        public CombatAttributeRegistrySO Attributes { get; set; }
        public ElementRelationshipTableSO ElementRelationshipTable { get; set; }
        public AttributeDisplayConfigSO AttributeDisplayConfig { get; set; }
        public CombatDescriptionStyleSO DescriptionStyle { get; set; }

        public int AttackSpeedBase => 1000;
        public bool AlternateTiedActions => false;
        public IReadOnlyList<IDamageModifier> DamageModifiers { get; } = new List<IDamageModifier>();
        public float GetDamageTakenMultiplier(float totalDefense) => 1f;
        public float GetBaseValue(AttributeDefinitionSO attribute) => 0f;

        public Color HitColor => Color.white;
        public Color HitColorEmission => Color.white;
        public int HitColorWeight => 0;
        public int HitColorDurationMS => 0;
        public float HitSquashAndStretchBumpAmount => 0f;
        public float CritCameraShakeIntensity => 0f;
        public float HoverOutlineWidth => 0f;
        public float HoverOutlineFadeInDuration => 0f;
        public float HoverOutlineFadeOutDuration => 0f;
        public int BossBarMinTier => int.MaxValue;
        public float WorldSpaceMinDistance => 0f;
        public float WorldSpaceMaxDistance => 0f;
        public float WorldSpaceMinScale => 1f;
        public float WorldSpaceMaxScale => 1f;
        public float HealthBarGapPerHealth => 0f;

        public int MaxRosterSize => 5;
        public int MaxMP => CombatTestWorld.MaxMP;
        public int DefaultActionTypeId => 0;
        public int FullManaActionTypeId => 1;
        public IReadOnlyList<ActionManaEffect> ActionManaEffects { get; } = new List<ActionManaEffect>();
        public int TakeDamageManaInterval => int.MaxValue;
        public float AIColliderRadius => 0.5f;
        public float AIColliderHeight => 2f;
        public Vector3 AIColliderCenter => Vector3.zero;
    }

    /// <summary>A fight's manager without a scene: no ultimate queue, no cameras, no crit feedback.</summary>
    internal sealed class FakeCombatManager : ICombatManager
    {
        public readonly FakePopupManager Popups = new();

        public FakeCombatManager(ICombatUnitManager field, EventDatabaseCombat events, CombatRandom random)
        {
            UnitManager = field;
            EventDatabase = events;
            Random = random;
        }

        public ICombatUnitManager UnitManager { get; }
        public IPopupManager PopupManager => Popups;
        public EventDatabaseCombat EventDatabase { get; }
        public CombatUltimateManager CombatUltimateManager => null;
        public CinemachineManager CinemachineManager => null;
        public CancellationTokenSource CancelToken => null;
        public CombatRandom Random { get; }
        public void PlayCriticalEffect(CombatUnit attacker, Transform target) { }
    }

    /// <summary>Records the kind of every popup shown.</summary>
    internal sealed class FakePopupManager : IPopupManager
    {
        public readonly List<string> Kinds = new();
        public void Show(string kind, Vector3 center, int value = 0, IPopupContext context = null) => Kinds.Add(kind);
        public void SetScaleMaxValue(float maxValue) { }
    }

    /// <summary>A field with the given allies and enemies; unit holds are real layers.</summary>
    internal sealed class FakeUnitManager : ICombatUnitManager
    {
        public readonly List<CombatUnit> Allies = new();
        public readonly List<CombatUnit> Enemies = new();

        public ReadOnlyCollection<CombatUnit> CombatUnitsAlly => Allies.AsReadOnly();
        public ReadOnlyCollection<CombatUnit> CombatUnitsEnemy => Enemies.AsReadOnly();
        public System.IDisposable HoldUnits(object owner, IEnumerable<CombatUnit> units, float scale) => new CombatUnitTimeHold(owner, units, scale);
        public void Summon(CombatUnitReference unit, CombatUnit summoner) { }
        public FakeSpace FakeSpace { get; } = new FakeSpace();
        public ICombatSpace Space => FakeSpace;
        public ICombatTargeting Targeting { get; }

        public FakeUnitManager()
        {
            Targeting = new CombatThreatTargeting(this, 1f, 10);
        }
    }

    /// <summary>
    /// A space that measures between the views in metres (one combat unit is one metre), covers
    /// nothing, and grants every push in full (recording the last).
    /// </summary>
    internal sealed class FakeSpace : ICombatSpace
    {
        public CombatUnit LastPushed { get; private set; }
        public int Pushes { get; private set; }
        public float Distance(CombatUnit a, CombatUnit b) => Vector3.Distance(a.View.transform.position, b.View.transform.position);
        public bool InRange(CombatUnit caster, CombatUnit target, float range) => Distance(caster, target) <= range;
        public int StepsToReach(CombatUnit caster, CombatUnit target, float range) => Mathf.Max(0, Mathf.CeilToInt(Distance(caster, target) - range));
        public void Collect(in CombatArea area, List<CombatUnit> results) => results.Clear();
        public void CollectAround(CombatUnit center, int rings, List<CombatUnit> results) => results.Clear();
        public void CollectLine(CombatUnit from, CombatUnit through, int length, List<CombatUnit> results) => results.Clear();

        public int Push(CombatUnit unit, CombatUnit from, int tiles, float duration)
        {
            LastPushed = unit;
            Pushes++;
            return tiles;
        }
        public CombatAreaMark ShowArea(in CombatArea area, Color color) => throw new System.NotSupportedException("The test world draws nothing.");
        public float ToWorld(float units) => units;
        public Vector3 Forward(CombatUnit unit) => Vector3.forward;
        public bool TryGetLanding(CombatUnit mover, CombatUnit target, CombatLanding landing, out Vector3 world)
        {
            world = default;
            return false;
        }
        public ICombatMover CreateMover(CombatUnitView view) => throw new System.NotSupportedException("The test world moves nothing.");
        public System.IDisposable Drive(TimeContext time, System.Action<float> step) => throw new System.NotSupportedException("The test world steps nothing.");
    }
}
