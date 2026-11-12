BannerlordAnimationRender.Native.dll 0.2.3 — Windows x64 only

Scope
  Repairs the verified ReplayEditor keyframe slot lookup and blocks empty/invalid
  replay AddClip at both known in-image callers before original function entry.
  Includes experimental explicit-owner scene-cache saving and read-only failure
  diagnostics. Offline rendering/video export remains unverified. No general
  assertion suppression.
  Does not modify TaleWorlds.Native.dll on disk or depend on EditorChinese.

Supported host
  Bannerlord 1.4.8.119303 TaleWorlds.Native.dll
  SHA256 b87f2439e0869945e6aa4a0ada3d8ee735d6e12276aecfea84dce44379243413
  PE AMD64/PE32+, timestamp 6A73251D, image size 01A57000, file size 26269144.
  Checks full disk SHA256 plus loaded PE/critical code/Qt metadata/import pointer.
  Any mismatch rejects installation. Existing qFlagLocation hooks are rejected.

ABI (extern C, __cdecl; no C++ exceptions cross the export boundary)
  int BAR_Initialize(const wchar_t* logPath)
    Absolute existing-parent log path, shared UTF-8 append log. Returns 1 only
    when verification and every hook/protection step succeed; otherwise 0.
    Initialization is one-shot and serialized. Check status on failure.
  int BAR_GetStatus(wchar_t* output, int capacity)
    Returns required UTF-16 characters including NUL. Can query with NULL, 0.
    Writes a terminated, possibly truncated string if output/capacity allow.
  Initialize / GetStatus are equivalent compatibility aliases.

Lifetime
  Load on the editor's initialization path before opening ReplayEditor, outside
  DllMain/loader lock. Host Native and Qt5Core must already be loaded. Keep managed
  delegates/library reference for process life. Before hooks, PIN this DLL,
  Native and Qt5Core. No shutdown or unload API is provided.
  Already failed Qt connections in an old ReplayEditor window are not replayed.
  Restart/reconstruct the window after activation when testing the signature fix.

Hook mechanics and limits
  Native qFlagLocation IAT entry 1290DD8: only caller return EA0BBE + exact input
  literal 14796E0 changes to a 4-float slot. Original 5-argument signal remains.
  Calls E84B1A and EA39C7 to AddClip EA5380 are redirected to an RX nearby stub.
  Original AddClip prologue/body and unwind data are untouched. No guessed Qt
  QWidget/QString ABI is used. Rejection uses Win32 MessageBoxW and shared log.
  Before original entry, read this/vtable, scene F30, frame DA8/DB8 with
  ReadProcessMemory; reject unreadable/wrong object/null scene or source range
  that cannot produce at least two signed clip frames. A valid non-null scene
  does not prove all internal replay resources are valid.
  Both known in-image callers are checked against exact 16-byte blocks, patched
  using aligned CMPXCHG16B while inventoried threads are suspended and checked
  outside the changed instructions. Cache flush/protections restored, threads
  resumed before diagnostics. No CRT allocation/logging/Qt call while suspended.
  These are the exact image's only direct CALL/JMP references; no absolute VA
  pointer references were found. A future external plugin directly calling
  AddClip RVA is outside this guard's scope. The guard does not retrofit an
  AddClip invocation already in progress when initialization starts.
  Suspended thread inventory cannot prohibit another component from creating a
  new thread during installation. Initialization must run before editor replay
  actions become accessible, rather than be installed on demand mid-operation.
  After a rare OS protection/cache-restore failure, return 0, retain resident
  hook code and report the explicit failure; do not unload the module.

Build (x64 MSVC Developer Command Prompt; /utf-8 is required)
  cl /nologo /std:c++17 /EHsc /utf-8 /W4 /WX /LD BannerlordAnimationRenderNative.cpp
     /Fe:BannerlordAnimationRender.Native.dll /link /DYNAMICBASE /NXCOMPAT
  Windows SDK libraries bcrypt.lib and user32.lib are included by pragma.
  No third-party hook framework or package. MSVC runtime follows the
  build's /MD or /MT selection; project packaging must use a consistent choice.

