namespace CupkekGames.Combat
{
    /// <summary>Where a leap lands beside its target (<see cref="ICombatSpace.TryGetLanding"/>).</summary>
    public enum CombatLanding
    {
        /// <summary>The free place past the target, the way the leaper faces the field (behind its line); beside it when nothing behind is free.</summary>
        Behind,
        /// <summary>The free place beside the target nearest where the leaper stands.</summary>
        Beside,
    }
}
