using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization.Json;
using System.Text;
using BannerlordAnimationRender;

internal static class RoutePlanHarness
{
    private static int _checks;
    private static void Check(bool condition, string name)
    {
        if (!condition) throw new Exception("FAIL: " + name);
        _checks++;
        Console.WriteLine("PASS: " + name);
    }
    private static void Throws(Action action, string name)
    {
        try { action(); }
        catch (ArgumentException) { Check(true, name); return; }
        throw new Exception("FAIL: " + name);
    }
    private static bool Near(float value, float expected) { return Math.Abs(value - expected) < 0.0001f; }
    private static DirectorRouteStep Step(float endpoint, float duration, string animation = "", bool loop = true)
    {
        return new DirectorRouteStep { EndPercent = endpoint, Duration = duration, Animation = animation, Loop = loop };
    }
    public static int Main()
    {
        try
        {
            ValidationChecks();
            ClockChecks();
            Console.WriteLine("TOTAL: " + _checks);
            return 0;
        }
        catch (Exception ex) { Console.WriteLine(ex.Message); return 1; }
    }
    private static void ValidationChecks()
    {
        var defaults = new DirectorRouteStep();
        Check(defaults.EndPercent == -1 && defaults.Duration == 1 && defaults.Animation == "" && defaults.Loop, "new route step defaults to looping stationary pose");
        var original = Step(75, 2, "anim_walk", false);
        var copy = EditorRoutePlan.Validate(new[] { original, Step(-1, 1, null) });
        original.EndPercent = 99; original.Animation = "mutated";
        Check(copy[0].EndPercent == 75 && copy[0].Animation == "anim_walk" && !copy[0].Loop && copy[1].Animation == "", "validated plan owns copied steps and normalizes omitted animation");
        Throws(() => EditorRoutePlan.Validate(null), "null plan rejected");
        Throws(() => EditorRoutePlan.Validate(new DirectorRouteStep[0]), "empty plan rejected");
        Throws(() => EditorRoutePlan.Validate(new[] { (DirectorRouteStep)null }), "null step rejected");
        Throws(() => EditorRoutePlan.Validate(new[] { Step(-2, 1) }), "negative nonstationary endpoint rejected");
        Throws(() => EditorRoutePlan.Validate(new[] { Step(-0.5f, 1) }), "fractional negative endpoint rejected");
        Throws(() => EditorRoutePlan.Validate(new[] { Step(101, 1) }), "endpoint beyond path rejected");
        Throws(() => EditorRoutePlan.Validate(new[] { Step(float.NaN, 1) }), "NaN endpoint rejected");
        Throws(() => EditorRoutePlan.Validate(new[] { Step(float.PositiveInfinity, 1) }), "infinite endpoint rejected");
        Throws(() => EditorRoutePlan.Validate(new[] { Step(1, 0.09f) }), "too short duration rejected");
        Throws(() => EditorRoutePlan.Validate(new[] { Step(1, 121) }), "too long duration rejected");
        Throws(() => EditorRoutePlan.Validate(new[] { Step(1, float.NaN) }), "NaN duration rejected");
        Throws(() => EditorRoutePlan.Validate(new[] { Step(1, float.NegativeInfinity) }), "infinite duration rejected");
        Throws(() => EditorRoutePlan.Validate(new[] { Step(1, 1, new string('x', 257)) }), "oversized animation id rejected");
        Throws(() => EditorRoutePlan.Validate(new[] { Step(1, 1, " ") }), "whitespace animation id rejected");
        Throws(() => EditorRoutePlan.Validate(new[] { Step(1, 1, "bad\nname") }), "line break animation id rejected");
        Throws(() => EditorRoutePlan.Validate(new[] { Step(1, 1, "bad\0name") }), "null character animation id rejected");
        var maxSteps = new List<DirectorRouteStep>();
        for (int i = 0; i < 64; i++) maxSteps.Add(Step(i, 0.1f));
        Check(EditorRoutePlan.Validate(maxSteps).Length == 64, "maximum step count is accepted");
        maxSteps.Add(Step(65, 0.1f));
        Throws(() => EditorRoutePlan.Validate(maxSteps), "sixty fifth step rejected");
        var hour = new List<DirectorRouteStep>();
        for (int i = 0; i < 30; i++) hour.Add(Step(100, 120));
        Check(EditorRoutePlan.Validate(hour).Length == 30, "exact hour total duration accepted");
        hour.Add(Step(-1, 0.1f));
        Throws(() => EditorRoutePlan.Validate(hour), "total duration above hour rejected");
        using (var stream = new MemoryStream(Encoding.UTF8.GetBytes("{\"end_percent\":50,\"duration\":2,\"animation\":\"anim_walk\"}")))
        {
            var step = (DirectorRouteStep)new DataContractJsonSerializer(typeof(DirectorRouteStep)).ReadObject(stream);
            Check(step.EndPercent == 50 && step.Duration == 2 && step.Animation == "anim_walk" && step.Loop, "transport uses explicit fields and defaults omitted loop to true");
        }
    }
    private static void ClockChecks()
    {
        var clock = new EditorRouteClock(new[] { Step(50, 2), Step(-1, 1, "anim_idle"), Step(20, 3, "anim_walk") });
        Check(clock.Sample.Percent == 0 && clock.Sample.StepIndex == 0 && clock.Sample.StepElapsed == 0 && !clock.Sample.Completed, "clock starts at requested path origin");
        Check(Near(clock.Advance(1).Percent, 25) && Near(clock.Sample.StepElapsed, 1), "moving segment advances at uniform speed");
        var transition = clock.Advance(1);
        Check(transition.Percent == 50 && transition.StepIndex == 1 && transition.StepElapsed == 0 && !transition.Completed, "exact boundary enters next stationary segment");
        Check(clock.Advance(0.5f).Percent == 50 && Near(clock.Sample.StepElapsed, 0.5f), "stationary action holds preceding path endpoint");
        var reverse = clock.Advance(1);
        Check(reverse.StepIndex == 2 && Near(reverse.StepElapsed, 0.5f) && Near(reverse.Percent, 45), "leftover time crosses stationary step into reverse movement");
        var final = clock.Advance(1000);
        Check(final.Completed && final.Percent == 20 && final.StepIndex == 2 && final.StepElapsed == 3, "large time step completes at exact final endpoint");
        Check(clock.Advance(1).Percent == 20 && clock.Sample.StepElapsed == 3, "completed clock remains at final endpoint");
        Throws(() => clock.Advance(float.NaN), "NaN time rejected even after completion");
        Throws(() => clock.Advance(float.PositiveInfinity), "infinite time rejected");
        Throws(() => clock.Advance(-0.1f), "negative time rejected");
        var held = new EditorRouteClock(new[] { Step(-1, 1) }, 37);
        Check(held.Advance(0).Percent == 37 && !held.Sample.Completed && held.Sample.StepElapsed == 0, "zero elapsed time preserves nonzero starting percent");
        Check(held.Advance(1).Completed && held.Sample.Percent == 37, "stationary only plan completes at unchanged start");
        var reverseOnly = new EditorRouteClock(new[] { Step(0, 2) }, 100);
        Check(reverseOnly.Advance(1).Percent == 50 && reverseOnly.Advance(1).Percent == 0 && reverseOnly.Sample.Completed, "reverse traversal reaches exact beginning of path");
        var multi = new EditorRouteClock(new[] { Step(30, 1), Step(60, 1), Step(100, 1) });
        var span = multi.Advance(2.5f);
        Check(span.StepIndex == 2 && span.StepElapsed == 0.5f && span.Percent == 80, "one time step carries leftover through multiple segments");
        var partition = new EditorRouteClock(new[] { Step(30, 1), Step(60, 1), Step(100, 1) });
        partition.Advance(0.25f); partition.Advance(0.75f); partition.Advance(1.5f);
        Check(partition.Sample.StepIndex == span.StepIndex && partition.Sample.StepElapsed == span.StepElapsed && partition.Sample.Percent == span.Percent, "partitioned advances produce same timeline sample");
        var mutableStep = Step(100, 2);
        var ownsPlan = new EditorRouteClock(new[] { mutableStep });
        mutableStep.EndPercent = 0; mutableStep.Duration = 120;
        Check(ownsPlan.Advance(1).Percent == 50, "clock owns validated steps independent of caller mutations");
        var sample = ownsPlan.Sample;
        sample.Percent = 99;
        Check(ownsPlan.Sample.Percent == 50, "sample mutation cannot alter clock position");
        Throws(() => new EditorRouteClock(new[] { Step(10, 1) }, -1), "negative starting percent rejected");
        Throws(() => new EditorRouteClock(new[] { Step(10, 1) }, 101), "starting percent beyond path rejected");
        Throws(() => new EditorRouteClock(new[] { Step(10, 1) }, float.NaN), "NaN starting percent rejected");
        var exact = new EditorRouteClock(new[] { Step(25, 0.1f), Step(75, 0.1f) });
        Check(exact.Advance(0.2f).Completed && exact.Sample.Percent == 75, "minimum duration segments complete at exact endpoint");
    }
}
