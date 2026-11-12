using System;
using System.Linq;
using System.Reflection;
using BannerlordAnimationRender;

// This fixture compiles the production marker and placement helper with a fake
// callback base. It never references or loads an installed game assembly.
namespace TaleWorlds.Engine
{
    public abstract class ScriptComponentBehavior
    {
        public enum TickRequirement : uint { None = 0 }
        protected virtual void OnEditorInit() { }
        protected virtual void OnEditorTick(float dt) { }
        protected virtual void OnRemoved(int reason) { }
        public virtual TickRequirement GetTickRequirement() { return TickRequirement.None; }
        public void FixtureInit() { OnEditorInit(); }
        public void FixtureTick() { OnEditorTick(0.016f); }
        public void FixtureRemove() { OnRemoved(0); }
    }
}

internal static class ActorConfigurationHarness
{
    private static int _checks;
    private static readonly string[] FieldNames = { "CharacterTemplate", "HeadEquipment", "BodyEquipment", "LegEquipment",
        "GlovesEquipment", "CapeEquipment", "Weapon0", "Weapon1", "Weapon2", "Weapon3" };
    private static void Check(bool value, string name)
    {
        if (!value) throw new InvalidOperationException("FAIL: " + name);
        ++_checks; Console.WriteLine("PASS: " + name);
    }
    private static bool Registered(EditorCharacterActorScript actor)
    {
        return EditorCharacterActorScript.Candidates().Contains(actor);
    }
    private static void CopyEditableStrings(EditorCharacterActorScript source, EditorCharacterActorScript clone)
    {
        // Match only the verified public primitive configuration surface; do not
        // claim this executes the engine's native undo or managed field copier.
        foreach (FieldInfo field in typeof(EditorCharacterActorScript).GetFields(BindingFlags.Public | BindingFlags.Instance))
            field.SetValue(clone, field.GetValue(source));
    }
    private static void Position(float[] actual, float x, float y, float z, string name)
    {
        Check(actual.Length == 3 && Math.Abs(actual[0] - x) < 0.00001f && Math.Abs(actual[1] - y) < 0.00001f && actual[2] == z, name);
    }
    private static void RejectPosition(float x, float y, float z, string name)
    {
        bool rejected = false;
        try { EditorSpawnPlacement.Beside(x, y, z, 1, 0); }
        catch (InvalidOperationException) { rejected = true; }
        Check(rejected, name);
    }
    public static int Main()
    {
        var actors = new[] { new EditorCharacterActorScript(), new EditorCharacterActorScript(), new EditorCharacterActorScript() };
        try
        {
            FieldInfo[] editable = typeof(EditorCharacterActorScript).GetFields(BindingFlags.Public | BindingFlags.Instance);
            Check(editable.Length == FieldNames.Length && editable.All(f => f.FieldType == typeof(string) && !f.IsInitOnly)
                && editable.Select(f => f.Name).OrderBy(s => s).SequenceEqual(FieldNames.OrderBy(s => s)), "editable surface contains exactly template and nine immutable string slots");
            Check(editable.All(f => !f.FieldType.IsArray && !f.FieldType.IsGenericType), "editable configuration holds no mutable equipment collection or visual handle");
            Check(!Registered(actors[0]) && !Registered(actors[1]), "new components are not registered by their constructors");
            actors[1].FixtureInit();
            Check(!Registered(actors[1]), "editor initialization defers clone registration until a tick");

            string[] equipment = { "helmet_a", "armor_a", "boots_a", "gloves_a", "cape_a", "sword_a", "shield_a", "__none__", "" };
            actors[0].Configure("sturgian_infantry", equipment);
            Check(Registered(actors[0]) && actors[0].CharacterTemplate == "sturgian_infantry", "prepared actor retains chosen template and registers once");
            Check(actors[0].EquipmentIds().SequenceEqual(equipment), "all nine equipment slots retain their ordered selections");
            equipment[0] = "mutated_input";
            Check(actors[0].HeadEquipment == "helmet_a", "caller input-array mutation cannot change stored equipment strings");
            string[] detached = actors[0].EquipmentIds(); detached[1] = "mutated_snapshot";
            Check(actors[0].BodyEquipment == "armor_a", "equipment getter returns a detached nine-slot array");
            Check(actors[0].Weapon2 == "__none__" && actors[0].Weapon3 == "", "clear-slot and inherit-template sentinel values survive configuration");

            CopyEditableStrings(actors[0], actors[1]);
            Check(!Registered(actors[1]) && actors[1].CharacterTemplate == actors[0].CharacterTemplate,
                "copying editable fields does not eagerly register a clone");
            Check(actors[1].EquipmentIds().SequenceEqual(actors[0].EquipmentIds()), "editable shallow copy preserves all nine equipment selections");
            Check(object.ReferenceEquals(actors[0].HeadEquipment, actors[1].HeadEquipment), "shallow copy shares only immutable slot strings");
            actors[1].FixtureTick();
            Check(Registered(actors[1]), "clone registers after its fields are copied and editor tick arrives");
            actors[1].FixtureTick(); actors[1].FixtureTick();
            Check(EditorCharacterActorScript.Candidates().Count(a => object.ReferenceEquals(a, actors[1])) == 1,
                "repeated editor ticks cannot duplicate a marker in the registry");

            actors[0].Suppress();
            Check(actors[0].Suppressed && !Registered(actors[0]) && Registered(actors[1]), "suppressing one marker leaves its copy registered");
            actors[0].FixtureRemove();
            CopyEditableStrings(actors[0], actors[2]);
            actors[2].FixtureTick();
            Check(!actors[2].Suppressed && Registered(actors[2]), "public-field copy excludes private suppression and removal state");
            actors[0].FixtureTick();
            Check(!Registered(actors[0]), "removed component cannot register without reinitialization");
            actors[0].FixtureInit();
            Check(!actors[0].Suppressed && !Registered(actors[0]), "undo-like reinitialization clears private flags but still defers registration");
            actors[0].FixtureTick();
            Check(Registered(actors[0]) && actors[0].CharacterTemplate == "sturgian_infantry" && actors[0].HeadEquipment == "helmet_a",
                "undo-like reinitialization and tick restore an existing instance without changing editable configuration");
            actors[0].FixtureRemove();
            Check(!Registered(actors[0]) && Registered(actors[1]) && Registered(actors[2]), "removal unregisters only the removed actor");
            var snapshot = EditorCharacterActorScript.Candidates();
            for (int i = 0; i < snapshot.Length; ++i) snapshot[i] = null;
            Check(Registered(actors[1]) && Registered(actors[2]), "caller mutation of registry snapshot does not alter registry membership");
            Check(actors.All(a => a.GetTickRequirement() == TaleWorlds.Engine.ScriptComponentBehavior.TickRequirement.None),
                "marker requires no simulated mission tick");

            Position(EditorSpawnPlacement.Beside(10, 20, 3, 1, 0), 12, 20, 3, "placement offsets two metres beside a selected frame");
            Position(EditorSpawnPlacement.Beside(10, 20, -3, -7, 0), 8, 20, -3, "placement respects selected horizontal side orientation");
            Position(EditorSpawnPlacement.Beside(10, 20, 3, 3, 4), 11.2f, 21.6f, 3, "placement normalizes a non-unit diagonal side vector");
            Position(EditorSpawnPlacement.Beside(10, 20, 3, 3000, 4000), 11.2f, 21.6f, 3, "object scale does not enlarge the actor offset");
            Position(EditorSpawnPlacement.Beside(10, 20, 3, 0, 0), 12, 20, 3, "vertical or degenerate side uses a stable horizontal fallback");
            Position(EditorSpawnPlacement.Beside(10, 20, 3, 0.000001f, 0), 12, 20, 3, "nearly zero side uses a stable horizontal fallback");
            Position(EditorSpawnPlacement.Beside(10, 20, 3, float.NaN, 1), 12, 20, 3, "invalid side NaN falls back without corrupting position");
            Position(EditorSpawnPlacement.Beside(10, 20, 3, 1, float.PositiveInfinity), 12, 20, 3, "invalid side infinity falls back without corrupting position");
            Position(EditorSpawnPlacement.Beside(0, 0, 1, float.MaxValue, float.MaxValue), 1.41421356f, 1.41421356f, 1,
                "large finite side vector normalizes without float-square overflow");
            RejectPosition(float.NaN, 0, 0, "selected position NaN is rejected before placement");
            RejectPosition(0, float.NegativeInfinity, 0, "selected position infinity is rejected before placement");
            RejectPosition(0, 0, float.NaN, "selected height NaN is rejected before placement");
            float[] aPosition = EditorSpawnPlacement.Beside(0, 0, 0, 1, 0); aPosition[0] = 999;
            Position(EditorSpawnPlacement.Beside(0, 0, 0, 1, 0), 2, 0, 0, "placement results are detached values across calls");
            Console.WriteLine("ActorConfiguration: " + _checks + " checks passed; fake callbacks and pure placement only.");
            return 0;
        }
        finally { foreach (EditorCharacterActorScript actor in actors) actor.FixtureRemove(); }
    }
}
