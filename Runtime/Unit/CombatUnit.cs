using System;
using System.Collections.Generic;
using UnityEngine;
using Cysharp.Threading.Tasks;
using System.Threading;
using CupkekGames.TimeSystem;
using CupkekGames.RPGStats;
using CupkekGames.Units;
using CupkekGames.Character;

namespace CupkekGames.Combat
{
    public class CombatUnit
    {
        // ── Unit core (identity + features) ──
        private readonly Unit _unit = new();

        public Guid ID
        {
            get => Guid.TryParse(_unit.ID, out var g) ? g : Guid.Empty;
            set => _unit.ID = value.ToString();
        }

        public string Key { get => _unit.Key; set => _unit.Key = value; }

        public void AddFeature(IUnitFeature feature) => _unit.AddFeature(feature);
        /// <summary>Takes a feature off the unit; like <see cref="AddFeature"/>, it calls no lifecycle hooks. For transient fight-time features.</summary>
        public bool RemoveFeature(IUnitFeature feature) => _unit.Features.Remove(feature);
        public T GetFeature<T>() where T : class, IUnitFeature => _unit.GetFeature<T>();
        public bool HasFeature<T>() where T : class, IUnitFeature => _unit.HasFeature<T>();
        public IReadOnlyList<IUnitFeature> Features => _unit.Features;

        // ── Definition data ──
        private CombatUnitReference _dataReference;
        public CombatUnitReference DataReference => _dataReference;
        private UnitDefinitionSO _data;
        public UnitDefinitionSO Data => _data;

        /// <summary>Combat-specific definition data via GetDefinition.</summary>
        public CombatAttributesDefinition CombatData => _data?.GetDefinition<CombatAttributesDefinition>();

        /// <summary>Character/model definition data via GetDefinition.</summary>
        public CharacterDefinition CharacterData => _data?.GetDefinition<CharacterDefinition>();

        /// <summary>The rings of places a big unit covers around its own (<see cref="CombatFootprintDefinition"/>); 0 for one place.</summary>
        public int FootprintRings => _data?.GetDefinition<CombatFootprintDefinition>()?.Rings ?? 0;

        public int Level = 1;

        private int _skillRank;

        /// <summary>
        /// The rank this unit's skills are used at; 0 follows <see cref="Level"/>
        /// (enemies). A game can tie it to something other than the level (a
        /// hero's path).
        /// </summary>
        public int SkillRank
        {
            get => _skillRank;
            set => _skillRank = value >= 0 ? value : throw new ArgumentOutOfRangeException(nameof(value), value, "A skill rank is 0 (follow the level) or more.");
        }

        /// <summary>The rank the AI runs its actions at: <see cref="SkillRank"/>, or the level when it is 0.</summary>
        public int EffectiveSkillRank => _skillRank > 0 ? _skillRank : Level;

        /// <summary>The last hit that landed on this unit (<see cref="CombatUnitHealth.TakeDamage(in CombatHit)"/>); after a death, its killer.</summary>
        public CombatHit? LastHit { get; internal set; }

        // ── Sub-systems ──
        public CombatUnitHealth Health { get; private set; }
        public CombatUnitMana Mana { get; private set; }
        public CombatUnitBuffSystem Buffs { get; private set; }
        public CombatUnitStatusSystem StatusEffects { get; private set; }
        public IPowerLevelCalculator PowerLevel { get; set; }
        public CombatUnitShield Shield;

        // ── References ──
        protected ICombatSettings _combatSettings;
        public CombatAttributeRegistrySO Attributes => _combatSettings.Attributes;
        private IUnitSOProvider _unitSOProvider;

        // ── Events ──
        public event Action<CombatUnit> OnDeathEvent;

        // ── State ──
        public int TeamId => DataReference?.TeamId ?? -1;

        public bool IsAllyOf(CombatUnit other)
        {
            return TeamId >= 0 && TeamId == other.TeamId;
        }

        private CombatUnitView _view = null;
        public CombatUnitView View => _view;
        private CancellationTokenSource _deathToken;
        public CancellationTokenSource DeathToken => _deathToken;
        private CancellationTokenSource _interruptToken;
        public CancellationTokenSource InterruptToken => _interruptToken;

        public bool IsAlive => _deathToken != null && !_deathToken.IsCancellationRequested;

