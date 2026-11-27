# Beacon Launcher

Windows 免安装的 Minecraft Java 版启动器（WIP）。.NET 10 / C# / Avalonia，GPLv3。

## 功能

- 扫描游戏文件夹与版本，生成启动计划
- 离线登录 / 微软正版登录
- 启动游戏，写入日志并检测崩溃
- 修复缺失或损坏的客户端、库、资源文件，支持官方 / BMCLAPI / 自动镜像
- 旧版（1.6 及更早）资源目录映射，启动前自动补齐 virtual / resources 结构
- 多线程下载；大文件自动分段并行，资源对象使用更高并发
- 独立任务页，集中查看下载、安装与修复进度
- 鼠标第 4 键按操作历史返回上一个页面、栏目或详情
- 启动器自动更新：检查 GitHub Releases、清单签名校验、下载后自动替换并重启
- 全局设置、实例隔离、无边框界面

支持原版 / Fabric / Forge / NeoForge 安装，以及 CurseForge / Modrinth 的 Mod、整合包、资源包、光影、数据包和地图浏览与安装。Java 由启动器检测并选择，需自行安装。

## 构建

```powershell
dotnet build Beacon.sln -c Debug
dotnet test Beacon.sln -c Debug
dotnet run --project src\Beacon.App -c Debug
```

## 发布与自动更新

更新清单和安装包通过 GitHub Releases 分发，每个版本上传三个文件：

- `BeaconLauncher-<版本>-win-x64.exe`
- `latest.json`
- `latest.json.sig`

更新源和签名公钥在 `src/Beacon.Core/Updates/UpdateTrust.cs` 中配置。发布前先生成一次签名私钥并备份：

```powershell
build\generate-update-key.ps1
```

私钥保存在 `build/update-signing-key.local.pem`，已被 Git 忽略。私钥丢失后，已安装的启动器将无法验证后续更新。

生成发布文件：

```powershell
build\release.ps1 -Version 0.3.0 -Notes "更新内容" -Repository owner/repo
```

脚本会把版本写入二进制、重命名安装包、生成清单并用私钥签名。把输出目录里的三个文件上传到标签为 `v0.3.0` 的 GitHub Release。`UpdateTrust.DefaultManifestUrl` 必须指向同一个仓库的 `releases/latest/download/latest.json`。

第三方许可证见 `THIRD-PARTY-NOTICES.md`。

本项目与 Mojang Studios 或 Microsoft 无关。
