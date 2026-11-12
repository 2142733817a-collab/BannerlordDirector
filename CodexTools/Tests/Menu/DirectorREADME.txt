Qt editor resource panel (schema2)

Build Source/Native/RenderPanelBridge.cpp with RenderMenuBridge.cpp into the
existing separate BannerlordAnimationRender.Menu.dll. Exports remain the same
six cdecl entry points; no moc, new Qt dependency, native game call, or machine
code patch is added. Keep callback delegates and DLL resident until process exit.

BAR_PanelConfigure callback accepts exactly 262144 wchar output capacity.
Native request is bounded to 65536 wchar including NUL; response must contain
NUL in that capacity. Callback invokes pure managed snapshot/queue service once;
there is no query/probe/retry. The callback must not call engine or UI APIs.
Native JSON validates schema_version=2, action echo, bool ok, message and errors.

User controls:
- Connection status and explicit refresh; attach EditorDirectorScript to one
  empty entity in the current scene. Disconnected commands are disabled.
- One resource/name input with Add Prefab, Add Mesh, Bind Scene Entity.
  Bind uses a unique exact entity name and references the original entity.
- Object list from managed snapshot IDs. owned=false is shown as bound.
- Animation name, speed0.05..10, loop, apply to selected skeleton object, stop.
  Tooltip states actions must match the target skeleton and compatibility is
  not established by typing an arbitrary resource name.
- Sound event name, play/stop (anchor positioning belongs to scene script).
- Camera world X/Y/Z total displacement -1000..1000, duration0.1..120sec,
  preview/stop. Current viewport is the start; stop keeps the reached position.
  No rotation or FOV controls are offered.
- Clear removes Mod-created objects and releases control of bound entities;
  it does not remove original scene entities.

Schema2 requests: director_status; director_add_prefab(asset);
director_add_mesh(asset); director_bind_entity(asset);
director_play_animation(target_id,asset,speed,loop);
director_stop_animation(target_id); director_play_sound(asset);
director_stop_sound; director_camera_play(dx,dy,dz,duration);
director_camera_stop; director_clear.
Object and command IDs are managed-produced 32 hex GuidN strings.
Status fields are top-level connected,connection_message,scene_name,
objects[{id,name,kind,has_skeleton,owned}],commands[{id,action,state,message}],
camera_playing,sound_playing. Kinds: prefab/mesh/scene_entity. Commands max16;
state queued/applied/failed. A successful command requires state=queued and
command_id; it does not establish that a resource has been applied.

The modeless panel inherits the verified main-window style, font and palette.
Status polling runs every400ms only while visible. Closing hides it and stops
polling; it does not stop already-started scene previews (close tooltip says so).
Reopen activates the same dialog. Configure/Shutdown revoke generations before
queued removal. QPointer guards protect callback reentry and parent destruction;
initial status is queued after QWidget::show instead of executing inside it.

Focused test:
  & .\Tests\Menu\Build-DirectorPanelTests.ps1
MSVC x64 /MD /W4 /WX, official Qt5.11.2 offscreen, own window and mock queue.
435 assertions cover controls, selected managed ID and fields, queue vs applied
status, fixed capacity/no retries, rejected DTOs, reconnect, palette/font/style,
hidden polling, generation restart, shutdown reentry and owner destruction.
Own fixture screenshot and machine-readable result:
  Research/phase7-director/qt-panel/qt-director-offscreen.png
  Research/phase7-director/qt-panel/director-offscreen-result.json

The test adds Microsoft YaHei only to the offscreen font fixture. Production
does not load fonts, create a palette/style, execute Native.dll, inspect a user
window from the test agent, or write game files. These tests do not verify actual
editor resource creation, animation/sound/camera playback or live menu placement.