        // Time scale
        private TimeManager _timeManager;
        private TimeBundle _timeBundle;
        public TimeBundle TimeBundle => _timeBundle;

        // Dispose ran since the last Initialize: Release does not end the features twice.
        private bool _disposed;


        public CombatUnit(CombatUnitReference combatUnitReference, ICombatSettings combatSettings, IUnitSOProvider unitSOProvider, TimeManager timeManager, UnitDefinitionSO data = null)
        {
            _dataReference = combatUnitReference;
            _data = data;

            _unit.Key = combatUnitReference?.Key;

            _combatSettings = combatSettings;
            _unitSOProvider = unitSOProvider;
            _timeManager = timeManager;
            _timeBundle = new TimeBundle(_timeManager);
        }

        public virtual void Initialize()
        {
            Health = new CombatUnitHealth(this);
            Mana = new CombatUnitMana(this, _combatSettings);
            Buffs = new CombatUnitBuffSystem(this);
            StatusEffects = new CombatUnitStatusSystem(this, _combatSettings);
            PowerLevel = new CombatUnitPowerLevel(this, _combatSettings);

            Shield = new CombatUnitShield(this);
            _disposed = false;

            if (_dataReference != null && _data == null)
            {
                _data = _dataReference.GetUnitDefinition(_unitSOProvider);
            }

            Level = _dataReference.Level > 0 ? _dataReference.Level : 1;

            ResetHealthAndMana();

            _unit.Initialize();
        }

        public virtual void ResetHealthAndMana()
        {
            Health.Reset();
            Mana.Reset();
        }

        public virtual float GetAttributeValue(AttributeDefinitionSO attribute, int bonusLevel = 0)
        {
            if (attribute == null) return 0;

            CombatAttributesDefinition combatData = CombatData;
            if (combatData == null) return 0;

            float baseValueSettings = _combatSettings.GetBaseValue(attribute);
            float baseValueChar = combatData.BaseAttributes.GetValue(attribute);

            float tierMultiplier = combatData.Tier != null ? combatData.Tier.CombatAttributeScalingMultiplier : 1f;
            float levelMultiplier = combatData.LevelScaling.GetStatMultiplier(attribute, Level + bonusLevel, tierMultiplier);

            float total = baseValueSettings + (baseValueChar * levelMultiplier);

            foreach (CombatAttributeDataEffectRuntime effect in Buffs.All)
                total *= effect.Data.GetMultiplier(attribute);

            foreach (CombatUnitShieldNode shieldNode in Shield.Shields)
                total *= shieldNode.Buff.Data.GetMultiplier(attribute);

            foreach (CombatAttributeDataEffectRuntime effect in Buffs.All)
                total += effect.Data.GetAdditive(attribute);

            foreach (CombatUnitShieldNode shieldNode in Shield.Shields)
                total += shieldNode.Buff.Data.GetAdditive(attribute);

            foreach (var feature in _unit.Features)
                if (feature is IAttributeModifier modifier)
                    total = modifier.ModifyAttribute(this, attribute, total);

            return total;
        }

        /// <summary>
        /// The element this unit's attacks carry: its own, unless a feature
        /// (<see cref="IAttackElementModifier"/>) infuses another. The element
        /// it is hit in stays its own.
        /// </summary>
        public ElementTypeDefinitionSO GetAttackElement()
        {
            ElementTypeDefinitionSO element = CombatData?.Element;
            foreach (var feature in _unit.Features)
                if (feature is IAttackElementModifier modifier)
                    element = modifier.ModifyAttackElement(this, element);
            return element;
        }

        public CombatActionSO GetCombatAction(int actionType, ICombatManager manager, CombatUnit caster,
            CombatUnit primaryTarget, CombatActionSO previous = null)
        {
            return CombatData?.GetCombatAction(actionType, manager, caster, primaryTarget, previous);
        }

        public void RegisterView(CombatUnitView view)
        {
            _view = view;
            _view.RegisterCombatUnit(this);
        }

        // ── AI / View delegation ─────────────────────────────────────────

        public bool IsAIRunning => _view != null
            && _view.CombatUnitAI != null
            && _view.CombatUnitAI.IsRunning;

