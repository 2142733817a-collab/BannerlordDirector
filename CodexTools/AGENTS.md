# Animation renderer project

- Runtime distribution belongs in ModulePackage/BannerlordAnimationRender. Source, builds, research, scripts, tests, external tools and evidence belong in CodexTools.
- After completing and verifying each version, automatically run Scripts/Install-Mod.ps1 to overwrite this module in F:\steam\steamapps\common\Mount & Blade II Bannerlord\Modules\BannerlordAnimationRender. The user has authorized this for every version; do not ask again. Copy only the verified runtime package, never CodexTools or another module. If the editor is running or files are locked, retain the verified package and report that installation awaits editor exit; do not claim the update was installed or force an active DLL replacement.
- Keep EditorChinese separate and untouched. Module id: BannerlordAnimationRender; initial version: 0.1.0.
- User now operates the computer and requests code work only. Do not read/control windows or take screenshots unless the user explicitly renews authorization. Windows-MCP remains installed; its persistent client was stopped. No crash upload.
- Native patches must check exact binary fingerprint and expected bytes, fail closed on unsupported binaries, and log activation. Never suppress arbitrary engine assertions or force null scene pointers into initialized state.
- Current deliverable is a pure singleplayer game Mod. The main menu opens scene selection then an independent director Mission; an existing Mission's Esc menu opens a panel and returns to the same Mission. Do not ship editor Qt bridges, editor native patches, or require the Modding Kit. Preserve previous editor source/runtime in releases for reference.
- Reuse plain resource catalogs and route timing data. Standalone actors are visual templates without campaign casualty origins. Existing Mission access must not exit/reload the Mission, swap the main agent, or modify campaign character equipment.
- Recording/export support must be described separately and only claimed after real output validation.
- Delegate independent work where useful and independently verify. Agents own assigned files; do not concurrently edit shared scripts.
- Build/syntax tests do not prove editor behavior or video export. Reports must state evidence and remaining limitations.
