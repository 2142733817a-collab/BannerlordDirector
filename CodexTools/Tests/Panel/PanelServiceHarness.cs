using System;
using System.IO;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Xml;
using BannerlordAnimationRender;

internal static class PanelServiceHarness
{
    private static int _checks;
    private static string _root, _cache, _logs, _scene, _game;
    private static void Check(bool value, string name) { if (!value) throw new Exception("FAIL: " + name); _checks++; Console.WriteLine("PASS: " + name); }
    private static string Json(string value)
    {
        var result = new StringBuilder("\"");
        foreach (char c in value)
            if (c == '\\' || c == '"') result.Append('\\').Append(c);
            else if (c < 32) result.Append("\\u").Append(((int)c).ToString("x4"));
            else result.Append(c);
        return result.Append('"').ToString();
    }
    private static XmlDocument Call(string request, string game = null)
    {
        string response = RenderPanelService.Handle(request, game ?? _game);
        Check(response.Length <= RenderPanelService.MaxResponseChars, "response bounded");
        var document = new XmlDocument { XmlResolver = null };
        using (var reader = JsonReaderWriterFactory.CreateJsonReader(Encoding.UTF8.GetBytes(response), XmlDictionaryReaderQuotas.Max)) document.Load(reader);
        Check(Text(document, "native_loaded") == "false" && Text(document, "rendered") == "false", "response never claims native load/render");
        return document;
    }
    private static string Text(XmlDocument value, string path) { XmlNode node = value.SelectSingleNode("/root/" + path); return node == null ? null : node.InnerText; }
    private static bool Ok(XmlDocument value) { return Text(value, "ok") == "true"; }
    private static string Request(string action, string field = null, string value = null)
    {
        return "{\"action\":" + Json(action) + (field == null ? "" : "," + Json(field) + ":" + Json(value)) + "}";
    }
    private static string Settings(long end = 1)
    {
        return "{\"cache_path\":" + Json(_cache) + ",\"saved_scene_path\":" + Json(_scene)
            + ",\"camera_index\":0,\"start_frame\":0,\"end_frame\":" + end + ",\"output_fps\":60,\"width\":1920,\"height\":1080,\"scene_levels\":[\"base\"]"
            + ",\"output_directory\":" + Json(Path.Combine(_root, "future-output")) + ",\"session_logs_directory\":" + Json(_logs) + "}";
    }
    private static void Fixture()
    {
        _cache = Path.Combine(_root, "Replays", "3"); _logs = Path.Combine(_root, "Logs"); _game = Path.Combine(_root, "Game");
        _scene = Path.Combine(_game, "Modules", "Native", "SceneObj", "fixture_scene", "scene.xscene");
        Directory.CreateDirectory(_cache); Directory.CreateDirectory(_logs); Directory.CreateDirectory(Path.GetDirectoryName(_scene));
        using (var writer = new BinaryWriter(File.Create(Path.Combine(_cache, "header_data.bin"))))
        { writer.Write(Encoding.ASCII.GetBytes("ReplayVersion")); writer.Write((byte)1); writer.Write(3UL); writer.Write(24UL); writer.Write(48UL); writer.Write(72UL); writer.Write(0f); writer.Write(0f); writer.Write(0.05f); }
        File.WriteAllBytes(Path.Combine(_cache, "ipo_data.bin"), new byte[72]);
        File.WriteAllText(_scene, "<scene name='fixture_scene'><levels><level name='base'/></levels><entities><game_entity name='camera A' prefab='camera_static'><transform position='1,2,3' rotation_euler='0,0,0'/></game_entity></entities></scene>", new UTF8Encoding(false));
    }
    private static void Session(string scene, string cache)
    {
        string native = "{\"schema_version\":1,\"state\":\"saved\",\"cache_path\":" + Json(cache) + ",\"frame_count\":3,\"header_size\":58,\"ipo_size\":72}";
        File.WriteAllText(Path.Combine(_logs, "BannerlordAnimationRender.session-fixture.json"), "{\"schema_version\":1,\"owner_bound\":true,\"session_id\":\"fixture\",\"scene_name\":" + Json(scene) + ",\"scene_levels\":\"base \",\"native_result_json\":" + Json(native) + "}");
    }

