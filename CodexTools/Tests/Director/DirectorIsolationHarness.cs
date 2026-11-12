using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Threading;
using BannerlordAnimationRender;

// Compile only production pure Runtime/Service and this fake; no game or UI DLL.
internal static class DirectorIsolationHarness
{
    private const int TickThread = 123;
    private static int _checks;
    private static readonly List<object> Owners = new List<object>();
    private static void Check(bool condition, string label)
    {
        if (!condition) throw new InvalidOperationException("FAIL: " + label);
        _checks++;
        Console.WriteLine("PASS: " + label);
    }
    private static object Connect(string scene = "scene_a", int thread = TickThread)
    {
        foreach (object old in Owners) EditorDirectorRuntime.Unregister(old, "test owner cleanup");
        Owners.Clear();
        object owner = new object();
        Owners.Add(owner);
        EditorDirectorRuntime.Register(owner, scene, thread);
        return owner;
    }
    private static DirectorCommand Add(string asset = "test_prefab")
    { return new DirectorCommand { Action = "director_add_prefab", Asset = asset }; }
    private static string State(string id)
    {
        DirectorCommandStatus item = EditorDirectorRuntime.Snapshot().Commands.FirstOrDefault(x => x.Id == id);
        return item == null ? null : item.State;
    }
    [DataContract] private sealed class Response
    {
        [DataMember(Name = "schema_version")] public int Version { get; set; }
        [DataMember(Name = "ok")] public bool Ok { get; set; }
        [DataMember(Name = "state")] public string State { get; set; }
        [DataMember(Name = "command_id")] public string CommandId { get; set; }
        [DataMember(Name = "connected")] public bool Connected { get; set; }
        [DataMember(Name = "scene_name")] public string SceneName { get; set; }
        [DataMember(Name = "scene_revision")] public string SceneRevision { get; set; }
        [DataMember(Name = "commands")] public DirectorCommandStatus[] Commands { get; set; }
        [DataMember(Name = "resource_revision")] public string ResourceRevision { get; set; }
        [DataMember(Name = "resource_state")] public string ResourceState { get; set; }
        [DataMember(Name = "resource_message")] public string ResourceMessage { get; set; }
        [DataMember(Name = "resource_total")] public int ResourceTotal { get; set; }
        [DataMember(Name = "resource_scanned")] public int ResourceScanned { get; set; }
        [DataMember(Name = "resource_offset")] public int ResourceOffset { get; set; }
        [DataMember(Name = "resources")] public DirectorResourceInfo[] Resources { get; set; }
    }
    private static Response Request(string json)
    {
        string result = EditorDirectorService.Handle(json);
        using (var stream = new MemoryStream(Encoding.UTF8.GetBytes(result)))
            return (Response)new DataContractJsonSerializer(typeof(Response)).ReadObject(stream);
    }
    private sealed class Fake : IDirectorExecutor
    {
        internal int Executed, Advanced, Captured;
        internal float LastDt;
        internal readonly List<string> Assets = new List<string>();
        internal Action<DirectorCommand> OnExecute;
        internal Action OnAdvance, OnCapture;
        internal bool ThrowAdvance;
        internal DirectorPublishedState Published = new DirectorPublishedState {
            Objects = new[] { new DirectorObjectInfo { Id = new string('a', 32), Name = "original", Kind = "prefab", HasSkeleton = true, Owned = true } },
            CameraPlaying = true, SoundPlaying = true
        };
        public string Execute(DirectorCommand command)
        {
            Executed++; Assets.Add(command.Asset);
            if (OnExecute != null) OnExecute(command);
            if (command.Asset == "throw") throw new InvalidOperationException("synthetic execute failure");
            return "synthetic applied";
        }
        public void Advance(float dt)
        { Advanced++; LastDt = dt; if (OnAdvance != null) OnAdvance(); if (ThrowAdvance) throw new InvalidOperationException("synthetic advance failure"); }
        public DirectorPublishedState Capture() { Captured++; if (OnCapture != null) OnCapture(); return Published; }
        internal int Total { get { return Executed + Advanced + Captured; } }
    }
    private static DirectorResourceInfo Resource(string kind, string id, string name, string category = null)
    { return new DirectorResourceInfo { Kind = kind, Id = id, Name = name, Category = category }; }
    private static Fake CatalogFake()
    {
        var fake = new Fake();
        fake.Published.AnimationCatalog = EditorResourceCatalog.From(new[] {
            Resource("animation", "anim_z", "Zephyr"), Resource("animation", "anim_a", "alpha"), Resource("animation", "anim_b", "Beta")
        });
        fake.Published.CharacterCatalog = EditorResourceCatalog.From(new[] {
            Resource("character", "template_a", "Character A"), Resource("head", "head_a", "Helmet", "HeadArmor"),
            Resource("body", "body_a", "Tunic", "BodyArmor"), Resource("leg", "leg_a", "Boots", "LegArmor"),
            Resource("gloves", "gloves_a", "Gloves", "HandArmor"), Resource("cape", "cape_a", "Cape", "Cape"),
            Resource("weapon", "weapon_a", "Sword", "OneHandedWeapon")
        });
        fake.Published.PathCatalog = EditorResourceCatalog.From(new[] { Resource("path", "route_a", "Route A") });
        fake.Published.TargetAnimationCatalogs = new Dictionary<string, EditorResourceCatalog> {
            { new string('a', 32), EditorResourceCatalog.From(new[] { Resource("animation", "act_human_safe", "Human safe") }) }
        };
        return fake;
    }
    private static Response Resources(string kind, int offset = 0, int limit = 256, string search = null, string targetId = null)
    {
        string json = "{\"schema_version\":2,\"action\":\"director_resources\",\"resource_kind\":\"" + kind + "\",\"offset\":" + offset + ",\"limit\":" + limit;
        if (search != null) json += ",\"search\":\"" + search + "\"";
        if (targetId != null) json += ",\"target_id\":\"" + targetId + "\"";
        return Request(json + "}");
    }
    private static bool NoPublishedCatalog(string state)
    {
        foreach (string kind in new[] { "animation", "character", "head", "path" })
        {
            Response response = Resources(kind);
            if (!response.Ok || response.ResourceState != state || response.Resources == null || response.Resources.Length != 0 || !string.IsNullOrEmpty(response.ResourceRevision)) return false;
        }
        return true;
    }
    private static DirectorCommand Route(DirectorRouteStep[] steps = null)
    {
        return new DirectorCommand { Action = "director_play_route", TargetId = new string('a', 32), Path = "route_a",
            Steps = steps ?? new[] { new DirectorRouteStep { EndPercent = 50, Duration = 2, Animation = "anim_walk", Loop = false } } };
    }
    private static void ResourceChecks()
    {
        object owner = Connect(); Fake fake = CatalogFake();
        Check(NoPublishedCatalog("loading") && fake.Total == 0, "resources wait for scene publication without calling executor");
        EditorDirectorRuntime.Pump(owner, TickThread, 0.02f, fake);
        int before = fake.Total;
        Response all = Resources("animation");
        Check(all.Ok && all.State == "catalog" && all.ResourceState == "ready" && all.ResourceTotal == 3 && all.ResourceScanned == 3 && all.Resources.Length == 3 && all.ResourceRevision == fake.Published.AnimationCatalog.Revision,
            "animation catalog JSON publishes revision progress and resource DTOs");
        Check(!string.IsNullOrEmpty(all.SceneRevision) && all.SceneRevision == Request("{\"schema_version\":2,\"action\":\"director_status\"}").SceneRevision && all.SceneName == "scene_a",
            "resource payload has consistent status scene metadata and generation");
        Response page = Resources("animation", 1, 1);
        Check(page.ResourceOffset == 1 && page.ResourceTotal == 3 && page.Resources.Length == 1 && page.Resources[0].Id == "anim_b", "JSON resources apply requested offset and limit after sorting");
        Response search = Resources("animation", 0, 256, "ALPHA");
        Check(search.ResourceTotal == 1 && search.Resources.Single().Id == "anim_a", "JSON resources search current published display names");
        Response defaultLimit = Request("{\"schema_version\":2,\"action\":\"director_resources\",\"resource_kind\":\"animation\"}");
        Check(defaultLimit.Ok && defaultLimit.Resources.Length == 3, "omitted resource limit uses bounded default page");
        Check(Resources("animation", 99, 1).Resources.Length == 0 && Resources("animation", 99, 1).ResourceTotal == 3, "resource page beyond matches remains empty with consistent total");
        Check(Resources("character").Resources.Single().Id == "template_a" && Resources("head", 0, 256, "headarmor").Resources.Single().Id == "head_a", "character catalog separates templates and equipment categories");
        Check(new[] { "body", "leg", "gloves", "cape", "weapon" }.All(kind => Resources(kind).Resources.Length == 1), "all supported equipment kinds are read from published catalog");
        Check(Resources("path").Resources.Single().Id == "route_a", "native Path names use separate published path catalog");
        Check(fake.Total == before && fake.Executed == 0, "catalog polling and filtering never Execute Advance or Capture");
        DirectorResourcePage raw = EditorDirectorRuntime.ReadResources("animation", 0, 1, null);
        raw.Resources[0].Id = "tampered"; raw.Resources[0].Name = "tampered";
        Check(Resources("animation", 0, 1).Resources[0].Id == "anim_a", "resource pages own nested DTO copies");
        fake.Published.AnimationCatalog = EditorResourceCatalog.From(new[] { Resource("animation", "unpublished", "Unpublished") });
        Check(Resources("animation").Resources.Length == 3 && fake.Total == before, "uncaptured executor catalog replacement cannot change UI publication");
        foreach (string invalid in new[] { "", "equipment", "mesh", "Animation", "unknown" })
            Check(!Resources(invalid).Ok && fake.Total == before, "invalid resource kind rejected without executor " + invalid);
        foreach (int offset in new[] { -1, EditorResourceCatalog.ResourceLimit + 1 })
            Check(!Resources("animation", offset, 1).Ok && fake.Total == before, "invalid catalog offset rejected " + offset);
        foreach (int limit in new[] { 0, -1, EditorResourceCatalog.PageLimit + 1 })
            Check(!Resources("animation", 0, limit).Ok && fake.Total == before, "invalid catalog page limit rejected " + limit);
        Check(!Resources("animation", 0, 1, new string('x', 257)).Ok && fake.Total == before, "oversized catalog search rejected without executor");

        fake.Published.AnimationCatalog = EditorResourceCatalog.Loading(100, 64);
        EditorDirectorRuntime.Pump(owner, TickThread, 0.02f, fake);
        Response loading = Resources("animation");
        Check(loading.Ok && loading.ResourceState == "loading" && loading.ResourceTotal == 100 && loading.ResourceScanned == 64 && loading.Resources.Length == 0, "catalog reading progress uses native scan total and never exposes partial entries");
        fake.Published.AnimationCatalog = EditorResourceCatalog.Failed("synthetic catalog failure", 100, 64);
        EditorDirectorRuntime.Pump(owner, TickThread, 0.02f, fake);
        Response failure = Resources("animation");
        Check(failure.Ok && failure.ResourceState == "failed" && failure.ResourceTotal == 100 && failure.ResourceScanned == 64 && failure.ResourceMessage.Contains("synthetic catalog failure") && failure.Resources.Length == 0, "catalog failure is a readable state with original scan total and no usable entries");

        owner = Connect(); fake = CatalogFake(); EditorDirectorRuntime.Pump(owner, TickThread, 0.02f, fake);
        string oldRevision = Resources("animation").ResourceRevision;
        EditorDirectorRuntime.Register(owner, "new_scene", TickThread);
        Check(NoPublishedCatalog("loading") && Resources("animation").ResourceRevision != oldRevision, "changing scene removes every old catalog before new tick");
        fake = CatalogFake(); EditorDirectorRuntime.Register(owner, "new_scene", TickThread, "pointer_1");
        EditorDirectorRuntime.Pump(owner, TickThread, 0.02f, fake);
        string oldSceneRevision = Resources("animation").SceneRevision;
        EditorDirectorRuntime.Register(owner, "new_scene", TickThread, "pointer_2");
        Response replaced = Resources("animation");
        Check(NoPublishedCatalog("loading") && replaced.SceneName == "new_scene" && replaced.SceneRevision != oldSceneRevision && replaced.SceneRevision == Request("{\"schema_version\":2,\"action\":\"director_status\"}").SceneRevision,
            "same name replacement scene cannot read old native identity catalogs and changes generation");

        owner = Connect(); fake = CatalogFake(); EditorDirectorRuntime.Pump(owner, TickThread, 0.02f, fake);
        object second = new object(); Owners.Add(second); EditorDirectorRuntime.Register(second, "other", TickThread);
        Check(NoPublishedCatalog("disconnected"), "ambiguous multiple scene scripts expose no catalog");
        EditorDirectorRuntime.Unregister(second, "test removed second");
        Check(NoPublishedCatalog("loading"), "returning to one scene script cannot resurrect old catalogs");
        EditorDirectorRuntime.Pump(owner, TickThread, 0.02f, fake);
        EditorDirectorRuntime.Unregister(owner, "test scene removed");
        Check(NoPublishedCatalog("disconnected"), "removed scene publishes no previous resource pages");

        owner = Connect(); fake = CatalogFake();
        fake.OnCapture = () => EditorDirectorRuntime.Unregister(owner, "removed during catalog Capture");
        Check(!EditorDirectorRuntime.Pump(owner, TickThread, 0.02f, fake) && NoPublishedCatalog("disconnected"), "stale Capture cannot publish catalog after lease removal");
        owner = Connect(); fake = CatalogFake(); EditorDirectorRuntime.Pump(owner, TickThread, 0.02f, fake);
        int calls = fake.Total;
        Check(!EditorDirectorRuntime.Pump(owner, TickThread + 1, 0.02f, fake) && fake.Total == calls && NoPublishedCatalog("disconnected"), "wrong tick thread revokes published catalog without executor call");
    }
    private static void CharacterRouteChecks()
    {
        object owner = Connect(); Fake fake = new Fake();
        var equipment = new[] { "head_a", "body_a", "leg_a", "gloves_a", "cape_a", "weapon_a", "", null, "" };
        var create = new DirectorCommand { Action = "director_create_character", Asset = "template_a", Equipment = equipment };
        var steps = new[] { new DirectorRouteStep { EndPercent = 50, Duration = 2, Animation = "anim_walk", Loop = false } };
        DirectorCommand route = Route(steps);
        DirectorEnqueueResult createQueued = EditorDirectorRuntime.Enqueue(create), routeQueued = EditorDirectorRuntime.Enqueue(route);
        equipment[0] = "mutated_head"; create.Asset = "mutated_template";
        steps[0].EndPercent = 99; steps[0].Duration = 120; steps[0].Animation = "mutated_anim"; steps[0].Loop = true;
        route.Path = "mutated_path"; route.Steps = new[] { new DirectorRouteStep() };
        DirectorCommand seenCreate = null, seenRoute = null;
        fake.OnExecute = command => { if (command.Action == "director_create_character") seenCreate = command; if (command.Action == "director_play_route") seenRoute = command; };
        Check(createQueued.Accepted && routeQueued.Accepted && fake.Total == 0, "character and route commands queue values without engine execution");
        EditorDirectorRuntime.Pump(owner, TickThread, 0.02f, fake);
        Check(seenCreate != null && seenCreate.Asset == "template_a" && seenCreate.Equipment[0] == "head_a" && seenCreate.Equipment.Length == 9,
            "queued character owns its equipment array and template id");
        Check(seenRoute != null && seenRoute.Path == "route_a" && seenRoute.Steps.Length == 1 && seenRoute.Steps[0].EndPercent == 50 && seenRoute.Steps[0].Duration == 2 && seenRoute.Steps[0].Animation == "anim_walk" && !seenRoute.Steps[0].Loop,
            "queued route owns mutable step objects array and path id");
        Check(State(createQueued.Id) == "applied" && State(routeQueued.Id) == "applied", "character route queue uses existing tick outcome history");

        owner = Connect(); fake = new Fake();
        foreach (int slots in new[] { 0, 8, 10 })
            Check(!EditorDirectorRuntime.Enqueue(new DirectorCommand { Action = "director_create_character", Asset = "template_a", Equipment = new string[slots] }).Accepted, "character rejects incorrect equipment slot count " + slots);
        foreach (string asset in new[] { "", "bad\nasset", new string('x', 257), " leading" })
            Check(!EditorDirectorRuntime.Enqueue(new DirectorCommand { Action = "director_create_character", Asset = asset }).Accepted, "character rejects malformed template id length " + asset.Length);
        var invalidEquipment = new string[9]; invalidEquipment[2] = "bad\0equipment";
        Check(!EditorDirectorRuntime.Enqueue(new DirectorCommand { Action = "director_create_character", Asset = "template_a", Equipment = invalidEquipment }).Accepted, "character rejects control character equipment id");
        invalidEquipment[2] = new string('x', 257);
        Check(!EditorDirectorRuntime.Enqueue(new DirectorCommand { Action = "director_create_character", Asset = "template_a", Equipment = invalidEquipment }).Accepted, "character rejects oversized equipment id");
        DirectorCommand invalidTarget = Route(); invalidTarget.TargetId = "untracked";
        Check(!EditorDirectorRuntime.Enqueue(invalidTarget).Accepted, "route rejects nonlogical target id");
        DirectorCommand invalidPath = Route(); invalidPath.Path = "bad\npath";
        Check(!EditorDirectorRuntime.Enqueue(invalidPath).Accepted, "route rejects malformed native path name");
        DirectorCommand missingSteps = Route(); missingSteps.Steps = null;
        Check(!EditorDirectorRuntime.Enqueue(missingSteps).Accepted, "route rejects absent step plan");
        Check(!EditorDirectorRuntime.Enqueue(Route(new DirectorRouteStep[0])).Accepted, "route rejects empty step plan");
        foreach (float invalid in new[] { float.NaN, float.PositiveInfinity, -2f, 101f })
            Check(!EditorDirectorRuntime.Enqueue(Route(new[] { new DirectorRouteStep { EndPercent = invalid, Duration = 1 } })).Accepted, "route rejects invalid endpoint " + invalid);
        foreach (float invalid in new[] { float.NaN, float.PositiveInfinity, 0f, 121f })
            Check(!EditorDirectorRuntime.Enqueue(Route(new[] { new DirectorRouteStep { EndPercent = 50, Duration = invalid } })).Accepted, "route rejects invalid duration " + invalid);
        var overflow = new List<DirectorRouteStep>();
        for (int i = 0; i < 65; i++) overflow.Add(new DirectorRouteStep());
        Check(!EditorDirectorRuntime.Enqueue(Route(overflow.ToArray())).Accepted, "route rejects step count overflow through runtime validation");
        overflow.Clear(); for (int i = 0; i < 31; i++) overflow.Add(new DirectorRouteStep { EndPercent = 100, Duration = 120 });
        Check(!EditorDirectorRuntime.Enqueue(Route(overflow.ToArray())).Accepted, "route rejects total duration overflow through runtime validation");
        Check(!EditorDirectorRuntime.Enqueue(Route(new[] { new DirectorRouteStep { Animation = "bad\nanim" } })).Accepted, "route rejects embedded control characters in animation id");
        Check(!EditorDirectorRuntime.Enqueue(new DirectorCommand { Action = "director_create_actor", Asset = "template_a" }).Accepted && !EditorDirectorRuntime.Enqueue(new DirectorCommand { Action = "director_route_play" }).Accepted,
            "unknown character and route command names are rejected");
        Check(fake.Total == 0, "character and route validation never calls executor");

        Response createJson = Request("{\"schema_version\":2,\"action\":\"director_create_character\",\"asset\":\"template_a\",\"equipment\":[\"head_a\",\"body_a\",\"leg_a\",\"gloves_a\",\"cape_a\",\"weapon_a\",\"\",null,\"\"]}");
        Response routeJson = Request("{\"schema_version\":2,\"action\":\"director_play_route\",\"target_id\":\"" + new string('a', 32) + "\",\"path\":\"route_a\",\"steps\":[{\"end_percent\":75,\"duration\":2,\"animation\":\"anim_walk\"},{\"end_percent\":-1,\"duration\":1,\"animation\":\"\",\"loop\":false}]}");
        Check(createJson.Ok && createJson.State == "queued" && routeJson.Ok && routeJson.State == "queued" && fake.Total == 0, "JSON character equipment and native route plans remain queued until tick");
        seenCreate = seenRoute = null;
        fake.OnExecute = command => { if (command.Action == "director_create_character") seenCreate = command; if (command.Action == "director_play_route") seenRoute = command; };
        EditorDirectorRuntime.Pump(owner, TickThread, 0.02f, fake);
        Check(seenCreate != null && seenCreate.Equipment.Length == 9 && seenCreate.Equipment[5] == "weapon_a", "JSON character equipment slots survive service runtime transport");
        Check(seenRoute != null && seenRoute.Steps.Length == 2 && seenRoute.Steps[0].EndPercent == 75 && seenRoute.Steps[0].Loop && !seenRoute.Steps[1].Loop && seenRoute.Steps[1].EndPercent == -1,
            "JSON route supports stationary steps and correct omitted explicit loop flags");
        int before = fake.Total;
        Check(!Request("{\"schema_version\":2,\"action\":\"director_create_character\",\"asset\":\"template_a\",\"equipment\":[\"head_a\"]}").Ok && !Request("{\"schema_version\":2,\"action\":\"director_play_route\",\"path\":\"route_a\",\"steps\":[]}").Ok && fake.Total == before,
            "invalid JSON character and route plans fail without touching executor");
    }
    private static void TargetCatalogChecks()
    {
        string targetId = new string('a', 32);
        object owner = Connect(); Fake fake = CatalogFake();
        fake.Published.Objects[0].Kind = "character";
        fake.Published.AnimationCatalog = EditorResourceCatalog.From(new[] {
            Resource("animation", "act_human_safe", "Human safe"), Resource("animation", "act_bird", "Bird")
        });
        EditorDirectorRuntime.Pump(owner, TickThread, 0.02f, fake);
        int before = fake.Total;
        Response target = Resources("animation", targetId: targetId);
        Check(target.Ok && target.ResourceState == "ready" && target.ResourceTotal == 1 && target.Resources.Length == 1 && target.Resources[0].Id == "act_human_safe",
            "selected human target catalog excludes global bird animation");
        Check(Resources("animation").ResourceTotal == 2 && Resources("animation").Resources.Any(x => x.Id == "act_bird"),
            "animation query without target preserves complete global resource catalog");
        Check(Resources("animation", search: "bird", targetId: targetId).ResourceTotal == 0 && Resources("animation", search: "human", targetId: targetId).Resources.Single().Id == "act_human_safe",
            "target-specific catalog filtering occurs before query search");
        Check(target.SceneRevision == Request("{\"schema_version\":2,\"action\":\"director_status\"}").SceneRevision && fake.Total == before,
            "target-specific resource query is pure and keeps coherent scene generation");
        foreach (string invalid in new[] { "untracked", new string('A', 32), new string('g', 32), new string('a', 31), new string('a', 33) })
            Check(!Resources("animation", targetId: invalid).Ok && fake.Total == before, "invalid target id syntax rejected without executor length " + invalid.Length);

        Dictionary<string, EditorResourceCatalog> source = fake.Published.TargetAnimationCatalogs;
        source[targetId] = EditorResourceCatalog.From(new[] { Resource("animation", "act_bird", "Bird") });
        source.Clear();
        Check(Resources("animation", targetId: targetId).Resources.Single().Id == "act_human_safe" && fake.Total == before,
            "runtime owns target catalog dictionary copy after Capture");
        fake.Published.TargetAnimationCatalogs = new Dictionary<string, EditorResourceCatalog> {
            { targetId, EditorResourceCatalog.From(new[] { Resource("animation", "act_human_other", "Other human") }) }
        };
        Check(Resources("animation", targetId: targetId).Resources.Single().Id == "act_human_safe", "unpublished target dictionary replacement does not change current UI catalog");
        EditorDirectorRuntime.Pump(owner, TickThread, 0.02f, fake);
        Check(Resources("animation", targetId: targetId).Resources.Single().Id == "act_human_other", "next authorized Capture publishes changed target catalog");
        string revision = Resources("animation", targetId: targetId).SceneRevision;
        EditorDirectorRuntime.Register(owner, "replacement_scene", TickThread);
        Response replacement = Resources("animation", targetId: targetId);
        Check(replacement.Ok && replacement.ResourceState == "failed" && replacement.Resources.Length == 0 && replacement.SceneRevision != revision,
            "scene replacement cannot read previous target animation dictionary");

        owner = Connect(); fake = CatalogFake(); EditorDirectorRuntime.Register(owner, "scene_a", TickThread, "target_scene_1");
        EditorDirectorRuntime.Pump(owner, TickThread, 0.02f, fake);
        revision = Resources("animation", targetId: targetId).SceneRevision;
        EditorDirectorRuntime.Register(owner, "scene_a", TickThread, "target_scene_2");
        Response sameName = Resources("animation", targetId: targetId);
        Check(sameName.Resources.Length == 0 && sameName.ResourceState == "failed" && sameName.SceneRevision != revision,
            "same name new scene token clears old target catalog generation");

        owner = Connect(); fake = CatalogFake(); EditorDirectorRuntime.Pump(owner, TickThread, 0.02f, fake);
        object second = new object(); Owners.Add(second); EditorDirectorRuntime.Register(second, "ambiguous", TickThread);
        Check(Resources("animation", targetId: targetId).ResourceState == "disconnected" && Resources("animation", targetId: targetId).Resources.Length == 0,
            "multiple controllers cannot read prior target animation dictionary");
        EditorDirectorRuntime.Unregister(second, "removed ambiguous target script");
        Check(Resources("animation", targetId: targetId).ResourceState == "failed" && Resources("animation", targetId: targetId).Resources.Length == 0,
            "unique controller after ambiguity cannot resurrect target catalog");
        EditorDirectorRuntime.Pump(owner, TickThread, 0.02f, fake);
        EditorDirectorRuntime.Unregister(owner, "removed target scene");
        Check(Resources("animation", targetId: targetId).ResourceState == "disconnected" && Resources("animation", targetId: targetId).Resources.Length == 0,
            "removed scene cannot read target animation dictionary");
    }
    private static void TargetMissingCatalogChecks()
    {
        string targetId = new string('a', 32), missingId = new string('b', 32);
        object owner = Connect(); Fake fake = CatalogFake();
        fake.Published.Objects[0].Kind = "character";
        fake.Published.AnimationCatalog = EditorResourceCatalog.From(new[] {
            Resource("animation", "act_human_safe", "Human safe"), Resource("animation", "act_bird", "Bird")
        });
        EditorDirectorRuntime.Pump(owner, TickThread, 0.02f, fake);
        int before = fake.Total;
        Response missing = Resources("animation", targetId: missingId);
        Check(missing.Ok && missing.Connected && missing.ResourceState == "failed" && missing.Resources.Length == 0 && missing.ResourceTotal == 0 && string.IsNullOrEmpty(missing.ResourceRevision),
            "valid logical id absent from current scene fails with empty target catalog");
        Check(missing.SceneRevision == Request("{\"schema_version\":2,\"action\":\"director_status\"}").SceneRevision && fake.Total == before,
            "missing target failure has current scene metadata and never calls executor");

        fake.Published.TargetAnimationCatalogs.Clear();
        EditorDirectorRuntime.Pump(owner, TickThread, 0.02f, fake);
        before = fake.Total;
        Response pending = Resources("animation", targetId: targetId);
        Check(pending.Ok && pending.ResourceState == "loading" && pending.Resources.Length == 0 && pending.ResourceTotal == 0 && string.IsNullOrEmpty(pending.ResourceRevision) && fake.Total == before,
            "known character waits for its target catalog without falling back to bird animations");
        Check(Resources("animation").ResourceTotal == 2 && Resources("animation").Resources.Any(x => x.Id == "act_bird") && fake.Total == before,
            "pending character catalog preserves separate read-only global directory");
        fake.Published.TargetAnimationCatalogs[targetId] = EditorResourceCatalog.From(new[] { Resource("animation", "act_human_safe", "Human safe") });
        Check(Resources("animation", targetId: targetId).ResourceState == "loading" && Resources("animation", targetId: targetId).Resources.Length == 0 && fake.Total == before,
            "uncaptured target dictionary addition cannot end character loading state");
        EditorDirectorRuntime.Pump(owner, TickThread, 0.02f, fake);
        Check(Resources("animation", targetId: targetId).ResourceState == "ready" && Resources("animation", targetId: targetId).Resources.Single().Id == "act_human_safe",
            "next authorized Capture transitions known character from loading to safe catalog");

        fake.Published.TargetAnimationCatalogs = null;
        EditorDirectorRuntime.Pump(owner, TickThread, 0.02f, fake);
        Check(Resources("animation", targetId: targetId).ResourceState == "loading" && Resources("animation", targetId: targetId).Resources.Length == 0,
            "missing published target dictionary remains empty loading for known character");
        fake.Published.Objects[0].Kind = "prefab";
        fake.Published.TargetAnimationCatalogs = new Dictionary<string, EditorResourceCatalog>();
        EditorDirectorRuntime.Pump(owner, TickThread, 0.02f, fake);
        before = fake.Total;
        Response ordinary = Resources("animation", targetId: targetId);
        Check(ordinary.ResourceState == "ready" && ordinary.ResourceTotal == 2 && ordinary.Resources.Any(x => x.Id == "act_bird") && fake.Total == before,
            "known ordinary object may read global animation catalog without executor access");

        fake.Published.TargetAnimationCatalogs[targetId] = EditorResourceCatalog.From(new[] { Resource("animation", "act_human_safe", "Human safe") });
        fake.Published.Objects = new DirectorObjectInfo[0];
        EditorDirectorRuntime.Pump(owner, TickThread, 0.02f, fake);
        before = fake.Total;
        Response removed = Resources("animation", targetId: targetId);
        Check(removed.ResourceState == "failed" && removed.Resources.Length == 0 && removed.ResourceTotal == 0 && fake.Total == before,
            "removed target is rejected even when captured dictionary still contains its old catalog");
    }
    public static int Main()
    {
        try
        {
            Check(!EditorDirectorRuntime.Snapshot().Connected, "zero owners is disconnected");
            Check(!EditorDirectorRuntime.Enqueue(Add()).Accepted, "zero owners rejects commands");
            Fake none = new Fake();
            Check(!EditorDirectorRuntime.Pump(new object(), TickThread, 0.02f, none) && none.Total == 0, "unregistered Pump cannot touch executor");

            object owner = Connect(); Fake fake = new Fake();
            Response status = Request("{\"schema_version\":2,\"action\":\"director_status\"}");
            Check(status.Ok && status.Connected && status.State == "snapshot" && fake.Total == 0, "UI status is a pure published snapshot");
            Response queued = Request("{\"schema_version\":2,\"action\":\"director_add_prefab\",\"asset\":\"模型_测试\"}");
            Check(queued.Ok && queued.State == "queued" && EditorDirectorRuntime.ValidId(queued.CommandId), "Unicode UI request returns queued command identity");
            Check(fake.Total == 0 && State(queued.CommandId) == "queued", "UI acceptance does not execute or capture engine state");
            Check(EditorDirectorRuntime.Pump(owner, TickThread, 0.02f, fake), "registered owner tick applies queued work");
            Check(fake.Executed == 1 && fake.Assets[0] == "模型_测试" && State(queued.CommandId) == "applied", "queued becomes applied only after tick");
            EditorDirectorRuntime.Pump(owner, TickThread, 0.02f, fake);
            Check(fake.Executed == 1, "second tick never replays completed command");

            owner = Connect(); fake = new Fake(); DirectorCommand input = Add("before");
            DirectorEnqueueResult cloned = EditorDirectorRuntime.Enqueue(input); input.Asset = "after"; input.Action = "director_clear";
            EditorDirectorRuntime.Pump(owner, TickThread, 0.02f, fake);
            Check(fake.Assets.Single() == "before", "enqueue clones mutable caller command");
            DirectorSnapshot snapshot = EditorDirectorRuntime.Snapshot(); snapshot.Objects[0].Name = "tampered"; snapshot.Objects[0].HasSkeleton = false; snapshot.Objects[0].Owned = false;
            snapshot.Commands[0].State = "tampered"; snapshot.SceneName = "tampered";
            Check(EditorDirectorRuntime.Snapshot().Objects[0].Name == "original" && EditorDirectorRuntime.Snapshot().Objects[0].HasSkeleton && EditorDirectorRuntime.Snapshot().Objects[0].Owned, "snapshot copies nested object and ownership values");
            Check(State(cloned.Id) == "applied" && EditorDirectorRuntime.Snapshot().SceneName == "scene_a", "snapshot copies history and scene values");
            fake.Published.Objects[0].Name = "mutated_after_capture";
            Check(EditorDirectorRuntime.Snapshot().Objects[0].Name == "original", "runtime owns a copy of executor Capture result");

            owner = Connect(); fake = new Fake(); DirectorEnqueueResult duplicate = EditorDirectorRuntime.Enqueue(Add());
            EditorDirectorRuntime.Register(owner, "scene_a", TickThread);
            Check(EditorDirectorRuntime.Snapshot().Connected, "identical owner registration is idempotent");
            EditorDirectorRuntime.Pump(owner, TickThread, 0.02f, fake);
            Check(fake.Executed == 1 && State(duplicate.Id) == "applied", "identical registration preserves valid pending command");

            owner = Connect(); fake = new Fake(); DirectorEnqueueResult changed = EditorDirectorRuntime.Enqueue(Add("old_scene"));
            EditorDirectorRuntime.Register(owner, "scene_b", TickThread);
            Check(EditorDirectorRuntime.Snapshot().SceneName == "scene_b" && State(changed.Id) == "failed", "reused owner changing scene invalidates lease and updates snapshot");
            EditorDirectorRuntime.Pump(owner, TickThread, 0.02f, fake);
            Check(fake.Executed == 0, "old scene command is never applied to a reused new-scene owner");

            owner = Connect(); fake = new Fake(); EditorDirectorRuntime.Register(owner, "scene_a", TickThread, "pointer_1");
            DirectorEnqueueResult tokenChanged = EditorDirectorRuntime.Enqueue(Add("old_pointer"));
            EditorDirectorRuntime.Register(owner, "scene_a", TickThread, "pointer_2");
            Check(State(tokenChanged.Id) == "failed", "same-named scene changing native identity invalidates old lease");
            EditorDirectorRuntime.Pump(owner, TickThread, 0.02f, fake);
            Check(fake.Executed == 0, "same-named replacement scene cannot receive old native-identity command");

            owner = Connect(); fake = new Fake(); DirectorEnqueueResult threadChanged = EditorDirectorRuntime.Enqueue(Add());
            EditorDirectorRuntime.Register(owner, "scene_a", TickThread + 1);
            Check(State(threadChanged.Id) == "failed", "same owner changing thread invalidates pending lease");
            Check(!EditorDirectorRuntime.Pump(owner, TickThread, 0.02f, fake) && fake.Total == 0, "old thread cannot execute after registration thread changes");

            owner = Connect(); fake = new Fake(); DirectorEnqueueResult old = EditorDirectorRuntime.Enqueue(Add());
            object second = new object(); Owners.Add(second); EditorDirectorRuntime.Register(second, "scene_other", TickThread);
            Check(!EditorDirectorRuntime.Snapshot().Connected && !EditorDirectorRuntime.Enqueue(Add()).Accepted, "two controllers reject new work");
            Check(!EditorDirectorRuntime.Pump(owner, TickThread, 0.02f, fake) && !EditorDirectorRuntime.Pump(second, TickThread, 0.02f, fake) && fake.Total == 0, "neither ambiguous controller can execute or capture");
            EditorDirectorRuntime.Unregister(second, "removed second");
            EditorDirectorRuntime.Pump(owner, TickThread, 0.02f, fake);
            Check(fake.Executed == 0 && State(old.Id) == "failed", "returning to one controller never restores old ambiguous lease");
            Check(EditorDirectorRuntime.Enqueue(Add("new")).Accepted, "unique remaining owner accepts fresh work");

            owner = Connect(); fake = new Fake(); DirectorEnqueueResult removed = EditorDirectorRuntime.Enqueue(Add());
            EditorDirectorRuntime.Unregister(owner, "scene removed");
            object replacement = new object(); Owners.Add(replacement); EditorDirectorRuntime.Register(replacement, "replacement", TickThread);
            EditorDirectorRuntime.Pump(replacement, TickThread, 0.02f, fake);
            Check(fake.Executed == 0 && State(removed.Id) == "failed", "replacement scene cannot consume removed owner's commands");
            Check(!EditorDirectorRuntime.Pump(owner, TickThread, 0.02f, fake), "removed owner cannot tick replacement scene");
            int previous = fake.Total;
            Check(!EditorDirectorRuntime.Pump(replacement, TickThread + 1, 0.02f, fake) && fake.Total == previous, "wrong thread performs no executor operation");

            owner = Connect(); fake = new Fake();
            bool acceptedSlots = true;
            for (int i = 0; i < EditorDirectorRuntime.QueueLimit; i++) acceptedSlots &= EditorDirectorRuntime.Enqueue(Add("ordered_" + i)).Accepted;
            Check(acceptedSlots, "bounded queue accepts every configured slot");
            Check(!EditorDirectorRuntime.Enqueue(Add("overflow")).Accepted && fake.Total == 0, "queue capacity rejects overflow without execution");
            EditorDirectorRuntime.Pump(owner, TickThread, 0.02f, fake);
            Check(fake.Executed == EditorDirectorRuntime.CommandsPerTick, "one tick executes only the bounded command budget");
            for (int i = 1; i < EditorDirectorRuntime.QueueLimit / EditorDirectorRuntime.CommandsPerTick; i++) EditorDirectorRuntime.Pump(owner, TickThread, 0.02f, fake);
            Check(fake.Executed == EditorDirectorRuntime.QueueLimit && fake.Assets.Select((x, i) => x == "ordered_" + i).All(x => x), "bounded queue drains in FIFO order exactly once");
            Check(EditorDirectorRuntime.Snapshot().Commands.Length <= EditorDirectorRuntime.HistoryLimit, "published command history stays bounded");

            owner = Connect(); fake = new Fake();
            Check(!EditorDirectorRuntime.Enqueue(new DirectorCommand { Action = "director_add_metamesh", Asset = "asset" }).Accepted, "unimplemented asset kind is not reinterpreted as prefab");
            Check(!EditorDirectorRuntime.Enqueue(Add("bad\nasset")).Accepted, "control characters in asset identifiers are rejected");
            Check(!EditorDirectorRuntime.Enqueue(new DirectorCommand { Action = "director_play_animation", Asset = "anim", TargetId = "other", Speed = 1 }).Accepted, "animation target must use owned logical ID syntax");
            foreach (float invalid in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity, 0f, 11f })
                Check(!EditorDirectorRuntime.Enqueue(new DirectorCommand { Action = "director_play_animation", Asset = "anim", TargetId = new string('a', 32), Speed = invalid }).Accepted, "animation speed rejects " + invalid);
            foreach (float invalid in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity, 1001f })
                Check(!EditorDirectorRuntime.Enqueue(new DirectorCommand { Action = "director_camera_play", Dx = invalid, Duration = 1 }).Accepted, "camera displacement rejects " + invalid);
            Check(!EditorDirectorRuntime.Enqueue(new DirectorCommand { Action = "director_camera_play", Duration = 0 }).Accepted, "zero-duration camera movement is rejected");
            Check(!Request("{\"schema_version\":1,\"action\":\"director_clear\"}").Ok && !Request("broken json").Ok, "invalid schema and JSON become business errors");
            Check(!Request(new string('x', EditorDirectorService.MaxRequestChars + 1)).Ok && fake.Total == 0, "oversized UI request never calls executor");
            DirectorEnqueueResult loop = EditorDirectorRuntime.Enqueue(new DirectorCommand { Action = "director_play_animation", Asset = "anim", TargetId = new string('a', 32), Speed = 1, Loop = false });
            bool observedLoop = true; fake.OnExecute = x => observedLoop = x.Loop;
            EditorDirectorRuntime.Pump(owner, TickThread, 0.02f, fake);
            Check(loop.Accepted && !observedLoop, "explicit nonloop flag survives queue value copy");

