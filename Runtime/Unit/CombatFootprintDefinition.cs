using System;
using CupkekGames.Data;
using CupkekGames.Units;
using UnityEngine;

namespace CupkekGames.Combat
{
    /// <summary>
    /// A big unit (a boss): it stands on its place and the <see cref="Rings"/> rings of places
    /// around it, never moves, and is measured to its nearest place. Without it a unit is one
    /// place (<see cref="CombatUnit.FootprintRings"/> 0).
    /// </summary>
    [Serializable]
    public class CombatFootprintDefinition : IUnitFeatureDefinition
    {
        [Tooltip("Rings of places around its own it covers: 1 is its place and the six around it.")]
        [SerializeField, Min(0)] private int _rings = 1;

        public int Rings => _rings;

        public IFeature CloneFeature() => this; // authored data, no runtime state
    }
}
