# Beacon Launcher

Windows 免安装的 Minecraft Java 版启动器（WIP）。.NET 10 / C# / Avalonia，GPLv3。

## 功能

- 扫描游戏文件夹与版本，生成启动计划
- 离线登录 / 微软正版登录
- 启动游戏，写入日志并检测崩溃
- 修复缺失或损坏的客户端、库、资源文件，支持官方 / BMCLAPI / 自动镜像
- 多线程下载；大文件自动分段并行，资源对象使用更高并发
- 全局设置、实例隔离、无边框界面

支持原版 / Fabric / Forge / NeoForge 安装，以及 CurseForge / Modrinth 的 Mod、整合包、资源包、光影、数据包和地图浏览与安装；Java 下载尚未接入。

## 构建

```powershell
dotnet build Beacon.sln -c Debug
dotnet test Beacon.sln -c Debug
dotnet run --project src\Beacon.App -c Debug
```

第三方许可证见 `THIRD-PARTY-NOTICES.md`。

本项目与 Mojang Studios 或 Microsoft 无关。