Focused tests
  cl /nologo /std:c++17 /EHsc /utf-8 /W4 /WX ReplayPatchPolicyTests.cpp
     /Fe:ReplayPatchPolicyTests.exe
  ReplayPatchPolicyTests.exe
  python VerifyNativeImage.py "<absolute path to supported TaleWorlds.Native.dll>"
  cl /nologo /std:c++17 /EHsc /utf-8 /W4 /WX HostGateSmokeTests.cpp
     /Fe:HostGateSmokeTests.exe
  HostGateSmokeTests.exe "<absolute plugin DLL>" "<absolute test log>"
  Policy tests do not install hooks or load the game. Image test reads only.
  Host smoke test loads this plugin into a fresh test process without loading
  any game module; verifies unsupported process rejection and status ABI.
  Passing build/tests proves byte/policy preparation, not editor behavior,
  successful recording, cache reload, rendering or video export.


v0.2 native recording/cache addition
The existing main .cpp includes RecordingOwner.inl; no extra source compile unit or external dependency is needed.
Exports (cdecl):
  int BAR_BindRecordingOwner(void* mission); // 1=bound,0=refused; initialized custom recording mission only
  int BAR_CancelRecordingOwner(void* mission); // clear matching pending owner; does not stop recording
  int BAR_GetRecordingResult(wchar_t* output,int capacity); // required chars incl NUL, bounded JSON
Automatic cache serialization is restricted to this exact explicit owner, after natural FinalizeMission synchronous flush and before cleanup. Output result JSON is logPath+.recording.json. fps remains null. saved means basic ReplayVersion/frame-count/header-size/nonempty-IPO checks passed; it does not mean ReplayEditor, render or MP4 validation passed. Only actual native absolute cache paths are supported; no CWD or virtual-prefix guessing.
Evidence: Research/phase2-native-recording-save-findings.txt; focused results Tests/Native/Verification-v0.2-2026-10-08.txt.


v0.2.1 readiness export
  int __cdecl BAR_CheckRecordingReady(wchar_t* reason,int capacity);
1 only means the current fingerprinted native host has an idle ReplayEditor-owned manager and no pending recording owner. All failures return0 with a bounded reason (capacity>0). Call before enabling scene recording. The function only reads; it never opens windows, initializes/resets managers or performs recording. It asks for Show Replay Editor（显示回放编辑器） when the manager is absent. Keep that editor open during recording; preflight is not a lifetime lease. See Research/MissionStartCrash-20261008/findings.txt and Tests/Native/Verification-v0.2.1-2026-10-08.txt.

v0.2.2 recording diagnostics
The v0.2.1 real test bound an owner and exited normally, but cache saving was
refused by the existing flush invariants. It produced an empty IPO and no header;
the old frame_count=0 was the bind snapshot, not a measured final frame count.
No successful cache load, offline frame render or video export is claimed.

The ABI and serialization guards are unchanged. BAR_GetRecordingResult adds
bind_snapshot, finalize_before, finalize_after, failed_checks and
frame_count_source. Each snapshot includes a per-field read_mask; unreadable
values are JSON null, not inferred zero. The final frame_count is updated from
a readable after/before snapshot even when serialization is refused. Diagnostic
float fields (engine dt, sample rate, interval and accumulator) are raw uint32
bits so nonfinite values cannot invalidate JSON. Current-mission singleton and
native lifecycle state are observations only; no rate/state/global is written.
Evidence: Research/phase2-native-flush-diagnostics/findings.txt.

v0.2.3 explicit native sampling preparation
  int __cdecl BAR_PrepareRecording(float fps,wchar_t* reason,int capacity);
Returns 1 only after exact host/loaded-byte, live idle editor-owned manager,
observed ReplayEditor constructor thread, no pending owner, 8-byte alignment,
committed writable page, atomic two-float store and bitwise readback checks.
The managed custom mission requests 60.0f, interval 1.0f/60.0f. Invalid/nonfinite
or out-of-range (1..240) FPS is refused. This mutates only manager+138/+13C;
state, counters, accumulator+144 and the separate +140 field are untouched.
The exact existing qFlag hook observes constructor thread; no QObject ABI guess.
No event pumping or engine call occurs between rechecking owner and writing.
Both managed start paths call preparation before EnableSceneRecording is stored.
Bind requires preparation identity/thread/rate to survive native initialization.
This does not authorize arbitrary missions, force lifecycle gates or bypass any
natural flush/save guard. Sampling configuration is retained as evidence separately
from measured cache FPS, which remains unknown. Old native DLLs without this export
cannot enable recording through the new managed code. Runtime cache/video output
still requires testing; the FPS gap is not a proven sole cause of the empty IPO.
