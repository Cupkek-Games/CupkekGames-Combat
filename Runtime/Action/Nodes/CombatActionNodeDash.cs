using UnityEngine;
using CupkekGames.BehaviourTrees;
using CupkekGames.Graphs;
using System.Threading;
using PrimeTween;

namespace CupkekGames.Combat
{
    public class CombatActionNodeDash : CombatActionNodeWithTarget
    {
        [SerializeField] private Vector3[] _dashDistance;
        [SerializeField] private float _duration = 1f;
        [SerializeField] private Ease _ease = Ease.OutSine;
        [SerializeField] private CombatDashMode _mode = CombatDashMode.Push;
        [Tooltip("Turn the dash the way the field runs from the target's side (ICombatSpace.Forward), not the way it faces: a dash before the fight, while units still face the camera.")]
        [SerializeField] private bool _alongField;

        /// <summary>Turned the way the field runs (<see cref="ICombatSpace.Forward"/>), not the way the unit faces.</summary>
        public bool AlongField => _alongField;
        public CombatDashMode Mode => _mode;

        /// <summary>The dash at <paramref name="skillLevel"/>, in combat units, before it is turned (z is forward).</summary>
        public Vector3 DashAt(int skillLevel) => GetDashVector(skillLevel);

        protected override BTNodeRuntimeState OnUpdate(GraphFrame frame, float deltaTime)
        {
            var ctx = CombatActionContext.From(frame);
            if (ctx.IsCancelled) return BTNodeRuntimeState.Fail;

            CancellationToken cancellationToken = ctx.LinkedCancelToken;

            // The dash is in combat units, turned the way each target faces; its space moves it.
            Vector3 dash = GetDashVector(ctx.SkillLevel);

            ICombatSpace space = ctx.CombatManager.UnitManager.Space;
            foreach (CombatUnit target in GetTargetList(ctx.Caster, ctx.TargetList))
            {
                Quaternion turn = _alongField ? Quaternion.LookRotation(space.Forward(target)) : target.View.transform.rotation;
                Vector3 offset = turn * dash;
                target.View.CombatUnitAI.Mover.Dash(offset, _duration, _ease, _mode, cancellationToken);
            }

            return BTNodeRuntimeState.Success;
        }

        private Vector3 GetDashVector(int skillLevel)
        {
            return CombatArrayUtils.GetArrayElementOrLast(_dashDistance, skillLevel - 1);
        }

        protected override void OnReset()
        {
        }
    }
}