# Bannerlord Director

[First shot](#your-first-shot) · [Build](#build-and-install) · [Languages](#interface-languages) · [简体中文](#简体中文) · [日本語](#日本語) · [Changelog](CHANGELOG.md)

Stage a scene in **Mount & Blade II: Bannerlord**, direct the actors and record the result from a camera you place in the game. Save several camera angles in one project and film each take separately.

**Single-player · Windows · Source v0.8.12**

This repository contains source and build tools. Build the mod before enabling it in the launcher. The project notes report a successful build and offline checks with Bannerlord 1.5.7. In-game performance, color and frame pacing still need testing.

## Your first shot

1. Enable the four dependencies below and **Bannerlord Director**. Open **导演模式** from the main menu, choose a video folder and enter a scene.
2. Choose **Actors → New actor** and click the ground to place the actor. Use **W** to move and **E** to rotate.
3. Hold the right mouse button to frame the scene. Select **Shots → Add shot**. The new shot becomes the recording target.
4. Open **Record**, set a five-second duration and choose **Record shot now**. **F9** or **Esc** stops early and restores the editor. Check the MP4 in your chosen folder.
5. Save the project under **Project**. For a moving take, choose **Paths → Draw actor path**, click waypoints and press **Enter**. Add a walk clip and preview with **Play path**. Backspace removes the last point while drawing.

Windows Graphics Capture records the game window in SDR on Windows 10 version 2004 or later and Windows 11. Use windowed or borderless mode. Keep the window focused and at a fixed size. Minimizing, resizing or losing focus stops capture. Output is **silent H.264 MP4**, one shot at a time. Increasing output size above the window resolution scales the image.

## Build and install

| Component | Reference setup |
| --- | --- |
| Game | Bannerlord 1.5.7 on Windows |
| Required mods | Harmony 2.4.2.248, ButterLib 2.12.0, UIExtenderEx 3.0.3, MCM 5.13.1 |
| Managed build | .NET SDK and .NET Framework 4.7.2 reference assemblies |
| Native capture | Visual Studio C++ x64 build tools and Windows SDK 10.0.26100.0 |
| Tests and packaging | Mono.Cecil 0.11.6 in the NuGet cache and FFmpeg 9.0.2 essentials |

Supply the game and dependencies separately. Place the matching FFmpeg archive and extracted files at these paths relative to the repository root.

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

Simplified Chinese is the default. The optional [Python 3 tool](localize.py) switches 131 static labels in the scene picker and workspace. Dynamic messages, the main menu and game content keep their existing language. Translations and layout still need in-game testing.

With the game closed, run the first command to validate the dictionaries and XML without writing files. Run the second to apply English to the installed mod. Substitute **ja** for Japanese or **zh-Hans** to restore Simplified Chinese.

~~~powershell
py -3 .\localize.py en
py -3 .\localize.py en --game "$gameRoot"
~~~

Use the same source revision as the installed build. The tool refuses unfamiliar XML edits. Reapply after reinstalling. To contribute another language, add a translation to each LABELS entry, insert the matching language code before zh-Hans in LANGUAGES and run the validation command. Check button widths in both screens.

## 简体中文

这是《骑马与砍杀 II：霸主》的单人导演模组源码。按上方步骤编译安装后，启用四前置和 Bannerlord Director。从主菜单进入「导演模式」，选择视频目录和场景。在「人物」页新建并放置演员，按住右键取景，点击「镜头 → 添加镜头」，再点「录制 → 立即录制所选镜头」。按 F9 或 Esc 停止。每次录制一个镜头，MP4 无音轨。默认使用简体中文，语言工具可切换部分界面文字。[中文操作与版本记录](CodexTools/README.md)

## 日本語

シングルプレイで人物や部隊を配置し、カメラを設置して撮影する MOD です。上記の手順でビルドしてインストールし、言語設定で **ja** を指定します。メインメニューの「导演模式」から保存先とシーンを選びます。「人物 → 人物作成」で人物を配置し、右クリックしたまま構図を決めます。「カメラ → カット追加」を選び、「録画 → 今すぐ録画」で開始します。F9 または Esc で停止します。動画は 1 カットずつ音声なしの MP4 で保存されます。一部の表示は中国語のままです。

## Source map

- [Source](CodexTools/Source) contains the mod, UI prefabs and window capture code. Older editor experiments are kept for reference.
- [Scripts](CodexTools/Scripts) and [Tests](CodexTools/Tests) cover building, installation and verification. Check machine-specific paths before running older utilities.
- [UI templates](CodexTools/Releases/ui-source-v0.7.3) are inputs for UI generation. ModulePackage holds local build output.

Keep game files, third-party downloads, build output, videos, personal settings and logs out of commits.
