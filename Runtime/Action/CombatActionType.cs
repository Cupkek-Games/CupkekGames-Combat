namespace CupkekGames.Combat
{
  public static class CombatActionType
  {
    public const int Skip = 0;
    public const int Normal = 1;
    public const int Ultimate = 2;
    /// <summary>
    /// Cast once before the fight starts, by the game's opening (every unit's, in
    /// <see cref="CombatActionSO.Order"/>), through <see cref="CombatUnitAI.RunOnceAsync"/>;
    /// never picked by the AI's loop.
    /// </summary>
    public const int Preparation = 3;
  }
}