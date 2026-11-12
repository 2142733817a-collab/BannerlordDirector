`BannerlordAnimationRender.RenderPanelService.Handle(string request, string gameRoot)`
is a pure file service. It does not load a DLL, call the game, show UI, generate
REP, or render. Test with `Tests/Panel/Test-PanelService.ps1`; the isolated build
uses .NET Framework 4.7.2 references and C# 7.3 with warnings as errors.

Transport contract agreed with the parent and native panel agent:

- cdecl callback: `int Request(const wchar_t* request, wchar_t* response, int capacity)`.
- Require a valid output and **capacity exactly 262144 before Handle executes**.
- Native bounds the UTF-16 request before managed marshaling; service bounds it
  again to 65536 UTF-16 code units. Response maximum is 262143 plus NUL.
- One callback per user action, no size probe or retry. `1` means a complete JSON
  response was copied; its `ok` property carries the business result. `0` is a
  transport failure. Save has no request-ID idempotency cache. A manual repeated
  save fails `CreateNew` and preserves the existing file.

All responses include `ok`, `action`, `message`, `errors:string[]`,
`warnings:string[]`, `native_loaded:false`, `rendered:false`. Warnings/errors are
bounded to 16 strings of approximately 1024 UTF-16 code units each. Oversized
read responses become small JSON errors. Successful saves return a small path
acknowledgement, not the scene or complete saved plan.

Requests and additional response fields:

| action | Request fields | Response fields |
| --- | --- | --- |
| `list_caches` | optional `cache_root` | `default_cache_root`, `default_logs_directory`, `default_output_directory`, `caches:[{path,name,modified_utc}]` |
| `inspect_cache` | `cache_path`, optional `logs_directory` | `cache`, `session`, `suggested_scene_path` |
| `refresh_scene` | `saved_scene_path` | `scene` |
| `check_task` | `settings` | `valid` |
| `save_task` | `settings`, `plan_path` | `valid:true`, `plan_path` |

`cache` fields: `path`, `frame_count`, `header_bytes`, `ipo_bytes`,
`first_scene_time`, `last_scene_time`, `repeated_time_count`,
`backward_time_count`, `non_uniform_scene_times`,
`validation_scope:"header_prefix_only"`. There is no complete resource/LZ4 or
engine-load claim. Output FPS remains a requested setting, not measured cache FPS.

`session` is null or `{source_path,session_id,scene_name,scene_levels:string,
cache_path,frame_count}`. Only successful, bound, exact canonical cache-path and
size/count matches qualify; ambiguous matches fail. Suggested scenes require a
simple ASCII scene name (letters/digits/underscore/hyphen) and exactly one
matching `Modules/*/SceneObj/<name>/scene.xscene`. Missing/ambiguous suggestions
require explicit file selection; neither the newest unrelated log nor a path
fragment from session JSON is used.

`scene` fields: `path`, `name`, `sha256`, `levels:string[]`, `cameras`.
Camera fields: `index`, `name`, `position:double[3]`, `rotation_euler:double[3]`,
`scale:double[3]`, `is_top_level`, `usable_for_plan`, `transform_source`,
`replay_coordinates_verified:false`. Top-level values are the saved entity
transform. Nested values are local, not composed into world coordinates and not
accepted for plans. No current unsaved viewport or camera is inspected.

`settings` uses the `RenderJobSettings` data contract: `cache_path`,
`saved_scene_path`, `camera_index`, `start_frame`, `end_frame`, `output_fps`,
`output_directory`, `width`, `height`, optional `scene_levels:string[]`, optional
`session_logs_directory`. Save re-reads and checks the source files. It rejects
cache output paths and existing plan files. Frame ranges are inclusive physical
source indices; native playback index mapping is explicitly unverified.

The render action is deliberately absent and must remain disabled in the panel.
Fixed output capacity and callback tests belong to the root-owned interop adapter;
service tests cannot establish that the native panel obeys this transport contract.
