using System.Collections.Generic;
using TaleWorlds.Engine;

namespace BannerlordAnimationRender
{
    // The editor copies only these public string fields. Generated visuals and
    // native handles live in the director, and are rebuilt after clone/undo.
    public sealed class EditorCharacterActorScript : ScriptComponentBehavior
    {
        public string CharacterTemplate = "";
        public string HeadEquipment = "", BodyEquipment = "", LegEquipment = "";
        public string GlovesEquipment = "", CapeEquipment = "";
        public string Weapon0 = "", Weapon1 = "", Weapon2 = "", Weapon3 = "";

        private static readonly object RegistryLock = new object();
        private static readonly HashSet<EditorCharacterActorScript> Actors = new HashSet<EditorCharacterActorScript>();
        private bool _removed;
        internal bool Suppressed { get; private set; }

        internal void Configure(string template, string[] equipment)
        {
            CharacterTemplate = template;
            HeadEquipment = equipment[0]; BodyEquipment = equipment[1]; LegEquipment = equipment[2];
            GlovesEquipment = equipment[3]; CapeEquipment = equipment[4];
            Weapon0 = equipment[5]; Weapon1 = equipment[6]; Weapon2 = equipment[7]; Weapon3 = equipment[8];
            RegisterPrepared();
        }
        internal string[] EquipmentIds()
        {
            return new[] { HeadEquipment, BodyEquipment, LegEquipment, GlovesEquipment, CapeEquipment,
                Weapon0, Weapon1, Weapon2, Weapon3 };
        }
        internal void RegisterPrepared()
        {
            if (_removed || Suppressed) return;
            lock (RegistryLock) Actors.Add(this);
        }
        internal void Suppress()
        {
            Suppressed = true;
            lock (RegistryLock) Actors.Remove(this);
        }
        internal static EditorCharacterActorScript[] Candidates()
        {
            lock (RegistryLock) { var result = new EditorCharacterActorScript[Actors.Count]; Actors.CopyTo(result); return result; }
        }
        protected override void OnEditorInit()
        {
            base.OnEditorInit();
            // Undo may reactivate an existing managed component instance.
            _removed = false;
            Suppressed = false;
        }
        protected override void OnEditorTick(float dt)
        {
            base.OnEditorTick(dt);
            // A copied script is constructed before fields are copied. Defer
            // registration to a real editor tick so defaults cannot spawn it.
            RegisterPrepared();
        }
        protected override void OnRemoved(int removeReason)
        {
            _removed = true;
            lock (RegistryLock) Actors.Remove(this);
            base.OnRemoved(removeReason);
        }
        public override TickRequirement GetTickRequirement() { return TickRequirement.None; }
    }
}
