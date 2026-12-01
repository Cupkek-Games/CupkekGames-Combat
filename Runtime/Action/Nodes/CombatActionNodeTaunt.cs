using UnityEngine;
using CupkekGames.BehaviourTrees;
using CupkekGames.Graphs;

namespace CupkekGames.Combat
{
  /// <summary>
  /// Draws the targets onto the caster: threat on their tables, and for
  /// <see cref="_seconds"/> the caster as their forced target (<see cref="CombatUnit.ForceTarget"/>),
  /// which every targeting honours before its own rule.
  /// </summary>
  public class CombatActionNodeTaunt : CombatActionNodeWithTarget
  {
    [SerializeField] private int[] _threat;
    [Tooltip("Seconds the targets must go after the caster, on their own time; 0 adds threat only.")]
    [SerializeField, Min(0f)] private float _seconds;

    protected override BTNodeRuntimeState OnUpdate(GraphFrame frame, float deltaTime)
    {
      var ctx = CombatActionContext.From(frame);

      int threat = GetThreat(ctx.SkillLevel);

      foreach (CombatUnit target in GetTargetList(ctx.Caster, ctx.TargetList))
      {
        // Add threat to target for caster
        target.AddThreat(ctx.Caster, threat);
        if (_seconds > 0f) target.ForceTarget(ctx.Caster, _seconds);
      }

      return BTNodeRuntimeState.Success;
    }
    private int GetThreat(int skillLevel)
    {
      return CombatArrayUtils.GetArrayElementOrLast(_threat, skillLevel - 1);
    }

    protected override void OnReset()
    {

    }
  }
}