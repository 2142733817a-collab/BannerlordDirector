using System;
using System.Collections.Generic;
using System.Linq;
using BannerlordAnimationRender;
using TaleWorlds.MountAndBlade;

// Native mission objects are represented by a small fixture. The selection
// operator itself comes from the installed TaleWorlds.Core assembly.
internal static class TeamTacticsHarness
{
    private static int checks;
    public static void Check(bool ok, string name)
    {
        if (!ok) throw new Exception("FAILED " + name);
        checks++;
    }
    private static void AssertChoice(Team team, Type choice, bool delegated)
    {
        team.TeamAI.Tick();
        Check(team.TeamAI.Choices.Count == 1, "exactly one tactic per team");
        Check(team.TeamAI.Choices.Single().GetType() == choice, "selected tactic");
        Check(team.TeamAI.Choices.Single().Team == team, "own team");
        Check(team.FormationsIncludingSpecialAndEmpty.All(f => f.IsAIControlled == delegated), "intended control");
        if (team.Body.CountOfUnits != 0)
            Check(team.TeamAI.Current == team.TeamAI.Choices[0], "previous tactic cannot stay active");
    }
    private static void Reproduce()
    {
        var old = new Team();
        old.AddTeamAI(new TeamAIComponent(old), false);
        old.Body.CountOfUnits = 8;
        bool failed = false;
        try { old.TeamAI.Tick(); }
        catch (InvalidOperationException e)
        {
            failed = e.HResult == unchecked((int)0x80131509) && e.Message == "Sequence contains no elements";
        }
        Check(failed, "control reproduces original exception from the game selector");
        Console.WriteLine("Control reproduced 0x80131509 in TaleWorlds.Core.Extensions.MaxBy with 8 attackers, 0 defenders, 24 pending.");
    }
    private static void TestFilm()
    {
        var a = new Team(); var d = new Team();
        var attackers = new GameDirectorTeamTactics(a, new TeamAIComponent(a));
        var defenders = new GameDirectorTeamTactics(d, new TeamAIComponent(d));
        Check(a.TeamAI.SeededAtAttach && d.TeamAI.SeededAtAttach, "options seeded before native AddTeamAI");
        for (int take=0; take<5; ++take)
        {
            // Reproduce the four batches of 8 from SeaRaid.json. Tick between
            // batches, even while the opposite formation is completely empty.
            for (int spawned=8; spawned<=32; spawned+=8)
            {
                a.Body.CountOfUnits = Math.Min(16,spawned);
                d.Body.CountOfUnits = Math.Max(0,spawned-16);
                AssertChoice(a,typeof(TacticStop),false);
                AssertChoice(d,typeof(TacticStop),false);
                Check(a.Body.LastOrder == MovementOrder.MovementOrderStop && d.Body.LastOrder == MovementOrder.MovementOrderStop,
                    "no charge during deployment");
            }
            for (int frame=0; frame<900; frame++)
            {
                if (frame==240) { attackers.DirectFilm(true); defenders.DirectFilm(false); }
                if (frame==810) d.Body.CountOfUnits=0;
                if (frame%150==0) { a.TeamAI.Tick(); d.TeamAI.Tick(); }
                Check(a.Body.LastOrder == (frame < 240 ? MovementOrder.MovementOrderStop : MovementOrder.MovementOrderCharge)
                    && d.Body.LastOrder == MovementOrder.MovementOrderStop, "authored movement at frame " + frame);
            }
            AssertChoice(a,typeof(TacticCharge),false);
            AssertChoice(d,typeof(TacticStop),false);
            attackers.Hold(); defenders.Hold();
            AssertChoice(a,typeof(TacticStop),false);
            AssertChoice(d,typeof(TacticStop),false);
            // Agents can stay on their teams while fade-out is pending.
            attackers.Hold(); defenders.Hold();
            a.TeamAI.Tick(); d.TeamAI.Tick();
            a.Body.CountOfUnits = d.Body.CountOfUnits = 0;
            a.TeamAI.Tick(); d.TeamAI.Tick();
        }
        Check(a.AttachCount == 1 && d.AttachCount == 1, "retakes reuse controllers");
        Check(a.TeamAI.MinAfterMutation > 0 && d.TeamAI.MinAfterMutation > 0, "even intermediate transitions have a tactic");
        Check(a.Empty.LastOrder == MovementOrder.MovementOrderStop && a.Empty.OrderCount == 0, "no movement on unused formations");
    }
    private static void TestManualAndAutomatic()
    {
        var team = new Team();
        team.Body.CountOfUnits=4; // ResetTactic may run inside AddTeamAI
        var owner = new GameDirectorTeamTactics(team,new TeamAIComponent(team));
        AssertChoice(team,typeof(TacticStop),false);
        owner.Select(new TacticCharge(team),true);
        AssertChoice(team,typeof(TacticCharge),true);
        owner.Hold();
        AssertChoice(team,typeof(TacticStop),false);
        owner.Select(new TacticBreachWalls(team),true);
        AssertChoice(team,typeof(TacticBreachWalls),true);
        owner.Select(new TacticDefendCastle(team),true);
        AssertChoice(team,typeof(TacticDefendCastle),true);
        owner.Hold(); owner.Hold();
        AssertChoice(team,typeof(TacticStop),false);
        var other=new Team();
        bool refused=false;
        try { owner.Select(new TacticCharge(other),true); }
        catch (InvalidOperationException) { refused=true; }
        Check(refused && team.TeamAI.Choices[0] is TacticStop,"foreign team choice rejected");
        var replacement = new TeamAIComponent(team); team.TeamAI=replacement; refused=false;
        try { owner.DirectFilm(true); }
        catch (InvalidOperationException) { refused=true; }
        Check(refused && replacement.Choices.Count==0,"do not change external replacement");
    }
    private static void TestPower()
    {
        var team=new Team();
        var calculator = new GameDirectorBattlePower();
        Check(calculator.GetTotalTeamPower(team)==0, "unpopulated roster");
        team.Body.CountOfUnits=8;
        Check(calculator.GetTotalTeamPower(team)==16, "formation only, no extra mission spawn provider");
        calculator.Mission.Losses=new CasualtyHandler();
        team.Body.LostPower=4;
        Check(calculator.GetTotalTeamPower(team)==20, "return total before native loss subtraction");
        team.Body.CountOfUnits=0;
        Check(calculator.GetTotalTeamPower(team)==4, "empty side at end of battle");
        team.Body.CountOfUnits=16;
        Check(calculator.GetTotalTeamPower(team)-team.Body.LostPower==32, "native subtraction on a retake keeps live strength");
    }
    public static int Main()
    {
        try
        {
            Reproduce();
            TestFilm();
            TestManualAndAutomatic();
            TestPower();
            Console.WriteLine("PASS " + checks + " director team checks. Five 900-frame simulations, real Core selector, modeled team callbacks, no game or window.");
            return 0;
        }
        catch(Exception ex) { Console.WriteLine(ex); return 1; }
    }
}
namespace TaleWorlds.MountAndBlade
{
    internal enum MovementOrder { MovementOrderStop, MovementOrderCharge }
    internal sealed class Formation
    {
        internal bool IsAIControlled;
        internal int CountOfUnits,OrderCount;
        internal float LostPower;
        internal MovementOrder LastOrder;
        internal float GetFormationPower() { return CountOfUnits * 2; }
        internal void SetMovementOrder(MovementOrder order) { LastOrder=order; OrderCount++; }
        internal void SetControlledByAI(bool value) { IsAIControlled=value; }
    }
    internal sealed class QuerySystem { internal void Expire() { } }
    internal sealed class Team
    {
        internal readonly Formation Body=new Formation(), Empty=new Formation();
        internal readonly QuerySystem QuerySystem=new QuerySystem();
        internal TeamAIComponent TeamAI;
        internal int AttachCount;
        internal Formation[] FormationsIncludingSpecialAndEmpty { get { return new [] { Body,Empty }; } }
        internal void AddTeamAI(TeamAIComponent ai, bool forceNotAIControlled)
        {
            AttachCount++; TeamAI=ai; ai.SeededAtAttach=ai.Choices.Count>0;
            foreach(var f in FormationsIncludingSpecialAndEmpty) f.SetControlledByAI(!forceNotAIControlled);
            ai.ResetTactic(true);
        }
    }
    internal class TacticComponent
    {
        internal readonly Team Team;
        internal TacticComponent(Team team) { Team=team; }
    }
    internal sealed class TacticStop : TacticComponent { internal TacticStop(Team team):base(team){} }
    internal sealed class TacticCharge : TacticComponent { internal TacticCharge(Team team):base(team){} }
    internal sealed class TacticBreachWalls : TacticComponent { internal TacticBreachWalls(Team team):base(team){} }
    internal sealed class TacticDefendCastle : TacticComponent { internal TacticDefendCastle(Team team):base(team){} }
    internal sealed class TeamAIComponent
    {
        internal readonly List<TacticComponent> Choices=new List<TacticComponent>();
        internal readonly Team Team;
        internal bool SeededAtAttach;
        internal int MinAfterMutation=int.MaxValue;
        internal TacticComponent Current;
        internal TeamAIComponent(Team team) { Team=team; }
        internal void AddTacticOption(TacticComponent tactic) { Choices.Add(tactic); MinAfterMutation=Math.Min(MinAfterMutation,Choices.Count); }
        internal void RemoveTacticOption(Type type) { Choices.RemoveAll(t=>t.GetType()==type); MinAfterMutation=Math.Min(MinAfterMutation,Choices.Count); }
        internal void ResetTactic(bool keepCurrentTactic)
        {
            if (!keepCurrentTactic) Current=null;
            Tick();
        }
        internal void Tick()
        {
            if (Team.Body.CountOfUnits==0) return;
            Current=TaleWorlds.Core.Extensions.MaxBy(Choices,t=>t is TacticStop ? 0f : 1f);
        }
    }
    internal class MissionLogic { internal readonly Mission Mission=new Mission(); }
    internal interface IBattlePowerCalculationLogic { float GetTotalTeamPower(Team team); }
    internal sealed class Mission
    {
        internal CasualtyHandler Losses;
        internal T GetMissionBehavior<T>() where T:class { return Losses as T; }
    }
    internal sealed class CasualtyHandler { internal float GetCasualtyPowerLossOfFormation(Formation f) { return f.LostPower; } }
}