            owner = Connect(); fake = new Fake();
            foreach (float dt in new[] { float.NaN, float.PositiveInfinity, -1f })
            { EditorDirectorRuntime.Pump(owner, TickThread, dt, fake); Check(fake.LastDt == 0, "invalid tick dt becomes zero " + dt); }
            EditorDirectorRuntime.Pump(owner, TickThread, 2f, fake);
            Check(fake.LastDt > 0 && fake.LastDt <= 0.1f, "large dt remains within declared preview clock bound");
            DirectorEnqueueResult failed = EditorDirectorRuntime.Enqueue(Add("throw"));
            DirectorEnqueueResult following = EditorDirectorRuntime.Enqueue(Add("following"));
            EditorDirectorRuntime.Pump(owner, TickThread, 0.02f, fake);
            Check(State(failed.Id) == "failed" && State(following.Id) == "applied", "one executor failure is captured without replay or hiding subsequent result");

            owner = Connect(); fake = new Fake();
            fake.OnExecute = x => EditorDirectorRuntime.Unregister(owner, "owner removed during execute");
            EditorDirectorRuntime.Enqueue(Add());
            Check(!EditorDirectorRuntime.Pump(owner, TickThread, 0.02f, fake) && fake.Executed == 1 && fake.Advanced == 0 && fake.Captured == 0, "lease revoked during Execute blocks later Advance/Capture");

