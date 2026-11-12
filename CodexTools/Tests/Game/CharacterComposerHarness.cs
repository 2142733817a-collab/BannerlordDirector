using System;
using BannerlordAnimationRender;

internal static class CharacterComposerHarness
{
    private static int _checks;
    private static void Check(bool value, string name) { if (!value) throw new Exception(name); _checks++; Console.WriteLine("PASS: " + name); }
    private static GameDirectorCharacterAppearance Appearance() { return new GameDirectorCharacterAppearance { Keys = new ulong[] { 1, 2, 3, 4, 5, 6, 7, ulong.MaxValue }, Age = 42, Weight = .5f, Build = .7f, Race = 0, IsFemale = true }; }
    private static void Reject(Action action, string name) { try { action(); } catch (ArgumentException) { Check(true, name); return; } throw new Exception("Accepted invalid value: " + name); }
    private static int Main()
    {
        try
        {
            var original = Appearance(); var copy = original.Copy(); original.Keys[0] = 99; original.Age = 90;
            Check(copy.Keys[0] == 1 && copy.Age == 42 && copy.Keys[7] == ulong.MaxValue && copy.IsFemale, "appearance copy is isolated and retains complete face keys");
            var command = new GameDirectorCommand { Op = "spawn_actor", CharacterId = "lord_1_1", CharacterAppearance = Appearance() }; var copiedCommand = command.Copy(); command.CharacterAppearance.Keys[1] = 44;
            Check(copiedCommand.CharacterAppearance.Keys[1] == 2, "queued command appearance is deeply copied");
            var actor = new GameDirectorActorInfo { Id = 1, CharacterAppearance = Appearance() }; var copiedActor = actor.Copy(); actor.CharacterAppearance.Keys[2] = 55;
            Check(copiedActor.CharacterAppearance.Keys[2] == 3, "published actor appearance cannot mutate runtime");
            Check(new GameDirectorCommand { Op = "spawn_actor" }.Copy().CharacterAppearance == null, "legacy spawn commands preserve template appearance");
            Check(new GameDirectorActorInfo().Copy().CharacterAppearance == null, "legacy saved plans retain nullable appearance");
            foreach (float age in new[] { 18f, 100f }) { var value = Appearance(); value.Age = age; Check(value.Copy().Age == age, "age boundary " + age); }
            foreach (float age in new[] { float.NaN, float.PositiveInfinity, -1f, 17.9f, 100.1f }) { var value = Appearance(); value.Age = age; Reject(() => value.Copy(), "reject age " + age); }
            foreach (float number in new[] { float.NaN, float.NegativeInfinity, -.1f, 1.1f })
            { var value = Appearance(); value.Weight = number; Reject(() => value.Copy(), "reject weight " + number); value = Appearance(); value.Build = number; Reject(() => value.Copy(), "reject build " + number); }
            foreach (int race in new[] { -1, 64 }) { var value = Appearance(); value.Race = race; Reject(() => value.Copy(), "reject race " + race); }
            foreach (int count in new[] { 0, 7, 9 }) { var value = Appearance(); value.Keys = new ulong[count]; Reject(() => value.Copy(), "reject key count " + count); }
            var missing = Appearance(); missing.Keys = null; Reject(() => missing.Copy(), "reject missing face keys");
            var invalidCommand = new GameDirectorCommand { Op = "spawn_actor", CharacterAppearance = Appearance() }; invalidCommand.CharacterAppearance.Age = float.NaN;
            Reject(() => invalidCommand.Copy(), "queue rejects invalid appearance before engine access");
            Console.WriteLine("Character composer data checks: " + _checks); return 0;
        }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
    }
}
