v0.4.0 current panel is editor scene staging; use DirectorREADME.txt and Build-DirectorPanelTests.ps1. Old PanelBridgeTests/Build-PanelTests are historical v0.3.0 file-planning tests, not current panel validation.

Render menu bridge integration / offline validation

Current UI extension: RenderPanelBridge.cpp is built into this same Menu.dll.
There are now six exports (three Menu + three Panel); see PanelREADME.txt for
the modeless Qt panel and JSON callback integration. No WinForms runtime is used.

Build RenderMenuBridge.cpp as its own x64 /MD DLL named
BannerlordAnimationRender.Menu.dll. Do not add it to the main Native.dll.
There is no moc step and no Native.dll import or native machine-code patch.

Verified SDK:
Research/phase6-panel/menu/dependencies/5.11.2/msvc2017_64
Official package URL and hashes: dependencies/provenance.txt.
Use include/, include/QtCore, include/QtGui, include/QtWidgets and lib/.
Compiler: /std:c++17 /EHsc /MD /W4 /WX /utf-8.
Qt headers may be external includes (/external:I... /external:W0).
Link Qt5Core.lib Qt5Gui.lib Qt5Widgets.lib bcrypt.lib.
Do not package SDK Qt binaries: the editor already provides Qt5.11.2.
The menu DLL normally imports Qt; it is deliberately separate so the main
Native.dll remains loadable by HostGateSmoke without any Qt installation.

Managed integration:
1. Only after the main native editor bridge initializes successfully, verify
   GetModuleHandle(Qt5Core/Qt5Gui/Qt5Widgets.dll) is nonzero. Load the menu DLL
   from its absolute module path with LoadLibraryExW. Never load it in client.
2. Resolve cdecl exports (see RenderMenuBridge.h):
   int BAR_MenuInitialize(uintptr_t nativeBase,
       void (*log)(const wchar_t*), void (*openPanel)());
   int BAR_MenuGetStatus();
   void BAR_MenuShutdown();
   Native base is GetModuleHandle(TaleWorlds.Native.dll).
3. Keep delegates strongly rooted until process exit, including after Shutdown.
   OpenPanel runs on the Qt GUI thread; the modeless Qt panel is in the same
   DLL. Do not let exceptions escape either callback.
4. Initialize=1 means queued, not installed. Status=2 confirms installation.
   Initial/main-window replacement retries run every 500ms, at most 120 tries.
   Missing QApplication is rejected immediately; the caller may retry after
   application creation. GetStatus is atomic and does not touch Qt.
5. Shutdown clears callbacks under a shared recursive mutex before queueing GUI
   removal, and cancels prior generation work. Do not FreeLibrary. Accepted
   production initialization pins this DLL until process exit as an extra guard.

Top-level action: 动画编排 (direct click, no submenu), objectName
BannerlordAnimationRender.OpenPanel. It is inserted after Help/menuHelp and
before the next existing action. Display-language changes do not affect lookup.
Strict Native derived EditWindow identity (vtable RVA 13B9AA0, inherited Qt class
QEditWindow), application+0xA0 owner equality, menuBar parent ownership, unique Help/action
names and exact supported Native/Qt identities are required; conflicts refuse.
The base QEditWindow vtable 13C6F20 is not a valid live main-window identity.
Initial/changed/final-timeout discovery logs include main-window, menubar and
Help counts/stages. No window title, pointer address or user path is logged.

Offline commands (PowerShell):
  & .\Tests\Menu\Build-And-Test.ps1
  & .\Tests\Menu\Test-MenuIdentity.ps1
  & .\Tests\Menu\Build-DirectorPanelTests.ps1
  python .\Tests\Menu\VerifyMenuImage.py --menu <built Menu.dll path>

The test-only BAR_MENU_TESTING macro exposes a C++ harness adapter, never a
production export. Never define it for a runtime build. The tests create their
own QMainWindow and run with QT_QPA_PLATFORM=offscreen. They do not load or
execute TaleWorlds.Native.dll, observe user windows, or change game files.

Verified for the identity fix: MSVC 14.51 x64 /W4 /WX harness compilation;
52 offscreen assertions, 22 shared production identity-policy assertions,
6 actual source-wiring checks, and old-base-vtable mutation rejection.
20 read-only exact Native checks; --menu adds 3 export/import checks.
The Qt fixture deliberately bypasses native identity and is marked as such in
its diagnostic log. The separate policy test does not use BAR_MENU_TESTING,
Qt or Native.dll and directly tests the production helper.
Director schema2 resource preview replaces the previous file-only panel.
See DirectorREADME.txt. Historical PanelBridgeTests.cpp/Build-PanelTests.ps1
exercise the old schema1 UI and must not be run against the new production UI.
Still unverified: actual editor menu placement, actual managed/game resource
playback, and actual editor window replacement behavior.
