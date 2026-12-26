using System;
using System.Collections.Generic;
using SandBox.Objects;
using SandBox.Objects.AnimationPoints;
using SandBox.Objects.Usables;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace BannerlordAnimationRender
{
    // Even an unpaired AnimationPoint enters PairTick and dereferences the
    // campaign conversation manager when used by an NPC. In a CustomGame the
    // point supplies authored data only. We never register a native UserAgent,
    // tick a campaign navigator or modify a scene script.
    internal sealed class GameDirectorAmbientActivity
    {
        private readonly Dictionary<StandingPoint, GameDirectorAmbientActivity> _occupied;
        private readonly GameDirectorActivityComponent _component;
        private readonly Agent _agent;
        private readonly StandingPoint _point;
        private readonly Vec3 _target;
        private readonly Vec2 _direction;
        private readonly ActionIndexCache _loop, _pair;
        private readonly IList<AnimationPoint> _partners;
        private readonly int _partnerCount;
        private readonly string _rightItem, _leftItem;
        private readonly HumanBone _rightBone, _leftBone;
        private bool _playing, _paired;
        private sbyte _rightIndex = -1, _leftIndex = -1;
        private float _approach, _remaining;

        internal static bool Supports(UsableMachine machine)
        {
            if (machine == null || machine.StandingPoints == null || machine.StandingPoints.Count == 0) return false;
            // Exclude passages, teleports, checkpoints and unknown scripted
            // machines before querying agent availability. Some need Campaign
            // even in IsDisabledForAgent, before OnUse is called.
            Type type = machine.GetType();
            return type == typeof(UsablePlace) || type == typeof(Chair) || type == typeof(MusicianGroup) ||
                type == typeof(SmithingMachine) || type == typeof(PatrolArea);
        }

        private static bool SupportedPoint(StandingPoint point)
        {
            if (point == null) return false;
            Type type = point.GetType();
            return type == typeof(AnimationPoint) || type == typeof(ChairUsePoint) || type == typeof(PlayMusicPoint) ||
                type == typeof(PatrolPoint) || type == typeof(DynamicObjectAnimationPoint);
        }

        internal static GameDirectorAmbientActivity TryStart(Mission mission, Agent agent, UsableMachine machine,
            Dictionary<StandingPoint, GameDirectorAmbientActivity> occupied)
        {
            if (GameNetwork.IsMultiplayer || mission == null || !ReferenceEquals(mission, Mission.Current) || mission.MissionEnded ||
                mission.GetMissionBehavior<GameDirectorScenarioLogic>()?.IsStandalone != true || agent == null ||
                !ReferenceEquals(agent.Mission, mission) || !agent.IsActive() || !agent.IsAIControlled || ReferenceEquals(agent, mission.MainAgent)) return null;
            var component = agent.GetComponent<GameDirectorActivityComponent>();
            if (component == null || !Supports(machine) || machine.IsDeactivated || machine.IsDisabledForAI) return null;
            foreach (StandingPoint point in machine.StandingPoints)
            {
                if (!SupportedPoint(point) || occupied.ContainsKey(point) || point.HasUser || point.HasAIMovingTo ||
                    point.IsDeactivated || point.IsDisabledForAgent(agent)) continue;
                WorldFrame frame = point.GetUserFrameForAgent(agent);
                Vec2 direction = frame.Rotation.f.AsVec2;
                if (!frame.IsValid || !direction.IsValid || direction.LengthSquared < .001f || frame.Origin.GetNavMesh() == UIntPtr.Zero) continue;
                Vec3 target = frame.Origin.GetGroundVec3();
                if (!target.IsValid || !mission.IsPositionInsideHardBoundaries(target.AsVec2)) continue;
                bool blocked = false;
                // Chairs can expose several animation alternatives on one seat.
                foreach (var active in occupied.Values)
                    if (active._target.DistanceSquared(target) < .16f) { blocked = true; break; }
                if (blocked) continue;
                direction.Normalize();
                var activity = new GameDirectorAmbientActivity(occupied, agent, component, point, target, direction);
                if (activity._loop.Index < 0) continue;
                agent.SetScriptedPositionAndDirection(ref frame.Origin, direction.RotationInRadians, false,
                    Agent.AIScriptedFrameFlags.NoAttack | Agent.AIScriptedFrameFlags.DoNotRun);
                occupied.Add(point, activity);
                return activity;
            }
            return null;
        }

        private GameDirectorAmbientActivity(Dictionary<StandingPoint, GameDirectorAmbientActivity> occupied, Agent agent,
            GameDirectorActivityComponent component, StandingPoint point, Vec3 target, Vec2 direction)
        {
            _occupied = occupied;
            _agent = agent;
            _component = component;
            _point = point;
            _target = target;
            _direction = direction;
            var animation = point as AnimationPoint;
            var dynamicPoint = point as DynamicObjectAnimationPoint;
            var patrol = point as PatrolPoint;
            _rightItem = animation?.RightHandItem ?? dynamicPoint?.RightHandItem ?? patrol?.RightHandItem;
            _leftItem = animation?.LeftHandItem ?? dynamicPoint?.LeftHandItem ?? patrol?.LeftHandItem;
            _rightBone = animation?.RightHandItemBone ?? dynamicPoint?.RightHandItemBone ?? patrol?.RightHandItemBone ?? HumanBone.ItemR;
            _leftBone = animation?.LeftHandItemBone ?? dynamicPoint?.LeftHandItemBone ?? patrol?.LeftHandItemBone ?? HumanBone.ItemL;
            string loop = animation?.LoopStartAction ?? dynamicPoint?.LoopStartAction ?? patrol?.LoopAction;
            _loop = CompatibleAction(agent, string.IsNullOrWhiteSpace(loop) ? "act_stand_1" : loop);
            _pair = CompatibleAction(agent, animation?.PairLoopStartAction);
            if (_pair.Index >= 0 && animation?.PairEntity != null)
            {
                _partners = animation.PairEntity.CollectScriptComponentsIncludingChildrenRecursive<AnimationPoint>();
                _partnerCount = Math.Max(1, animation.MinUserToStartInteraction);
            }
            float seconds = animation?.MaxWaitInSeconds ?? 120f;
            _remaining = GameDirectorScenarioPolicy.Finite(seconds) && seconds > 0 ? Math.Min(seconds, 320f) : 120f;
        }

        private static ActionIndexCache CompatibleAction(Agent agent, string name)
        {
            if (string.IsNullOrWhiteSpace(name) || !agent.ActionSet.IsValid) return ActionIndexCache.act_none;
            var code = ActionIndexCache.Create(name);
            return code.Index >= 0 && code.Index < MBAnimation.GetNumActionCodes() &&
                MBActionSet.CheckActionAnimationClipExists(agent.ActionSet, in code) ? code : ActionIndexCache.act_none;
        }

        private bool HasPartners()
        {
            if (_partners == null) return false;
            int count = 0;
            foreach (var partner in _partners)
            {
                GameDirectorAmbientActivity other;
                if (!ReferenceEquals(partner, _point) && _occupied.TryGetValue(partner, out other) && other._playing &&
                    ++count >= _partnerCount) return true;
            }
            return false;
        }

        internal bool Tick(float dt)
        {
            if (_point.IsDeactivated || _point.HasUser || _point.HasAIMovingTo) return false;
            if (!_playing)
            {
                _approach += dt;
                if (_approach >= 45) return false;
                if (_agent.Position.DistanceSquared(_target) > .09f || Vec2.DotProduct(_direction, _agent.GetMovementDirection()) < .97f ||
                    _agent.MovementVelocity.LengthSquared > .1f) return true;
            }
            bool paired = HasPartners();
            if (!_playing || _paired != paired || _agent.GetCurrentAction(0).Index < 0)
            {
                var code = paired ? _pair : _loop;
                if (!_agent.SetActionChannel(0, in code, true)) return false;
                _paired = paired;
                if (!_playing)
                {
                    _playing = true;
                    _rightIndex = ShowItem(_rightItem, _rightBone);
                    _leftIndex = ShowItem(_leftItem, _leftBone);
                }
            }
            _remaining -= dt;
            return _remaining > 0;
        }

        private sbyte ShowItem(string name, HumanBone bone)
        {
            if (string.IsNullOrWhiteSpace(name) || !GameEntity.PrefabExists(name) || _agent.AgentVisuals == null) return -1;
            sbyte index = _agent.AgentVisuals.GetRealBoneIndex(bone);
            if (index >= 0) _component.AgentNavigator.SetPrefabVisibility(index, name, true);
            return index;
        }

        internal void Release()
        {
            GameDirectorAmbientActivity current;
            if (!_occupied.TryGetValue(_point, out current) || !ReferenceEquals(current, this)) return;
            _occupied.Remove(_point);
            if (!_agent.IsActive()) return;
            try
            {
                try { if (_rightIndex >= 0) _component.AgentNavigator.SetPrefabVisibility(_rightIndex, _rightItem, false); }
                finally { if (_leftIndex >= 0) _component.AgentNavigator.SetPrefabVisibility(_leftIndex, _leftItem, false); }
            }
            finally
            {
                if (_agent.IsAIControlled)
                {
                    _agent.DisableScriptedMovement();
                    if (_playing) _agent.SetActionChannel(0, in ActionIndexCache.act_none, true);
                }
            }
        }
    }
}
