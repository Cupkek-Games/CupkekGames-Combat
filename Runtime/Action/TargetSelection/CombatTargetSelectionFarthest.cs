using System;
using System.Collections.Generic;
using UnityEngine;

namespace CupkekGames.Combat
{
  /// <summary>
  /// The one opponent farthest from the caster, whoever its own target is: a dive's mark.
  /// <see cref="CombatTargetSelection.Range"/> 0 looks over the whole field; above 0, only
  /// within it. Equally far ones go to the opponent the fight lists first, so the same field
  /// picks the same unit. Only with <see cref="CombatTargetSelection.Enemy"/> set.
  /// </summary>
  [Serializable]
  public class CombatTargetSelectionFarthest : CombatTargetSelection
  {
    public override bool CanSelectAnyone => Enemy;

    public override List<CombatUnit> GetTargets(ICombatUnitManager combatUnitManager, CombatUnit caster,
      CombatUnit primaryTarget, bool debug)
    {
      var result = new List<CombatUnit>();
      if (!Enemy || caster?.View == null) return result;

      ICombatSpace space = combatUnitManager.Space
        ?? throw new InvalidOperationException("[CombatTargetSelectionFarthest] the fight has no space (ICombatUnitManager.Space is null).");
      CombatUnit farthest = Pick(Opponents(combatUnitManager, caster), opponent =>
        Range > 0f && !space.InRange(caster, opponent, Range) ? float.NegativeInfinity : space.Distance(caster, opponent));
      if (farthest != null) result.Add(farthest);
      if (debug) Debug.Log("Farthest: " + (farthest != null ? farthest.DataReference.Key : "none"));
      return result;
    }

    /// <summary>The caster's standing opponents, in the order the fight lists them.</summary>
    public static IEnumerable<CombatUnit> Opponents(ICombatUnitManager units, CombatUnit caster)
    {
      foreach (CombatUnit unit in units.CombatUnitsAlly)
      {
        if (IsOpponent(caster, unit)) yield return unit;
      }

      foreach (CombatUnit unit in units.CombatUnitsEnemy)
      {
        if (IsOpponent(caster, unit)) yield return unit;
      }
    }

    /// <summary>
    /// The rule on its own, for a game that asks it of a field it only imagines (a preview):
    /// the opponent <paramref name="distance"/> puts farthest, the first listed of equals;
    /// null when none is at a finite distance.
    /// </summary>
    public static CombatUnit Pick(IEnumerable<CombatUnit> opponents, Func<CombatUnit, float> distance)
    {
      CombatUnit farthest = null;
      float best = float.NegativeInfinity;
      foreach (CombatUnit opponent in opponents)
      {
        float d = distance(opponent);
        if (float.IsNegativeInfinity(d) || float.IsPositiveInfinity(d) || float.IsNaN(d)) continue;
        if (farthest != null && d <= best) continue;
        farthest = opponent;
        best = d;
      }

      return farthest;
    }

    private static bool IsOpponent(CombatUnit caster, CombatUnit unit) =>
      unit != null && unit.View != null && unit.IsAlive && CanSelect(caster, unit, false, false, true);
  }
}