            owner = Connect(); fake = new Fake(); fake.OnAdvance = () => EditorDirectorRuntime.Unregister(owner, "owner removed during Advance");
            Check(!EditorDirectorRuntime.Pump(owner, TickThread, 0.02f, fake) && fake.Advanced == 1 && fake.Captured == 0, "lease revoked during Advance blocks Capture");
            owner = Connect(); fake = new Fake(); fake.Published.Objects[0].Name = "stale_capture";
            fake.OnCapture = () => EditorDirectorRuntime.Unregister(owner, "owner removed during Capture");
            Check(!EditorDirectorRuntime.Pump(owner, TickThread, 0.02f, fake), "lease revoked during Capture prevents snapshot publication");
            Check(!EditorDirectorRuntime.Snapshot().Connected && EditorDirectorRuntime.Snapshot().Objects.Length == 0, "stale Capture cannot overwrite disconnected state");

            owner = Connect(); fake = new Fake { ThrowAdvance = true };
            var pendingIds = new List<string>();
            for (int i = 0; i < EditorDirectorRuntime.CommandsPerTick + 1; i++) pendingIds.Add(EditorDirectorRuntime.Enqueue(Add()).Id);
            Check(!EditorDirectorRuntime.Pump(owner, TickThread, 0.02f, fake), "Advance exception is contained in Pump");
            Check(State(pendingIds.Last()) == "failed" && !EditorDirectorRuntime.Snapshot().Connected, "Advance failure revokes remaining queue and published readiness");

