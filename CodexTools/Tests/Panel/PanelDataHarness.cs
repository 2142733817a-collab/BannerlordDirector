using System;
using System.IO;
using System.Text;
using BannerlordAnimationRender;

internal static class PanelDataHarness
{
    private static int _checks;
    private static string _root, _cache, _logs, _scene;
    private static void Check(bool value, string name) { if (!value) throw new Exception("FAIL: " + name); _checks++; Console.WriteLine("PASS: " + name); }
    private static void Throws<T>(Action action, string name) where T : Exception
    {
        try { action(); } catch (T) { Check(true, name); return; }
        throw new Exception("FAIL: expected " + typeof(T).Name + " for " + name);
    }
    private static string Json(string value)
    {
        var result = new StringBuilder("\"");
        foreach (char c in value)
            if (c == '\\' || c == '"') result.Append('\\').Append(c);
            else if (c < 32) result.Append("\\u").Append(((int)c).ToString("x4"));
            else result.Append(c);
        return result.Append('"').ToString();
    }
    private static void Cache(string directory, float[] times, ulong[] ends = null, byte version = 1)
    {
        Directory.CreateDirectory(directory);
        using (var writer = new BinaryWriter(File.Create(Path.Combine(directory, "header_data.bin"))))
        {
            writer.Write(Encoding.ASCII.GetBytes("ReplayVersion")); writer.Write(version); writer.Write((ulong)times.Length);
            for (int i = 0; i < times.Length; i++) writer.Write(ends == null ? (ulong)(24 * (i + 1)) : ends[i]);
            foreach (float time in times) writer.Write(time);
            // Resource bodies deliberately omitted: panel must say prefix-only.
        }
        File.WriteAllBytes(Path.Combine(directory, "ipo_data.bin"), new byte[24 * times.Length]);
    }
    private static void Scene(string path, string name = "fixture_scene")
    {
        File.WriteAllText(path, "<scene name=\"" + name + "\"><levels><level name=\"base\"/></levels><entities>"
            + "<game_entity name=\"camera A\" prefab=\"camera_static\"><transform position=\"1,2,3\" rotation_euler=\"0.1,0.2,0.3\"/></game_entity>"
            + "<game_entity><children><game_entity prefab=\"camera_static\"><transform position=\"4,5,6\" rotation_euler=\"0,0,0\"/></game_entity></children></game_entity>"
            + "</entities></scene>", new UTF8Encoding(false));
    }
    private static string Session(string id, string path, string cache, string scene = "fixture_scene", long frames = 3, string state = "saved", bool bound = true)
    {
        var info = RenderPanelData.ReadCache(_cache);
        string native = "{\"schema_version\":1,\"state\":" + Json(state) + ",\"cache_path\":" + Json(cache)
            + ",\"frame_count\":" + frames + ",\"header_size\":" + info.HeaderBytes + ",\"ipo_size\":" + info.IpoBytes + "}";
        File.WriteAllText(path, "{\"schema_version\":1,\"session_id\":" + Json(id) + ",\"scene_name\":" + Json(scene)
            + ",\"scene_levels\":\"base \",\"owner_bound\":" + (bound ? "true" : "false") + ",\"native_result_json\":" + Json(native) + "}", new UTF8Encoding(false));
        return path;
    }
    private static RenderJobSettings Settings()
    {
        return new RenderJobSettings { CachePath = _cache, SavedScenePath = _scene, CameraIndex = 0, StartFrame = 0, EndFrame = 1,
            OutputDirectory = Path.Combine(_root, "future-video-output"), SessionLogsDirectory = _logs };
    }
    private static void CheckInvalid(Action<RenderJobSettings> mutate, string name)
    {
        var settings = Settings(); mutate(settings); Check(RenderPanelData.ValidateSettings(settings).Count > 0, name);
    }

