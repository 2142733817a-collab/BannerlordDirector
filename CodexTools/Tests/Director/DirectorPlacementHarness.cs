using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using BannerlordAnimationRender;

internal static class DirectorPlacementHarness
{
    private const int TickThread = 123;
    private static int _checks;
    private static void Check(bool condition, string label)
    {
        if (!condition) throw new InvalidOperationException("FAIL: " + label);
        ++_checks; Console.WriteLine("PASS: " + label);
    }
    private sealed class Fake : IDirectorExecutor
    {
        internal readonly List<string> Placements = new List<string>();
        public string Execute(DirectorCommand command) { Placements.Add(command.Placement); return "mock queued value applied"; }
        public void Advance(float dt) { }
        public DirectorPublishedState Capture() {
            return new DirectorPublishedState { Objects = new DirectorObjectInfo[0], SelectedObjectId = "",
                AnimationCatalog = null, CharacterCatalog = null, PathCatalog = null, CameraPlaying = false, SoundPlaying = false };
        }
    }
    [DataContract] private sealed class Response
    {
        [DataMember(Name = "schema_version")] internal int Version { get; set; }
        [DataMember(Name = "ok")] internal bool Ok { get; set; }
        [DataMember(Name = "state")] internal string State { get; set; }
    }
    private static Response Request(string placementJson)
    {
        string json = "{\"schema_version\":2,\"action\":\"director_create_character\",\"asset\":\"template_person\"" + placementJson + "}";
        using (var stream = new MemoryStream(Encoding.UTF8.GetBytes(EditorDirectorService.Handle(json))))
            return (Response)new DataContractJsonSerializer(typeof(Response)).ReadObject(stream);
    }
    public static int Main()
    {
        Check(EditorDirectorRuntime.Snapshot().ConnectionMessage.Contains("自动连接") && !EditorDirectorRuntime.Snapshot().ConnectionMessage.Contains("EditorDirectorScript"),
            "initial connection hint uses open-scene automatic connection workflow");
        object owner = new object(); var fake = new Fake(); EditorDirectorRuntime.Register(owner, "scene", TickThread);
        Response result = Request("");
        Check(result.Version == 2 && result.Ok && result.State == "queued", "legacy schema2 character request without placement stays compatible");
        EditorDirectorRuntime.Pump(owner, TickThread, 0.01f, fake);
        Check(fake.Placements.Count == 1 && fake.Placements[0] == "camera_ground", "missing placement defaults to camera ground in copied queue command");
        result = Request(",\"placement\":null"); EditorDirectorRuntime.Pump(owner, TickThread, 0.01f, fake);
        Check(result.Ok && fake.Placements[1] == "camera_ground", "null optional placement defaults to camera ground");
        foreach (string placement in new[] { "camera_ground", "camera_center", "selected_anchor" }) {
            result = Request(",\"placement\":\"" + placement + "\"");
            Check(result.Ok && result.State == "queued", "supported placement request queues: " + placement);
            EditorDirectorRuntime.Pump(owner, TickThread, 0.01f, fake);
            Check(fake.Placements[fake.Placements.Count - 1] == placement, "supported placement reaches fake executor unchanged: " + placement);
        }
        foreach (string placement in new[] { "", "world", "CAMERA_GROUND", "camera_ground ", new string('x', 65), "camera_ground\\u0000" }) {
            int before = fake.Placements.Count;
            result = Request(",\"placement\":\"" + placement + "\"");
            Check(!result.Ok && result.State == "rejected", "unsupported placement rejected before queueing");
            EditorDirectorRuntime.Pump(owner, TickThread, 0.01f, fake);
            Check(fake.Placements.Count == before, "unsupported placement never reaches executor");
        }
        var command = new DirectorCommand { Action = "director_create_character", Asset = "person", Placement = "camera_center" };
        Check(EditorDirectorRuntime.Enqueue(command).Accepted, "direct create command accepts supported placement");
        command.Placement = "selected_anchor"; EditorDirectorRuntime.Pump(owner, TickThread, 0.01f, fake);
        Check(fake.Placements[fake.Placements.Count - 1] == "camera_center", "caller mutation cannot change queued placement value");
        var other = new DirectorCommand { Action = "director_add_prefab", Asset = "prefab", Placement = new string('x', 80) };
        Check(EditorDirectorRuntime.Enqueue(other).Accepted, "placement has no validation effect on unrelated commands");
        EditorDirectorRuntime.Pump(owner, TickThread, 0.01f, fake);
        Check(fake.Placements[fake.Placements.Count - 1].Length == 32, "copied unrelated command placement remains bounded");
        EditorDirectorRuntime.Unregister(owner, "closed scene");
        Check(!Request("").Ok, "unconnected scene rejects character create despite default placement");
        Console.WriteLine("DirectorPlacement: " + _checks + " checks passed; pure production core/service, fake placement delivery only.");
        return 0;
    }
}
