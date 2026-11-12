using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Threading;
using BannerlordAnimationRender;

// These exact-shape stubs let the production reflection binder run in an
// isolated test process. No game DLL, engine native library, or UI is loaded.
namespace TaleWorlds.MountAndBlade
{
    internal interface IMBAnimation { string GetIDWithIndex(int index); }
    public static class MBAPI { internal static IMBAnimation IMBAnimation; }
    public struct MBAnimation
    {
        internal static int CountCalls;
        public static int GetNumAnimations() { CountCalls++; return 2; }
    }
    internal sealed class AnimationStub : IMBAnimation
    {
        internal int Calls;
        public string GetIDWithIndex(int index) { Calls++; return "stub_" + index; }
    }
}

internal static class ResourceCatalogHarness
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
    private static DirectorResourceInfo Item(string kind, string id, string name, string category = null)
    {
        return new DirectorResourceInfo { Kind = kind, Id = id, Name = name, Category = category };
    }

    public static int Main()
    {
        try
        {
            CatalogChecks();
            ReaderChecks();
            Console.WriteLine("TOTAL: " + _checks);
            return 0;
        }
        catch (Exception ex) { Console.WriteLine(ex.Message); return 1; }
    }

    private static void CatalogChecks()
    {
        var original = Item("animation", "anim_z", "Zebra");
        var data = new List<DirectorResourceInfo> {
            original, Item("animation", "anim_a", "alpha"), Item("animation", "anim_z", "Ignored duplicate"),
            Item("equipment", "helm_1", "Helmet", "HeadArmor"), Item("character", "anim_z", "Troop")
        };
        var catalog = EditorResourceCatalog.From(data);
        Check(catalog.State == "ready" && catalog.Total == 4 && catalog.Scanned == 4, "ready catalog uses distinct resource count");
        Check(catalog.Revision.Length == 32 && Guid.ParseExact(catalog.Revision, "N") != Guid.Empty, "catalog has a stable revision identifier");
        original.Id = "mutated";
        data.Clear();
        Check(catalog.Count("animation") == 2 && catalog.GetPage("animation", 0, 2)[1].Id == "anim_z", "catalog owns cloned source entries");
        Check(catalog.GetPage("animation", 0, 1)[0].Name == "alpha", "animation page sorts by display name");
        Check(catalog.Count(null) == 4 && catalog.Count("character") == 1, "same id in different kinds survives deduplication");
        var page = catalog.GetPage("animation", 0, 1);
        page[0].Id = "page mutation";
        Check(catalog.GetPage("animation", 0, 1)[0].Id == "anim_a", "page DTO mutation cannot change published catalog");
        var all = catalog.All();
        all[0].Name = "all mutation";
        Check(catalog.All()[0].Name != "all mutation", "merge input is cloned");
        Check(catalog.GetPage("animation", 1, 256).Length == 1 && catalog.GetPage("animation", 20, 1).Length == 0, "offset and page length are bounded");
        Check(catalog.Count("animation", "ALPHA") == 1 && catalog.Count("animation", "ANIM_Z") == 1, "search matches name and id without case sensitivity");
        Check(catalog.Count("equipment", "headarmor") == 1 && catalog.Count("animation", "headarmor") == 0, "search matches equipment category within its kind");
        Throws(() => catalog.GetPage("animation", -1, 1), "negative page offset rejected");
        Throws(() => catalog.GetPage("animation", 0, 0), "empty page limit rejected");
        Throws(() => catalog.GetPage("animation", 0, 257), "oversized page rejected");
        Throws(() => catalog.Count("Animation"), "invalid kind rejected");
        Throws(() => catalog.Count("animation", new string('x', 257)), "oversized search rejected");
        Throws(() => EditorResourceCatalog.From(new[] { Item("animation", new string('x', 257), "name") }), "oversized resource id rejected without truncation");
        Throws(() => EditorResourceCatalog.From(new[] { Item("animation", "id", " ") }), "blank resource display name rejected");
        Throws(() => EditorResourceCatalog.From(new[] { Item("animation", "id\0bad", "name") }), "null character resource id rejected");
        Throws(() => EditorResourceCatalog.From(new[] { (DirectorResourceInfo)null }), "null resource entry rejected");
        Throws(() => EditorResourceCatalog.Loading(2, 3), "invalid scan progress rejected");
        var loading = EditorResourceCatalog.Loading(100, 64);
        Check(loading.State == "loading" && loading.Total == 100 && loading.Scanned == 64 && loading.Count(null) == 0, "loading progress carries no partially copied directory");
        var failed = EditorResourceCatalog.Failed(new string('x', 800), 100, 64);
        Check(failed.State == "failed" && failed.Message.Length == 512 && failed.All().Length == 0, "failure message bounded and directory unavailable");
        using (var stream = new MemoryStream())
        {
            new DataContractJsonSerializer(typeof(DirectorResourceInfo)).WriteObject(stream, Item("animation", "id", "动作"));
            string json = Encoding.UTF8.GetString(stream.ToArray());
            Check(json.Contains("\"kind\"") && json.Contains("\"id\"") && json.Contains("\"name\"") && json.Contains("\"category\"") && json.Contains("\"skeleton\""), "resource DTO uses explicit transport field names");
        }
    }

    private static void ReaderChecks()
    {
        int countCalls = 0, nameCalls = 0;
        var reader = new EditorAnimationCatalogReader(() => { countCalls++; return 130; }, i => { nameCalls++; return "anim_" + i.ToString("D3"); }, 64, () => 0, 1000);
        Check(countCalls == 0 && nameCalls == 0, "reader construction invokes no engine getter");
        var first = reader.Advance();
        Check(first.State == "loading" && first.Scanned == 64 && nameCalls == 64 && first.All().Length == 0, "reader limits a tick to sixty four names");
        Check(ReferenceEquals(first, reader.Snapshot), "snapshot getter returns current immutable progress object");
        var second = reader.Advance();
        Check(second.State == "loading" && second.Scanned == 128 && nameCalls == 128, "reader resumes at next unscanned index");
        var ready = reader.Advance();
        Check(ready.State == "ready" && ready.Count("animation") == 130 && nameCalls == 130 && countCalls == 2, "completion publishes all names and validates engine count");
        Check(ready.GetPage("animation", 0, 1)[0].Id == ready.GetPage("animation", 0, 1)[0].Name, "engine animation ids are usable dropdown names");
        Check(ReferenceEquals(ready, reader.Advance()) && nameCalls == 130 && countCalls == 2, "ready reader never rescans or invokes engine getters");

        long clock = 0;
        int budgetNames = 0;
        var budget = new EditorAnimationCatalogReader(() => 10, i => { budgetNames++; return "budget_" + i; }, 64, () => { clock += 5; return clock; }, 1000);
        Check(budget.Advance().Scanned == 1 && budgetNames == 1, "four millisecond budget limits further native calls");

        int threadCalls = 0;
        var threadReader = new EditorAnimationCatalogReader(() => 4, i => { threadCalls++; return "thread_" + i; }, 1, () => 0, 1000);
        threadReader.Advance();
        EditorResourceCatalog wrongThread = null;
        var otherThread = new Thread(() => { wrongThread = threadReader.Advance(); });
        otherThread.Start(); otherThread.Join();
        Check(wrongThread.State == "failed" && threadCalls == 1 && wrongThread.Message.Contains("线程"), "changed reader thread fails without any engine getter");
        Check(ReferenceEquals(wrongThread, threadReader.Advance()) && threadCalls == 1, "failed reader stays failed until explicitly replaced");

        var nameFailure = new EditorAnimationCatalogReader(() => 4, i => i == 1 ? null : "good", 64, () => 0, 1000);
        var badName = nameFailure.Advance();
        Check(badName.State == "failed" && badName.Scanned == 1 && badName.All().Length == 0 && badName.Message.Contains("索引 1"), "missing engine name rejects partial catalog with precise index");
        var longName = new EditorAnimationCatalogReader(() => 1, i => new string('x', 257));
        Check(longName.Advance().State == "failed", "reader rejects unrepresentable ids instead of truncating");
        int unstable = 0;
        var countChanged = new EditorAnimationCatalogReader(() => ++unstable == 1 ? 1 : 2, i => "changed");
        Check(countChanged.Advance().State == "failed" && countChanged.Snapshot.Message.Contains("数量发生变化"), "count change during scan cannot publish inconsistent directory");
        var negative = new EditorAnimationCatalogReader(() => -1, i => "unreachable");
        Check(negative.Advance().State == "failed", "negative native count rejected");
        var oversized = new EditorAnimationCatalogReader(() => EditorResourceCatalog.ResourceLimit + 1, i => "unreachable");
        Check(oversized.Advance().State == "failed", "oversized native count rejected before index reads");
        var countException = new EditorAnimationCatalogReader(() => { throw new InvalidOperationException("count unavailable"); }, i => "unreachable");
        Check(countException.Advance().State == "failed" && countException.Snapshot.Message.Contains("count unavailable"), "native getter exception is reported");
        var empty = new EditorAnimationCatalogReader(() => 0, i => { throw new Exception("unexpected read"); });
        Check(empty.Advance().State == "ready" && empty.Snapshot.Total == 0, "empty registered animation table completes safely");
        var duplicates = new EditorAnimationCatalogReader(() => 2, i => "same");
        Check(duplicates.Advance().Count("animation") == 1, "duplicate registered names are deduplicated");

        TaleWorlds.MountAndBlade.MBAnimation.CountCalls = 0;
        var bridge = new TaleWorlds.MountAndBlade.AnimationStub();
        TaleWorlds.MountAndBlade.MBAPI.IMBAnimation = bridge;
        var exact = new EditorAnimationCatalogReader();
        Check(TaleWorlds.MountAndBlade.MBAnimation.CountCalls == 0 && bridge.Calls == 0, "exact reflection bridge binding is deferred to Advance");
        var exactResult = exact.Advance();
        Check(exactResult.State == "ready" && bridge.Calls == 2 && exactResult.GetPage("animation", 0, 2)[1].Id == "stub_1", "production binder accepts exact private field and internal interface signature");
        TaleWorlds.MountAndBlade.MBAPI.IMBAnimation = null;
        var absent = new EditorAnimationCatalogReader();
        Check(absent.Advance().State == "failed" && absent.Snapshot.Message.Contains("尚未初始化"), "production binder fails closed on uninitialized bridge");
    }
}
