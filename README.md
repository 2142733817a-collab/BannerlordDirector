# Bannerlord Director

《骑马与砍杀 II：霸主》单人导演 Mod 的源码仓库。项目提供场景内人物、路线和镜头控制，以及所选单镜头的视频录制。当前源码版本为 **v0.8.12**，已针对游戏 **1.5.7** 和对应前置完成编译与离线检查；实际游戏运行尚待验证。

进入场景后默认打开人物页。顶部可直接切换环境、人物、路线、镜头和录制，独立战场另有布阵页。左侧选择场景对象，右侧编辑当前任务。项目名称、保存和载入集中在“项目”菜单。拍一个固定镜头时，在视口取景，点“镜头 → 添加镜头”，再点“录制 → 立即录制所选镜头”。

当前录制通过 Windows Graphics Capture 采集游戏窗口：一次录制一个镜头，支持停止后恢复导演界面。窗口采集的实际游戏帧率、闪烁和颜色仍需在目标机器实测；编码器离线测试不能替代游戏内验收。当前 MP4 不含音轨。

## 目录

- `CodexTools/Source`：Mod、界面和窗口采集器源码；旧编辑器实验源码保留供参考，不进入当前游戏 Mod。
- `CodexTools/Scripts`：构建、验证及安装脚本。
- `CodexTools/Tests`：项目测试代码、脚本和界面交互基准。
- `CodexTools/Releases/ui-source-v0.7.3`：生成界面时需要的两个项目模板。
- `CodexTools/README.md`：功能、操作和历史版本说明。
- `ModulePackage`：本地构建输出位置；仓库只保留空目录，不包含可直接安装的 Mod 二进制。

## 本地构建条件

需要 Windows、.NET SDK、.NET Framework 4.7.2 引用程序集、Visual Studio C++ x64 构建工具和 Windows SDK 10.0.26100.0。需准备兼容版本的《骑马与砍杀 II：霸主》以及 Harmony **2.4.2.248**、ButterLib **2.12.0**、UIExtenderEx **3.0.3**、MCM **5.13.1** 四前置；游戏和前置 DLL 不随仓库分发。

测试使用 NuGet 缓存中的 `Mono.Cecil` **0.11.6**。录制测试和打包还需要自行准备匹配的 FFmpeg **9.0.2 essentials** 归档及解压内容：

```text
CodexTools/External/FFmpeg/ffmpeg-release-essentials.zip
CodexTools/External/FFmpeg/Release/ffmpeg-9.0.2-essentials_build/bin/ffmpeg.exe
CodexTools/External/FFmpeg/Release/ffmpeg-9.0.2-essentials_build/bin/ffprobe.exe
CodexTools/External/FFmpeg/Release/ffmpeg-9.0.2-essentials_build/LICENSE
CodexTools/External/FFmpeg/Release/ffmpeg-9.0.2-essentials_build/README.txt
```

脚本核对 FFmpeg 可执行文件的 SHA-256，打包时会附带其 GPL 许可证和来源说明。旧版归档的 SHA-256 为 `60f467265b1e312373dbcd92200c2618a74850f98d3d078e94296bb3fa2047ba`；上游“latest”下载地址可能更新，不能假定始终指向相同版本。外部依赖及其许可由各自的权利人管理。

在 Windows PowerShell 中进入 `CodexTools` 后构建：

```powershell
$gameRoot = 'F:\steam\steamapps\common\Mount & Blade II Bannerlord'
& .\Scripts\Build-GameMod.ps1 -GameRoot $gameRoot
```

构建和离线检查成功后，安装到指定的游戏目录：

```powershell
& .\Scripts\Install-Mod.ps1 -GameRoot $gameRoot
```

部分历史研究脚本和测试仍依赖本机工具或默认路径；使用前请查看相应脚本参数。不要将游戏文件、下载的第三方工具、构建输出、录制视频、用户数据和日志提交到仓库。项目没有在此指定开源许可证。