        /// <summary>
        /// Stops the unit's AI. <paramref name="interrupt"/> cuts the clip its action plays (a stun, a pause); the
        /// fight's end passes false, so the killing swing lands before the win pose.
        /// </summary>
        public void StopAI(bool dead, bool pauseAnimation, bool interrupt = true)
        {
            if (_view == null) return;
            var ai = _view.CombatUnitAI;
            if (ai != null && ai.IsSetup) ai.StopAI(dead, interrupt);
            if (pauseAnimation) _view.AnimationTimeController?.Pause();
        }

        /// <summary>
        /// Starts the unit's AI and animation; a stunned or held unit (<see cref="HoldAI"/>) stays still until its
        /// last stun or hold ends. Safe to call on a running unit.
        /// </summary>
        public void StartAI()
        {
            if (_view == null || IsStunned || _aiHolds > 0) return;
            var ai = _view.CombatUnitAI;
            if (ai != null && ai.IsSetup) ai.StartAI();
            _view.AnimationTimeController?.Resume();
        }

        // ── Controls (counted: overlapping stuns, silences, roots and holds hold until the last ends) ──

        private int _stuns;
        private int _silences;
        private int _roots;
        private int _aiHolds;

        /// <summary>The unit never acts while held: its AI stops (no interrupt, no pause: it idles, takes hits and
        /// flinches) and starts again when the last hold is let go, unless a stun holds it still.</summary>
        public IDisposable HoldAI()
        {
            if (_aiHolds++ == 0) StopAI(false, false, interrupt: false);
            return new AIHold(this);
        }

        private void ReleaseAI()
        {
            if (_aiHolds == 0) throw new InvalidOperationException($"[CombatUnit] '{Key}' lets go of an AI hold it does not have.");
            if (--_aiHolds == 0 && IsAlive) StartAI();
        }

        private sealed class AIHold : IDisposable
        {
            private CombatUnit _unit;
            public AIHold(CombatUnit unit) => _unit = unit;
            public void Dispose() { CombatUnit unit = _unit; _unit = null; unit?.ReleaseAI(); }
        }

        public bool IsStunned => _stuns > 0;
        public bool IsSilenced => _silences > 0;
        public bool IsRooted => _roots > 0;

        /// <summary>One more stun: the first stops the unit (its AI and its animation).</summary>
        public void Stun()
        {
            if (_stuns++ == 0) StopAI(false, true);
        }

        /// <summary>One stun ends: the last starts the unit again.</summary>
        public void Unstun()
        {
            if (_stuns == 0) throw new InvalidOperationException($"[CombatUnit] '{Key}' ends a stun it does not have.");
            if (--_stuns == 0) StartAI();
        }

        /// <summary>One more silence: the first makes the unit use only its normal action (<see cref="CombatUnitAI.SetSilenced"/>).</summary>
        public void Silence()
        {
            if (_silences++ == 0) _view?.CombatUnitAI?.SetSilenced(true);
        }

        /// <summary>One silence ends: the last lets the unit cast again.</summary>
        public void Unsilence()
        {
            if (_silences == 0) throw new InvalidOperationException($"[CombatUnit] '{Key}' ends a silence it does not have.");
            if (--_silences == 0) _view?.CombatUnitAI?.SetSilenced(false);
        }

        /// <summary>One more root: the first holds the unit where it stands.</summary>
        public void Root()
        {
            if (_roots++ == 0) _view?.CombatUnitAI?.Mover?.SetRooted(true);
        }

        /// <summary>One root ends: the last lets the unit move again.</summary>
        public void Unroot()
        {
            if (_roots == 0) throw new InvalidOperationException($"[CombatUnit] '{Key}' ends a root it does not have.");
            if (--_roots == 0) _view?.CombatUnitAI?.Mover?.SetRooted(false);
        }

        /// <summary>The controls this unit shrugs off now (<see cref="IControlImmunity"/>).</summary>
        public CombatControl ImmuneControls
        {
            get
            {
                CombatControl immune = CombatControl.None;
                foreach (var feature in _unit.Features)
                    if (feature is IControlImmunity immunity)
                        immune |= immunity.GetImmuneControls(this);
                return immune;
            }
        }

        /// <summary>Whether <paramref name="status"/> is kept off this unit: a feature refuses it (<see cref="IStatusImmunity"/>), or it carries a control the unit shrugs off.</summary>
        public bool IsImmuneTo(StatusEffectSO status)
        {
            if (status == null) throw new ArgumentNullException(nameof(status));
            if ((status.Controls & ImmuneControls) != CombatControl.None) return true;
            foreach (var feature in _unit.Features)
                if (feature is IStatusImmunity immunity && immunity.IsImmune(this, status))
                    return true;
            return false;
        }