            ResourceChecks();
            CharacterRouteChecks();
            TargetCatalogChecks();
            TargetMissingCatalogChecks();

            // Shutdown must wait for an already-authorized command to finish,
            // then prohibit every subsequent engine dispatch. No real engine.
            owner = Connect(); fake = CatalogFake(); EditorDirectorRuntime.Pump(owner, TickThread, 0.02f, fake); EditorDirectorRuntime.Enqueue(Add());
            DirectorEnqueueResult shutdown = EditorDirectorRuntime.Enqueue(Add("must_not_run"));
            using (var entered = new ManualResetEventSlim())
            using (var release = new ManualResetEventSlim())
            using (var shutdownStarted = new ManualResetEventSlim())
            {
                fake.OnExecute = x => {
                    entered.Set();
                    if (!release.Wait(5000)) throw new TimeoutException("test release timeout");
                    // Deterministically revoke later queued work before this
                    // authorized command releases its lease lock.
                    EditorDirectorRuntime.Unregister(owner, "test owner removed at dispatch end");
                };
                var pumpThread = new Thread(() => EditorDirectorRuntime.Pump(owner, TickThread, 0.02f, fake)) { IsBackground = true };
                var shutdownThread = new Thread(() => { shutdownStarted.Set(); EditorDirectorRuntime.Shutdown(); }) { IsBackground = true };
                pumpThread.Start();
                try
                {
                    Check(entered.Wait(5000), "authorized synthetic command entered executor");
                    bool snapshotConnected = false, enqueueAccepted = false;
                    using (var snapshotDone = new ManualResetEventSlim())
                    using (var enqueueDone = new ManualResetEventSlim())
                    {
                        var snapshotThread = new Thread(() => {
                            snapshotConnected = EditorDirectorRuntime.Snapshot().Connected;
                            snapshotDone.Set();
                        }) { IsBackground = true };
                        var enqueueThread = new Thread(() => {
                            enqueueAccepted = EditorDirectorRuntime.Enqueue(Add("during_engine_call")).Accepted;
                            enqueueDone.Set();
                        }) { IsBackground = true };
                        snapshotThread.Start(); enqueueThread.Start();
                        bool snapshotResponsive = snapshotDone.Wait(200) && snapshotConnected;
                        bool enqueueResponsive = enqueueDone.Wait(200) && enqueueAccepted;
                        if (!snapshotResponsive || !enqueueResponsive)
                        {
                            // Release and join before disposing events on the
                            // expected old-lock regression failure path.
                            release.Set(); snapshotThread.Join(5000); enqueueThread.Join(5000);
                        }
                        Check(snapshotResponsive,
                            "Snapshot stays responsive within 200ms while executor is blocked");
                        Check(enqueueResponsive,
                            "Enqueue stays responsive within 200ms while executor is blocked");
                        Check(snapshotThread.Join(1000) && enqueueThread.Join(1000),
                            "pure UI threads complete without waiting for engine release");
                    }
                    shutdownThread.Start();
                    Check(shutdownStarted.Wait(5000) && !shutdownThread.Join(50), "Shutdown cannot return while authorized dispatch holds lease");
                }
                finally { release.Set(); }
                Check(pumpThread.Join(5000) && shutdownThread.Join(5000), "in-flight tick and Shutdown terminate after command completes");
            }
            // After Shutdown has returned, test with a fresh untouched executor.
            fake = new Fake();
            Check(!EditorDirectorRuntime.Pump(owner, TickThread, 0.02f, fake) && fake.Total == 0, "shutdown forbids all executor calls");
            Check(State(shutdown.Id) == "failed" && !EditorDirectorRuntime.Enqueue(Add()).Accepted, "shutdown revokes pending work and accepts no new command");
            Response end = Request("{\"schema_version\":2,\"action\":\"director_status\"}");
            Check(end.Ok && !end.Connected && fake.Total == 0, "status remains pure and readable after shutdown");
            Check(NoPublishedCatalog("disconnected") && fake.Total == 0, "Shutdown clears all prior animation character equipment and path catalogs");
            Check(Resources("animation", targetId: new string('a', 32)).ResourceState == "disconnected" && Resources("animation", targetId: new string('a', 32)).Resources.Length == 0 && fake.Total == 0,
                "Shutdown clears prior target animation catalog without engine access");
            Console.WriteLine("DirectorIsolationHarness: " + _checks + " checks passed; no game/Native/UI.");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex.Message); return 1; }
    }
}