    private static void Fixtures()
    {
        _cache = Path.Combine(_root, "Replays", "3"); _logs = Path.Combine(_root, "Logs"); _scene = Path.Combine(_root, "scene.xscene");
        Directory.CreateDirectory(_logs); Cache(_cache, new float[] { 0, 0.02f, 0.06f }); Scene(_scene);
        Check(RenderPanelData.DefaultCacheRoot.EndsWith(Path.Combine("Recordings", "Replays")), "default Documents recordings path");
        Check(RenderPanelData.EnumerateCaches(Path.Combine(_root, "Replays")).Count == 1, "bounded cache enumeration");
        Check(RenderPanelData.EnumerateCaches(Path.Combine(_root, "missing")).Count == 0, "missing cache root is empty");
        var info = RenderPanelData.ReadCache(_cache);
        Check(info.FrameCount == 3 && info.IpoBytes == 72 && info.NonUniformSceneTimes, "frame count END EOF and nonuniform time");
        Check(info.Warnings.Length >= 3 && info.Warnings[0].Contains("LZ4"), "prefix checks do not imply complete resource verification");

        string bad = Path.Combine(_root, "bad-cache");
        Cache(bad, new float[] { 0, 0, 1 }); Check(RenderPanelData.ReadCache(bad).RepeatedTimeCount == 1, "duplicate scene times reported");
        Cache(bad, new float[] { 1, 0, 2 }); Check(RenderPanelData.ReadCache(bad).BackwardTimeCount == 1, "backward time reported without inferred FPS");
        Cache(bad, new float[] { 0, float.NaN, 1 }); Throws<InvalidDataException>(() => RenderPanelData.ReadCache(bad), "NaN time rejected");
        Cache(bad, new float[] { 0, float.PositiveInfinity, 1 }); Throws<InvalidDataException>(() => RenderPanelData.ReadCache(bad), "infinite time rejected");
        Cache(bad, new float[] { 0, 1, 2 }, version: 2); Throws<InvalidDataException>(() => RenderPanelData.ReadCache(bad), "unknown replay version rejected");
        Cache(bad, new float[] { 0, 1, 2 }, new ulong[] { 24, 24, 72 }); Throws<InvalidDataException>(() => RenderPanelData.ReadCache(bad), "nonincreasing END rejected");
        Cache(bad, new float[] { 0, 1, 2 }, new ulong[] { 24, 48, 73 }); Throws<InvalidDataException>(() => RenderPanelData.ReadCache(bad), "END beyond IPO rejected");
        Cache(bad, new float[] { 0, 1, 2 }, new ulong[] { 24, 48, 71 }); Throws<InvalidDataException>(() => RenderPanelData.ReadCache(bad), "last END must match EOF");
        File.WriteAllBytes(Path.Combine(bad, "header_data.bin"), new byte[2]); Throws<InvalidDataException>(() => RenderPanelData.ReadCache(bad), "short magic rejected");
        Cache(bad, new float[] { 0, 1, 2 });
        using (var writer = new FileStream(Path.Combine(bad, "header_data.bin"), FileMode.Open, FileAccess.Write, FileShare.Read))
            Throws<IOException>(() => RenderPanelData.ReadCache(bad), "active writer denied rather than reading live header");
        using (var writer = new FileStream(Path.Combine(bad, "header_data.bin"), FileMode.Open, FileAccess.Write))
        { writer.Position = 14; using (var data = new BinaryWriter(writer)) data.Write(1000001UL); }
        Throws<InvalidDataException>(() => RenderPanelData.ReadCache(bad), "frame count bound rejects allocation bomb");

        string wrong = Path.Combine(_logs, "BannerlordAnimationRender.session-newest-wrong.json");
        Session("wrong", wrong, Path.Combine(_root, "Replays", "30"));
        Check(RenderPanelData.FindMatchingSession(_cache, _logs) == null, "latest unrelated cache never supplies session");
        string match = Path.Combine(_logs, "BannerlordAnimationRender.session-match.json");
        Session("matching", match, _cache + Path.DirectorySeparatorChar);
        Check(RenderPanelData.FindMatchingSession(_cache, _logs).SessionId == "matching", "canonical exact cache path and saved sizes match session");
        Session("matching", match, _cache, frames: 2); Check(RenderPanelData.FindMatchingSession(_cache, _logs) == null, "stale same path with wrong frame count rejected");
        Session("matching", match, _cache, state: "failed"); Check(RenderPanelData.FindMatchingSession(_cache, _logs) == null, "failed session cannot claim saved cache");
        Session("matching", match, _cache, bound: false); Check(RenderPanelData.FindMatchingSession(_cache, _logs) == null, "unbound session cannot claim cache");
        Session("matching", match, _cache);
        string second = Path.Combine(_logs, "BannerlordAnimationRender.session-duplicate.json"); Session("second", second, _cache);
        Throws<InvalidDataException>(() => RenderPanelData.FindMatchingSession(_cache, _logs), "ambiguous matching sessions refused"); File.Delete(second);

        var scene = RenderPanelData.ReadSavedScene(_scene);
        Check(scene.Name == "fixture_scene" && scene.Levels.Length == 1 && scene.Sha256.Length == 64 && scene.Cameras.Length == 2, "saved scene camera list and file provenance");
        Check(scene.Cameras[0].IsTopLevel && scene.Cameras[0].Position[2] == 3 && scene.Cameras[0].RotationEuler[1] == 0.2, "explicit top-level camera transform parsed invariantly");
        Check(!scene.Cameras[1].IsTopLevel && scene.Cameras[1].TransformSource.Contains("local"), "nested camera labelled local rather than world");
        string evil = Path.Combine(_root, "dtd.xscene"); File.WriteAllText(evil, "<!DOCTYPE scene [<!ENTITY x SYSTEM 'file:///private-do-not-read'>]><scene name='x'>&x;</scene>");
        Throws<System.Xml.XmlException>(() => RenderPanelData.ReadSavedScene(evil), "DTD and external entities prohibited");
        File.WriteAllText(evil, "<scene name='x'><entities><game_entity prefab='camera_static'><transform position='NaN,0,0' rotation_euler='0,0,0'/></game_entity></entities></scene>");
        Throws<InvalidDataException>(() => RenderPanelData.ReadSavedScene(evil), "nonfinite camera transform refused");

        Check(RenderPanelData.ValidateSettings(Settings()).Count == 0, "valid explicit plan settings accepted");
        CheckInvalid(s => s.EndFrame = 3, "frame range past EOF rejected");
        CheckInvalid(s => s.StartFrame = -1, "negative frame index rejected");
        CheckInvalid(s => { s.StartFrame = 2; s.EndFrame = 1; }, "reversed frame range rejected");
        CheckInvalid(s => s.OutputFps = double.NaN, "NaN output FPS rejected");
        CheckInvalid(s => s.OutputFps = 241, "excessive FPS rejected");
        CheckInvalid(s => s.Width = 1919, "odd encoding width rejected");
        CheckInvalid(s => s.Height = 0, "empty dimensions rejected");
        CheckInvalid(s => s.CameraIndex = 999, "missing camera index rejected");
        CheckInvalid(s => s.CameraIndex = 1, "nested local camera refused for plan");
        CheckInvalid(s => s.CachePath = "relative-cache", "relative cache path rejected");
        CheckInvalid(s => s.OutputDirectory = "C:drive-relative", "drive-relative output path rejected");
        CheckInvalid(s => s.OutputDirectory = Path.Combine(_cache, "output"), "output cannot contaminate cache");
        CheckInvalid(s => s.SceneLevels = new string[] { "missing-level" }, "missing saved level refused");
        Session("matching", match, _cache, scene: "different_scene"); Check(RenderPanelData.ValidateSettings(Settings()).Count > 0, "saved scene must match associated recording scene");
        Session("matching", match, _cache);

        var valid = Settings(); string planPath = Path.Combine(_root, "plan.json");
        Check(RenderPanelData.SavePlan(valid, planPath) == planPath, "valid plan saved as explicit new JSON");
        string plan = File.ReadAllText(planPath, Encoding.UTF8);
        Check(plan.Contains("\"native_loaded\":false") && plan.Contains("\"rendered\":false") && plan.Contains("render_plan_only"), "saved plan never claims loaded or rendered");
        Check(plan.Contains("\"measured_cache_fps\":null") && plan.Contains("matching_recording_session") && plan.Contains("scene_sha256"), "plan preserves unknown FPS and source association");
        Check(!Directory.Exists(valid.OutputDirectory) && Directory.GetFiles(_root, "*.REP", SearchOption.AllDirectories).Length == 0, "planning starts no render and creates no REP or video folder");
        Throws<IOException>(() => RenderPanelData.SavePlan(valid, planPath), "existing plan never overwritten");
        Throws<InvalidDataException>(() => RenderPanelData.SavePlan(valid, Path.Combine(_cache, "plan.json")), "plan cannot be written inside cache");
        var staleInfo = RenderPanelData.ReadCache(_cache); Cache(_cache, new float[] { 0, 1, 2 }, version: 99);
        Throws<InvalidDataException>(() => RenderPanelData.SavePlan(valid, Path.Combine(_root, "stale.json")), "save rechecks data rather than trusting earlier UI snapshot");
        Cache(_cache, new float[] { 0, 0.02f, 0.06f });
    }

    private static void ActualFiles(string cache, string logs, string scene)
    {
        var info = RenderPanelData.ReadCache(cache); var session = RenderPanelData.FindMatchingSession(cache, logs); var saved = RenderPanelData.ReadSavedScene(scene);
        Check(info.FrameCount == 1672 && info.RepeatedTimeCount == 18 && info.NonUniformSceneTimes, "actual cache prefix timing matches independent inspection");
        Check(session != null && session.SceneName == "temp_mission_scene" && session.CachePath == info.Path, "actual session strictly associated with selected cache");
        Check(saved.Name == session.SceneName && saved.Cameras.Length > 0 && saved.Cameras[0].Position.Length == 3, "actual saved scene camera parsed without game or window");
    }
    public static int Main(string[] args)
    {
        try
        {
            _root = Path.Combine(Path.GetFullPath(args[0]), "fixtures-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(_root);
            Fixtures(); if (args.Length == 4) ActualFiles(args[1], args[2], args[3]);
            Console.WriteLine("PASS: " + _checks + " checks; fixtures retained under " + _root); return 0;
        }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
    }
}