        // ── Chances ──

        /// <summary>
        /// Rolls <paramref name="chance"/> (0–1) on the fight's <paramref name="random"/>:
        /// twice, keeping the better, while a feature makes the unit lucky
        /// (<see cref="IChanceRollModifier"/>). Every roll draws, whatever the chance.
        /// </summary>
        public bool RollChance(float chance, CombatRandom random)
        {
            if (random == null) throw new ArgumentNullException(nameof(random));
            bool hit = random.Value() < chance;
            if (!IsLucky) return hit;
            bool second = random.Value() < chance;
            return hit || second;
        }

        /// <summary>Every chance this unit rolls rolls twice (<see cref="IChanceRollModifier"/>).</summary>
        public bool IsLucky
        {
            get
            {
                foreach (var feature in _unit.Features)
                    if (feature is IChanceRollModifier lucky && lucky.RollsTwice(this))
                        return true;
                return false;
            }
        }

        /// <summary>
        /// How this unit's hit on <paramref name="target"/> crits: <paramref name="policy"/> when
        /// the call names one, else its features' (<see cref="ICritModifier"/>: Never beats
        /// Always), else a roll.
        /// </summary>
        public CombatCritPolicy GetCritPolicy(CombatUnit target, CombatSource source, CombatCritPolicy policy = CombatCritPolicy.Roll)
        {
            if (policy != CombatCritPolicy.Roll) return policy;

            CombatCritPolicy result = CombatCritPolicy.Roll;
            foreach (var feature in _unit.Features)
            {
                if (feature is not ICritModifier modifier) continue;
                CombatCritPolicy asked = modifier.GetCritPolicy(this, target, source);
                if (asked == CombatCritPolicy.Never) return CombatCritPolicy.Never;
                if (asked == CombatCritPolicy.Always) result = CombatCritPolicy.Always;
            }

            return result;
        }

        /// <summary>Whether this unit's hit on <paramref name="target"/> is a critical hit: rolled on its critical chance unless a policy decides it.</summary>
        public bool TryCritical(CombatUnit target, CombatSource source, CombatRandom random, CombatCritPolicy policy = CombatCritPolicy.Roll)
        {
            switch (GetCritPolicy(target, source, policy))
            {
                case CombatCritPolicy.Always: return true;
                case CombatCritPolicy.Never: return false;
            }

            if (Attributes.CritChance == null) return false;
            return RollChance(GetAttributeValue(Attributes.CritChance), random);
        }

        /// <summary><paramref name="damage"/> as a critical hit: times the critical damage attribute, unchanged without one.</summary>
        public float ApplyCritical(float damage)
        {
            if (Attributes.CritDmg == null) return damage;
            return damage * GetAttributeValue(Attributes.CritDmg);
        }

        // ── Mana and the ultimate ──

        /// <summary>What this unit's mana gains are multiplied by (<see cref="IManaGainModifier"/>); 1 without one.</summary>
        public float ManaGainMultiplier
        {
            get
            {
                float multiplier = 1f;
                foreach (var feature in _unit.Features)
                    if (feature is IManaGainModifier modifier)
                        multiplier *= modifier.GetManaGainMultiplier(this);
                return Mathf.Max(0f, multiplier);
            }
        }

        /// <summary>Whether a full bar may select the ultimate: no feature holds it back (<see cref="IUltimateGate"/>). A silence is apart.</summary>
        public bool CanCastUltimate
        {
            get
            {
                foreach (var feature in _unit.Features)
                    if (feature is IUltimateGate gate && !gate.CanCastUltimate(this))
                        return false;
                return true;
            }
        }

        public void AddThreat(CombatUnit source, int threatAmount) => _view?.CombatUnitAI?.CombatUnitThreatTable.AddThreat(source, threatAmount);

        public void UnregisterView()
        {
            if (_view != null)
            {
                _view.UnRegisterCombatUnit();
                _view = null;
            }
        }

        private async UniTaskVoid DisableView(CombatUnitView view, float delay)
        {
            if (view != null)
            {
                try { await _timeManager.Global.DelayAsync(delay, view.destroyCancellationToken); }
                catch (OperationCanceledException) { }
                finally
                {
                    if (view != null && view.gameObject != null)
                        view.gameObject.SetActive(false);
                }
            }
        }

