using System;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using BannerlordAnimationRender;

internal static class DirectorSelectionHarness
{
    private const int TickThread = 123;
    private static int _checks;
    private static readonly string A = new string('a', 32), B = new string('b', 32);
    private static void Check(bool condition, string label)
    {
        if (!condition) throw new InvalidOperationException("FAIL: " + label);
        ++_checks; Console.WriteLine("PASS: " + label);
    }
    private sealed class Fake : IDirectorExecutor
    {
        internal int Captures;
        internal DirectorPublishedState Published = new DirectorPublishedState {
            Objects = new[] {
                new DirectorObjectInfo { Id = A, Name = "A", Kind = "character", HasSkeleton = true, Owned = true },
                new DirectorObjectInfo { Id = B, Name = "B", Kind = "character", HasSkeleton = true, Owned = true }
            }, SelectedObjectId = A, AnimationCatalog = null, CharacterCatalog = null, PathCatalog = null,
            CameraPlaying = false, SoundPlaying = false
        };
        public string Execute(DirectorCommand command) { throw new InvalidOperationException("No command is expected."); }
        public void Advance(float dt) { }
        public DirectorPublishedState Capture() { ++Captures; return Published; }
    }
    [DataContract] private sealed class Response
    {
        [DataMember(Name = "schema_version")] internal int Version { get; set; }
        [DataMember(Name = "ok")] internal bool Ok { get; set; }
        [DataMember(Name = "selected_object_id")] internal string SelectedObjectId { get; set; }
    }
    private static Response Status()
    {
        string json = EditorDirectorService.Handle("{\"schema_version\":2,\"action\":\"director_status\"}");
        using (var stream = new MemoryStream(Encoding.UTF8.GetBytes(json)))
            return (Response)new DataContractJsonSerializer(typeof(Response)).ReadObject(stream);
    }
    public static int Main()
    {
        object owner = new object(); var fake = new Fake();
        EditorDirectorRuntime.Register(owner, "scene", TickThread, "token_a");
        Check(EditorDirectorRuntime.Snapshot().SelectedObjectId == "", "selection starts empty before scene capture");
        Check(EditorDirectorRuntime.Pump(owner, TickThread, 0.01f, fake), "own scene capture published");
        Check(EditorDirectorRuntime.Snapshot().SelectedObjectId == A, "captured scene selection reaches snapshot");
        DirectorSnapshot consumer = EditorDirectorRuntime.Snapshot(); consumer.SelectedObjectId = B;
        Check(EditorDirectorRuntime.Snapshot().SelectedObjectId == A, "consumer snapshot mutation cannot change authoritative selected id");
        fake.Published.SelectedObjectId = B;
        Check(EditorDirectorRuntime.Snapshot().SelectedObjectId == A, "published source mutation has no effect before scene tick");
        int before = fake.Captures; Response response = Status();
        Check(response.Version == 2 && response.Ok && response.SelectedObjectId == A, "schema2 status serializes copied selected_object_id");
        Check(fake.Captures == before, "status serialization never captures engine state");
        EditorDirectorRuntime.Pump(owner, TickThread, 0.01f, fake);
        Check(EditorDirectorRuntime.Snapshot().SelectedObjectId == B && Status().SelectedObjectId == B, "next capture publishes changed selection");
        fake.Published.SelectedObjectId = null; EditorDirectorRuntime.Pump(owner, TickThread, 0.01f, fake);
        Check(EditorDirectorRuntime.Snapshot().SelectedObjectId == "" && Status().SelectedObjectId == "", "null scene selection normalizes to empty optional value");
        fake.Published.SelectedObjectId = new string('a', 80); EditorDirectorRuntime.Pump(owner, TickThread, 0.01f, fake);
        Check(EditorDirectorRuntime.Snapshot().SelectedObjectId.Length == 32, "published selection length is bounded");
        fake.Published.SelectedObjectId = A; EditorDirectorRuntime.Pump(owner, TickThread, 0.01f, fake);
        string revision = EditorDirectorRuntime.Snapshot().SceneRevision;
        EditorDirectorRuntime.Register(owner, "scene", TickThread, "token_b");
        Check(EditorDirectorRuntime.Snapshot().SelectedObjectId == "" && EditorDirectorRuntime.Snapshot().SceneRevision != revision, "same scene name new generation clears old selected id");
        fake.Published.SelectedObjectId = B; EditorDirectorRuntime.Pump(owner, TickThread, 0.01f, fake);
        Check(Status().SelectedObjectId == B, "new generation can publish its current selection");
        fake.Published = null; EditorDirectorRuntime.Pump(owner, TickThread, 0.01f, fake);
        Check(EditorDirectorRuntime.Snapshot().SelectedObjectId == "" && EditorDirectorRuntime.Snapshot().Objects.Length == 0, "empty capture clears selected id and objects together");
        EditorDirectorRuntime.Unregister(owner, "fixture disconnected");
        Check(EditorDirectorRuntime.Snapshot().SelectedObjectId == "" && Status().SelectedObjectId == "", "disconnect status contains no stale selected object");
        EditorDirectorRuntime.Shutdown();
        Check(EditorDirectorRuntime.Snapshot().SelectedObjectId == "", "shutdown selected state is empty");
        Console.WriteLine("DirectorSelection: " + _checks + " checks passed; pure production core/service, fake scene capture only.");
        return 0;
    }
}
