using PrimeTween;
using UnityEngine;
using CupkekGames.BehaviourTrees;
using CupkekGames.Graphs;

namespace CupkekGames.Combat
{
  /// <summary>
  /// The caster leaps over the field to land beside its target (the first of the run's
  /// targets): behind it or beside it, as <see cref="Landing"/> says, by the fight's space
  /// (<see cref="ICombatSpace.TryGetLanding"/>). The space has the caster on its new place at
  /// once; the node runs until the flight is over, on the caster's time. Fails when no place
  /// near the target is free.
  /// </summary>
  public class CombatActionNodeLeap : BTNodeAction
  {
    [SerializeField] private CombatLanding _landing = CombatLanding.Behind;
    [Tooltip("Seconds the flight takes, on the caster's time.")]
    [SerializeField, Min(0.05f)] private float _duration = 0.6f;
    [SerializeField] private Ease _ease = Ease.InOutSine;

    // Seconds of the flight still to run; negative before the leap.
    private float _left = -1f;

    /// <summary>Where it lands beside its target.</summary>
    public CombatLanding Landing => _landing;

    protected override BTNodeRuntimeState OnUpdate(GraphFrame frame, float deltaTime)
    {
      var ctx = CombatActionContext.From(frame);
      if (_left < 0f)
      {
        if (ctx.IsCancelled) return BTNodeRuntimeState.Fail;

        CombatUnit caster = ctx.Caster;
        CombatUnit target = null;
        if (ctx.TargetList != null)
        {
          foreach (CombatUnit unit in ctx.TargetList)
          {
            if (unit != null && unit != caster && unit.View != null && unit.IsAlive)
            {
              target = unit;
              break;
            }
          }
        }

        ICombatSpace space = ctx.CombatManager.UnitManager.Space;
        if (target == null || !space.TryGetLanding(caster, target, _landing, out Vector3 world)) return BTNodeRuntimeState.Fail;

        caster.View.CombatUnitAI.Mover.Leap(world, _duration, _ease, ctx.LinkedCancelToken);
        _left = _duration;
        return BTNodeRuntimeState.Running;
      }

      _left -= deltaTime;
      if (_left > 0f) return BTNodeRuntimeState.Running;

      _left = -1f;
      return BTNodeRuntimeState.Success;
    }

    protected override void OnReset()
    {
      _left = -1f;
    }
  }
}
