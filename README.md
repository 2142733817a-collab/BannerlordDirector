# Bannerlord Director

[First shot](#your-first-shot) · [Build](#build-and-install) · [Languages](#interface-languages) · [简体中文](#简体中文) · [日本語](#日本語) · [Changelog](CHANGELOG.md)

Stage a scene in **Mount & Blade II: Bannerlord**, direct the actors and record the result from a camera you place in the game. Save several camera angles in one project and film each take separately.

**Single-player · Windows · Source v0.9.4**

This repository contains source and build tools. Build the mod before enabling it in the launcher. The target game version is Bannerlord 1.5.7. In-game performance, color and frame pacing still need testing.

## Your first shot

1. Enable the four base game modules below and **Bannerlord Director**. Open **导演模式** from the main menu, choose a video folder and select **自由选景** to enter a scene.
2. Choose **Actors → New actor** and click the ground to place the actor. Use **T** to move and **R** to rotate.
3. Hold the right mouse button to frame the scene. Select **设镜头 → 保存当前机位**. The new shot becomes the recording target.
4. Open **Record**, set a five-second duration and choose **立即录制所选镜头**. **F9** or **Esc** stops early and restores the editor. Check the MP4 in your chosen folder.
5. Save the project under **Project**. For a moving take, choose **Paths → Draw actor path**, click waypoints and press **Enter**. Add a walk clip and preview with **Play path**. Backspace removes the last point while drawing.

Windows Graphics Capture records the game window in SDR on Windows 10 version 2004 or later and Windows 11. Use windowed or borderless mode. Keep the window focused and at a fixed size. Minimizing, resizing or losing focus stops capture. You can enable game audio for individual shots. The 30-second raid preset switches cameras automatically and requests game audio. If audio is unavailable, the recording is marked as silent. Increasing output size above the window resolution scales the image.

## Build and install

| Component | Reference setup |
| --- | --- |
| Game | Bannerlord 1.5.7 on Windows |
| Required game modules | Native, SandBox Core, CustomBattle, SandBox |
| Managed build | .NET SDK and .NET Framework 4.7.2 reference assemblies |
| Native capture | Visual Studio C++ x64 build tools and Windows SDK 10.0.26100.0 |
| Tests and packaging | Mono.Cecil 0.11.6 in the NuGet cache and FFmpeg 9.0.2 essentials |

Supply the game files separately. Place the matching FFmpeg archive and extracted files at these paths relative to the repository root.

~~~text
CodexTools/External/FFmpeg/ffmpeg-release-essentials.zip
CodexTools/External/FFmpeg/Release/ffmpeg-9.0.2-essentials_build/bin/ffmpeg.exe
CodexTools/External/FFmpeg/Release/ffmpeg-9.0.2-essentials_build/bin/ffprobe.exe
CodexTools/External/FFmpeg/Release/ffmpeg-9.0.2-essentials_build/LICENSE
CodexTools/External/FFmpeg/Release/ffmpeg-9.0.2-essentials_build/README.txt
~~~

The original archive SHA-256 is `60f467265b1e312373dbcd92200c2618a74850f98d3d078e94296bb3fa2047ba`. A newer download may differ. Packaging checks executable hashes and includes the FFmpeg GPL notice and source details. Third-party components retain their own licenses.

From the repository root in Windows PowerShell, adjust the path and build.

~~~powershell
$gameRoot = 'F:\steam\steamapps\common\Mount & Blade II Bannerlord'
& .\CodexTools\Scripts\Build-GameMod.ps1 -GameRoot $gameRoot
~~~

After the build and offline checks pass, close the game and launcher and install from the same session.

~~~powershell
& .\CodexTools\Scripts\Install-Mod.ps1 -GameRoot $gameRoot
~~~

Reopen the launcher. The module ID is **BannerlordAnimationRender**.

## Interface languages

Simplified Chinese is the default. **The translation dictionary is incomplete for v0.9.4.** Validation currently stops at `素材库`. Apply translations only after validation passes. The optional [Python 3 tool](localize.py) targets static labels in the scene picker and workspace. Dynamic messages, the main menu and game content keep their existing language. Translations and layout still need in-game testing.

With the game closed, run the first command to validate the dictionaries and XML without writing files. Run the second to apply English to the installed mod. Substitute **ja** for Japanese or **zh-Hans** to restore Simplified Chinese.

~~~powershell
py -3 .\localize.py en
py -3 .\localize.py en --game "$gameRoot"
~~~

Use the same source revision as the installed build. The tool refuses unfamiliar XML edits. Reapply after reinstalling. To contribute another language, add a translation to each LABELS entry, insert the matching language code before zh-Hans in LANGUAGES and run the validation command. Check button widths in both screens.

## 简体中文

《骑马与砍杀 II：霸主》单人导演 Mod，当前版本 **v0.9.4**，目标游戏 **1.5.7**。启动器启用原版模块 Native、SandBox Core、CustomBattle、SandBox 和 **Bannerlord Director** 即可。导演本身不需要 Harmony、ButterLib、UIExtenderEx 或 MCM。其他 Mod 如有依赖可保留这四项。

主菜单的“导演模式”可以新建独立场景。已有单人任务可按 Esc 选择“导演模式”，也可直接按 **F10**。在顶部“偏好设置”改键、调整镜头与路线默认值。设置保存在用户文档的 `Mount and Blade II Bannerlord/Configs/BannerlordDirector/director.json`，首次使用恢复默认值，旧 MCM 设置不自动迁移。已保存的编排和视频目录沿用原有位置。

[完整操作与验收说明](CodexTools/README.md)涵盖视口导航、人物变换、路线绘制及录制。选中导演演员后用 **T** 移动、**R** 旋转、**V** 回到选择、**F** 聚焦。左侧人物和镜头可以分别滚动，右侧检查器按任务切换。通过“布局”可以收起侧栏，图标和文字按钮保持紧凑尺寸。

从主菜单打开导演模式后，按拍摄目的选入口。**海寇入侵斯特吉亚**和**导入预设**进入专用拍摄面板。**自由选景**打开地图列表，进入后可用顶部“放人物、画路线、设镜头、录制”等工具。左右侧栏可以收起，空的对象列表会自动隐藏。每个工具上方都会提示下一步。

拍固定镜头时，先按住右键取景，点“设镜头 → 保存当前机位”，再点“去录制 → 立即录制所选镜头”。独立场景的自由视角为 65°，按住 Shift 仅加快飞行。预览和录制使用所选镜头自己的视野角度，结束后回到编辑视角。

[中文图解手册](CodexTools/output/pdf/骑砍2导演模式使用手册-v0.9.4.pdf)提供快速拍摄、预设导入、镜头设置和常见问题的操作步骤。

### 直接拍摄《海寇入侵斯特吉亚》

录制支持从 Steam 官方启动器进入的单人游戏。v0.9.4 使用原版部队生成流程，待命时暂停 AI，第 8 秒恢复。近景会跟住前排人物，双方靠近后再取两人中间。

1. 在主菜单打开“导演模式”，首次使用时确认本地视频目录。
2. 选择“海寇入侵斯特吉亚”，然后点“进入拍摄”。预设会选中斯特吉亚城堡和一级城墙，右侧墙段破损，左侧保留。双方各 16 人，在城外布阵。
3. 等待右侧显示“双方已就位”，点“录制 30 秒”。开场远景 7 秒，跟拍 8 秒，近景 15 秒。第 8 秒下达冲锋指令。录制自动收尾，按 F9 或 Esc 可提前结束。要再拍一遍，先点“重新布阵”。

预设使用游戏内人物、动作、声音和场景。它在一次窗口采集中自动切镜，目标为 1920×1080、30 帧/秒。它会请求录制游戏进程的声音，普通镜头可单独开关。音频不可用时会明确标记无声视频。实机画面、原版 AI 表现和声音仍需在游戏中验收。

在导演模式首页点“导入预设”可读取[示例 JSON](CodexTools/Source/Presets/SeaRaid.json)或录制目录里的 `preset.json`。可用字段和录制条件见[短片操作说明](CodexTools/README.md#短片预设)。

本版在进入独立场景之前检查选中地图的 XML。若提示损坏，可直接留在选图页改选其他地图。对原版地图，可在备份自改文件后用 Steam 验证游戏文件完整性。Mod 不写入原版地图。

### 本地构建条件

需要 Windows、.NET SDK、.NET Framework 4.7.2 引用程序集、Visual Studio C++ x64 构建工具和 Windows SDK 10.0.26100.0。需准备对应版本的原版单人游戏文件。隔离构建测试只复制原版引用、接口依赖和清单到测试目录，游戏 DLL 不随仓库分发。

构建和安装命令见上方 [Build and install](#build-and-install)。

## 日本語

シングルプレイで人物や部隊を配置し、カメラを設置して撮影する MOD です。v0.9.4 の翻訳辞書は未完成です。メインメニューの「导演模式」から保存先を指定し、「自由选景」でシーンを選びます。右クリックしたまま構図を決め、「设镜头 → 保存当前机位」でカメラを保存します。「去录制 → 立即录制所选镜头」で録画を開始し、F9 または Esc で停止します。ゲーム音声の録音は切り替えられます。

## Source map

- [Source](CodexTools/Source) contains the mod, UI prefabs and window capture code. Older editor experiments are kept for reference.
- [Scripts](CodexTools/Scripts) and [Tests](CodexTools/Tests) cover building, installation and verification. Check machine-specific paths before running older utilities.
- [UI templates](CodexTools/Releases/ui-source-v0.7.3) are inputs for UI generation. ModulePackage holds local build output.

Keep game files, third-party downloads, build output, videos, personal settings and logs out of commits.
