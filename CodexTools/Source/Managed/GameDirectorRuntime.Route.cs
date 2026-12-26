using System;
using System.Linq;
using TaleWorlds.Core;
using TaleWorlds.Engine;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;

namespace BannerlordAnimationRender
{
    public sealed partial class GameDirectorRuntime
    {
        private sealed class Route
        {
            internal string Mode, PathName;
            internal Vec3[] Points;
            internal DirectorRouteStep[] Steps;
            internal EditorRouteClock Clock;
            internal Vec3 Start;
            internal int Step, AppliedStep = -1;
            internal float Elapsed, Speed;
            internal bool TargetIssued, OwnsAction;
            internal int PathVersion;
            internal float Length, NavPercent, NavTargetPercent;
            internal bool NavStarted;
            internal int NavTargetCount;
        }
        private Route PrepareRoute(GameDirectorCommand c, Vec3 start)
        {
            if (c.RouteMode != "nav" && c.RouteMode != "exact") throw new ArgumentException("路线模式需为导航或精确轨迹。 ");
            TaleWorlds.Engine.Path path = null;
            if (!string.IsNullOrEmpty(c.PathName)) { path = _mission.Scene.GetPathWithName(c.PathName); if (path == null || path.GetTotalLength() <= 0) throw new ArgumentException("当前场景路线无效。 "); }
            if (path == null && (c.Points == null || c.Points.Length == 0)) throw new ArgumentException("请选择场景 Path 或点击地面绘制路线。 ");
            DirectorRouteStep[] steps = c.Steps;
            if (steps == null) steps = new[] { new DirectorRouteStep { EndPercent = 100, Duration = Math.Min(c.Duration, 120), Animation = c.ActionId ?? "", Loop = c.Loop } };
            steps = EditorRoutePlan.Validate(steps);
            var route = new Route { Mode = c.RouteMode, PathName = path == null ? null : c.PathName,
                Points = c.Points == null ? null : c.Points.Select(ToVec3).ToArray(), Steps = steps,
                Start = start, Speed = c.Speed, PathVersion = path == null ? 0 : path.GetVersion(), Clock = new EditorRouteClock(steps) };
            if (path != null) route.Length = path.GetTotalLength();
            else { Vec3 previous = start; foreach (Vec3 point in route.Points) { route.Length += (point - previous).Length; previous = point; } }
            if (!GameDirectorCommand.Finite(route.Length)) throw new ArgumentException("路线长度超出支持范围。 ");
            if (route.Mode == "nav")
            {
                foreach (DirectorRouteStep step in steps)
                {
                    if (step.EndPercent == -1) continue;
                    Vec3 target = RoutePosition(route, step.EndPercent); var world = new WorldPosition(_mission.Scene, target);
                    if (world.GetNavMesh() == UIntPtr.Zero) throw new ArgumentException("路线终点不在可行走的导航网格上；请调整地面点或使用精确轨迹。 ");
                }
            }
            return route;
        }
        private void StartRoute(Actor actor, GameDirectorCommand command)
        {
            CancelGizmoDrag();
            if (!actor.Owned && ReferenceEquals(actor.Agent, _mission.MainAgent)) throw new InvalidOperationException("玩家本人可被镜头跟随；人物路线请选择 NPC 或新建人物。");
            Route route = PrepareRoute(command, actor.Agent.Position);
            foreach (DirectorRouteStep step in route.Steps) if (!string.IsNullOrEmpty(step.Animation) && step.Animation != "__pose__") RequireAction(actor, step.Animation);
            ReleaseActorPositionHold(actor); _editHistory.Clear();
            StopRoute(actor);
            if (string.IsNullOrEmpty(actor.ActionId)) CaptureBorrowedControl(actor);
            ScenarioLogic.SetAgentDirected(actor.Agent, true);
            actor.Route = route;
            try
            {
                ResumeControl();
                actor.Agent.Controller = route.Mode == "nav" ? AgentControllerType.AI : AgentControllerType.None;
                actor.Agent.SetMaximumSpeedLimit(route.Speed, true);
            }
            catch { StopRoute(actor); throw; }
            _status = route.Mode == "nav" ? "正在导航行走；片段时间为等待／超时，实际到达受导航影响。" : "正在按时序推进精确轨迹。";
        }
        private void StopRoute(Actor actor)
        {
            if (actor.Route == null) return;
            try
            {
                // Stopping a route also ends its last looping step. A separate
                // action manually started during the route retains its claim.
                if (actor.Route.OwnsAction) StopAction(actor);
            }
            finally
            {
                actor.Route = null;
                bool controllable = GameDirectorNpcControl.CanDirect(_mission, actor.Agent);
                bool keepAction = controllable && !string.IsNullOrEmpty(actor.ActionId);
                try
                {
                    if (controllable)
                    {
                        actor.Agent.DisableScriptedMovement();
                        if (!actor.Owned && !keepAction) RestoreBorrowedControl(actor, actor.OriginalController);
                        else
                        {
                            actor.Agent.Controller = AgentControllerType.None;
                            actor.Agent.SetMaximumSpeedLimit(-1, false);
                        }
                    }
                }
                finally { if (!keepAction) ScenarioLogic.SetAgentDirected(actor.Agent, false); }
            }
        }
        private Vec3 RoutePosition(Route route, float percent)
        {
            if (route.PathName != null)
            {
                var path = _mission.Scene.GetPathWithName(route.PathName);
                if (path == null || path.GetVersion() != route.PathVersion) throw new InvalidOperationException("场景 Path 已变化，路线已停止。 ");
                return path.GetFrameForDistance(path.GetTotalLength() * Math.Max(0, Math.Min(100, percent)) / 100).origin;
            }
            // Percent is measured over total polyline distance, including the
            // actor's initial position. This handles unequally spaced click points.
            Vec3 previous = route.Start; double total = 0;
            foreach (Vec3 point in route.Points) { total += (point - previous).Length; previous = point; }
            double remaining = total * Math.Max(0, Math.Min(100, percent)) / 100; previous = route.Start;
            foreach (Vec3 point in route.Points)
            {
                float length = (point - previous).Length;
                if (remaining <= length && length > .00001f) return previous + (point - previous) * (float)(remaining / length);
                remaining -= length; previous = point;
            }
            return previous;
        }
        private void AdvanceActor(Actor actor, float dt)
        {
            Route route = actor.Route;
            if ((route != null || !string.IsNullOrEmpty(actor.ActionId)) && !GameDirectorNpcControl.CanDirect(_mission, actor.Agent))
            {
                StopRoute(actor);
                StopAction(actor);
                return;
            }
            if (route != null)
            {
                int index = route.Mode == "exact" ? route.Clock.Sample.StepIndex : route.Step;
                if (route.AppliedStep != index)
                {
                    route.AppliedStep = index;
                    DirectorRouteStep step = route.Steps[index];
                    if (!string.IsNullOrEmpty(step.Animation) && step.Animation != "__pose__") PlayAction(actor, step.Animation, 1, step.Loop, true);
                    else if (route.OwnsAction) StopAction(actor);
                }
                if (route.Mode == "exact")
                {
                    DirectorRouteSample sample = route.Clock.Advance(dt); Vec3 target = RoutePosition(route, sample.Percent);
                    Vec3 old = actor.Agent.Position; actor.Agent.TeleportToPosition(target);
                    FaceAlong(actor.Agent, target - old);
                    if (sample.Completed) { StopRoute(actor); _status = "人物精确路线已完成。"; }
                }
                else
                {
                    DirectorRouteStep step = route.Steps[route.Step];
                    float endpoint = step.EndPercent;
                    if (!route.TargetIssued && step.EndPercent != -1)
                    {
                        // Traverse the actual named Path/ground polyline through
                        // successive ~1m targets; setting only its final endpoint
                        // would let the navigation AI skip the authored curve.
                        if (++route.NavTargetCount > GameDirectorNavSampling.TargetLimit) throw new InvalidOperationException("路线导航目标超过16384次上限，已停止人物。 ");
                        route.NavTargetPercent = GameDirectorNavSampling.NextPercent(route.NavPercent, endpoint, route.Length, route.NavStarted);
                        Vec3 target = RoutePosition(route, route.NavTargetPercent);
                        var world = new WorldPosition(_mission.Scene, target);
                        if (world.GetNavMesh() == UIntPtr.Zero) throw new InvalidOperationException("路线终点导航网格已不可用。 ");
                        actor.Agent.SetScriptedPosition(ref world, false, Agent.AIScriptedFrameFlags.NoAttack | Agent.AIScriptedFrameFlags.DoNotRun);
                        route.TargetIssued = true;
                    }
                    route.Elapsed += dt;
                    bool arrived = step.EndPercent == -1;
                    if (!arrived && route.TargetIssued && (actor.Agent.Position - RoutePosition(route, route.NavTargetPercent)).Length < .35f)
                    {
                        route.NavStarted = true; route.NavPercent = route.NavTargetPercent;
                        arrived = Math.Abs(route.NavPercent - endpoint) < .0001f;
                        if (!arrived) route.TargetIssued = false;
                        else actor.Agent.DisableScriptedMovement();
                    }
                    if (route.Elapsed >= step.Duration)
                    {
                        if (!arrived) { StopRoute(actor); _status = "导航行走超时，人物未到达终点；请调整路线或片段时长。"; }
                        else if (++route.Step == route.Steps.Length) { StopRoute(actor); _status = "人物导航路线已完成。"; }
                        else { route.Elapsed = 0; route.TargetIssued = false; actor.Agent.DisableScriptedMovement(); }
                    }
                }
            }
            if (actor.LoopAction && actor.ActionDuration > .01f && !string.IsNullOrEmpty(actor.ActionId))
            {
                actor.ActionElapsed += dt * actor.ActionSpeed;
                if (actor.ActionElapsed >= actor.ActionDuration) { actor.ActionElapsed %= actor.ActionDuration; PlayAction(actor, actor.ActionId, actor.ActionSpeed, true, actor.Route?.OwnsAction == true); }
            }
            else if (!actor.LoopAction && actor.ActionDuration > .01f && !string.IsNullOrEmpty(actor.ActionId))
            {
                actor.ActionElapsed += dt * actor.ActionSpeed;
                if (actor.ActionElapsed >= actor.ActionDuration) StopAction(actor);
            }
        }
        private static void FaceAlong(Agent agent, Vec3 motion)
        {
            motion.z = 0; if (motion.LengthSquared > .00001f) { motion.Normalize(); agent.LookDirection = motion; }
        }
    }
}