        /// <summary>Clean up features and sub-systems. Call when unit is no longer needed (combat end, scene unload).</summary>
        public void Dispose()
        {
            _disposed = true;
            _unit.Dispose();
            Buffs?.DisposeAll();
            KillAI();
        }

        /// <summary>
        /// End of life, for the unit's owner: disposes it if that has not happened yet, then its
        /// clock leaves the TimeManager. A death only disposes, so the falling view and its
        /// effects keep their clock while they fade.
        /// </summary>
        public void Release()
        {
            if (!_disposed) Dispose();
            _timeBundle.Dispose();
        }

        public void OnDeath()
        {
            DisableView(_view, 0.7f).Forget();
            Dispose();
            OnDeathEvent?.Invoke(this);
        }

        // ── Forced target (a taunt) ──────────────────────────────────────

        private CombatUnit _forcedBy;
        private CountdownTimeContext _forcedFor;

        /// <summary>
        /// The unit this one must go after while a taunt lasts (<see cref="ForceTarget"/>); null
        /// when none holds or its taunter fell. Every targeting answers it first.
        /// </summary>
        public CombatUnit ForcedTarget => _forcedBy != null && _forcedBy.IsAlive ? _forcedBy : null;

        /// <summary>
        /// For <paramref name="seconds"/> of this unit's own time it goes after
        /// <paramref name="by"/>, whoever is nearer; a newer taunt replaces the last. It ends with
        /// the unit, or early when the taunter falls.
        /// </summary>
        public void ForceTarget(CombatUnit by, float seconds)
        {
            if (by == null) throw new ArgumentNullException(nameof(by));
            if (seconds <= 0f || !IsAlive) return;

            ClearForcedTarget();
            _forcedBy = by;
            var countdown = new CountdownTimeContext(_timeBundle.TimeContext, seconds, 0, StatusEffect.INTERVAL_VISUAL, _deathToken.Token);
            _forcedFor = countdown;
            countdown.OnComplete += () =>
            {
                if (_forcedFor != countdown) return;
                ClearForcedTarget();
            };
            countdown.Start();
        }

        private void ClearForcedTarget()
        {
            CountdownTimeContext countdown = _forcedFor;
            _forcedFor = null;
            _forcedBy = null;
            countdown?.Dispose();
        }

        public void SetupAI()
        {
            KillAI();
            _interruptToken = new();
            _deathToken = new();
        }

        public void InterruptAI()
        {
            _interruptToken?.Cancel();
            _interruptToken?.Dispose();
            _interruptToken = new();
        }

        /// <summary>
        /// Ends the unit's fight life: its statuses end quietly, its shields go (the owner is
        /// gone) and its controls clear, then its tokens go. A status
        /// left running would end on the cancelled token and act on a unit that is gone (a
        /// stun's end restarted the AI of a hero whose fight was over).
        /// </summary>
        public void KillAI()
        {
            StatusEffects?.DisposeAll();
            Shield?.Clear(CombatShieldEndReason.OwnerGone);
            ClearForcedTarget();
            _stuns = 0;
            _silences = 0;
            _roots = 0;
            _aiHolds = 0;
            // The interrupt token is disposed, not cancelled: a clip the unit's last action plays goes on (the
            // killing swing under the win, the fall's own clip over an attack).
            _interruptToken?.Dispose();
            _interruptToken = null;
            _deathToken?.Cancel();
            _deathToken?.Dispose();
            _deathToken = null;
            _timeBundle.Clear();
        }

        public void DestroyAllThenReleaseView()
        {
            if (_view != null)
            {
                CharacterData?.Model?.DestroyAllThenRelease();
                _view = null;
            }
        }

        public float GetActionCooldownSeconds()
        {
            float speed = GetAttributeValue(Attributes.SPEED);
            return GetActionCooldownSeconds(_combatSettings, speed);
        }

        public static float GetActionCooldownSeconds(ICombatRules combatRules, float speed)
        {
            return combatRules.AttackSpeedBase / speed;
        }

        public AttributeSet GetAttributeSet(int bonusLevel)
        {
            var result = new AttributeSet();
            foreach (AttributeDefinitionSO attr in Attributes.All)
                result.SetValue(attr, GetAttributeValue(attr, bonusLevel));
            return result;
        }
    }
}