    private static void Run()
    {
        Check(RenderPanelService.MaxRequestChars == 65536 && RenderPanelService.MaxResponseChars == 262143 && RenderPanelService.ResponseCapacity == 262144, "fixed transport contract constants");
        Check(!Ok(Call("{")), "malformed JSON returns encoded error");
        Check(!Ok(Call("null")), "null request returns error");
        Check(!Ok(Call("{\"schema_version\":2,\"action\":\"list_caches\"}")), "unknown protocol version refused");
        Check(!Ok(Call(Request("render"))), "render action not implemented or silently started");
        string unusualAction = "unknown\n\"\\\u4e2d\u6587";
        Check(Text(Call(Request(unusualAction)), "action") == unusualAction, "Unicode quotes slashes and control characters safely encoded");
        var list = Call(Request("list_caches", "cache_root", Path.GetDirectoryName(_cache)));
        Check(Ok(list) && list.SelectNodes("/root/caches/item").Count == 1 && Text(list, "caches/item/path") == _cache, "cache listing schema");
        Check(Text(list, "default_cache_root") == RenderPanelData.DefaultCacheRoot && Text(list, "default_logs_directory") == RenderPanelData.DefaultLogsRoot, "default paths included");
        Check(Text(list, "default_output_directory").EndsWith(Path.Combine("Recordings", "RenderedVideos")), "default output only proposed");
        string inspect = "{\"action\":\"inspect_cache\",\"cache_path\":" + Json(_cache) + ",\"logs_directory\":" + Json(_logs) + "}";
        var cache = Call(inspect);
        Check(Ok(cache) && Text(cache, "cache/frame_count") == "3" && Text(cache, "cache/repeated_time_count") == "1", "cache timing fields returned");
        Check(Text(cache, "cache/validation_scope") == "header_prefix_only" && Text(cache, "session/scene_name") == null, "no full integrity or unrelated session claims");
        Session("fixture_scene", Path.Combine(_root, "Replays", "30"));
        Check(Text(Call(inspect), "session/scene_name") == null, "wrong cache session never auto-associates");
        Session("fixture_scene", _cache);
        cache = Call(inspect);
        Check(Text(cache, "session/scene_name") == "fixture_scene" && Text(cache, "suggested_scene_path") == _scene, "strict session supplies safe saved scene suggestion");
        Session("../outside", _cache);
        Check(string.IsNullOrEmpty(Text(Call(inspect), "suggested_scene_path")), "scene path traversal rejected before filesystem lookup");
        Session("fixture_scene", _cache);
        string duplicate = Path.Combine(_game, "Modules", "Other", "SceneObj", "fixture_scene", "scene.xscene"); Directory.CreateDirectory(Path.GetDirectoryName(duplicate)); File.WriteAllText(duplicate, "untrusted duplicate");
        Check(string.IsNullOrEmpty(Text(Call(inspect), "suggested_scene_path")), "same name in multiple modules is ambiguous"); File.Delete(duplicate);
        var scene = Call(Request("refresh_scene", "saved_scene_path", _scene));
        Check(Ok(scene) && Text(scene, "scene/name") == "fixture_scene" && Text(scene, "scene/cameras/item/index") == "0", "scene and camera schema");
        Check(Text(scene, "scene/cameras/item/usable_for_plan") == "true" && Text(scene, "scene/cameras/item/replay_coordinates_verified") == "false", "saved top-level transform does not claim replay conversion");
        string task = "{\"action\":\"check_task\",\"settings\":" + Settings() + "}";
        Check(Ok(Call(task)) && Text(Call(task), "valid") == "true", "check task validates explicit settings");
        Check(!Ok(Call("{\"action\":\"check_task\",\"settings\":" + Settings(3) + "}")), "invalid range yields bounded business error");
        var unicodeLevel = new StringBuilder(); for (int i = 0; i < 600; i++) unicodeLevel.Append("\ud83d\ude00");
        string invalidLevelSettings = Settings().Replace("[\"base\"]", "[" + Json(unicodeLevel.ToString()) + "]");
        var unicodeError = Call("{\"action\":\"check_task\",\"settings\":" + invalidLevelSettings + "}");
        Check(!Ok(unicodeError) && Text(unicodeError, "errors/item").Length <= 1025 && Text(unicodeError, "errors/item").Contains("\ud83d\ude00"), "long Unicode errors bounded without splitting surrogate pair");
        string plan = Path.Combine(_root, "service-plan.json");
        string save = "{\"action\":\"save_task\",\"settings\":" + Settings() + ",\"plan_path\":" + Json(plan) + "}";
        var saved = Call(save);
        Check(Ok(saved) && Text(saved, "plan_path") == plan && File.Exists(plan), "save task creates plan with bounded acknowledgement");
        string first = File.ReadAllText(plan);
        Check(!Ok(Call(save)) && File.ReadAllText(plan) == first, "repeated user save refuses overwrite without modifying existing plan");
        Check(first.Contains("\"native_loaded\":false") && first.Contains("\"rendered\":false"), "saved plan remains unexecuted");
        string tooLongPath = Path.Combine(_root, "must-not-save.json");
        string oversized = save.Replace(Json(plan), Json(tooLongPath)).TrimEnd('}') + ",\"padding\":" + Json(new string('x', RenderPanelService.MaxRequestChars)) + "}";
        Check(!Ok(Call(oversized)) && !File.Exists(tooLongPath), "oversized request rejected before save side effect");
        Check(!Directory.Exists(Path.Combine(_root, "future-output")) && Directory.GetFiles(_root, "*.REP", SearchOption.AllDirectories).Length == 0, "service creates no output video folder or REP");
        string bigScene = Path.Combine(_root, "large.xscene");
        File.WriteAllText(bigScene, "<scene name='large'><entities><game_entity name='" + new string('x', 270000) + "' prefab='camera_static'><transform position='0,0,0' rotation_euler='0,0,0'/></game_entity></entities></scene>");
        Check(!Ok(Call(Request("refresh_scene", "saved_scene_path", bigScene))), "oversized response replaced with short JSON error");
        foreach (var reference in typeof(RenderPanelService).Assembly.GetReferencedAssemblies())
            Check(!reference.Name.StartsWith("TaleWorlds") && !reference.Name.Contains("Windows.Forms"), "service assembly has no game or WinForms dependency: " + reference.Name);
    }
    public static int Main(string[] args)
    {
        try
        {
            _root = Path.Combine(Path.GetFullPath(args[0]), "service-fixtures-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(_root);
            Fixture(); Run(); Console.WriteLine("PASS: " + _checks + " service checks; fixtures retained under " + _root); return 0;
        }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
    }
}
