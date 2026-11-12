# Beacon.App 结构

根目录只放应用启动与工程文件，UI 按功能分组，避免后续页面变多后堆在一起。

## 根目录

| 文件 | 职责 |
|---|---|
| `App.axaml(.cs)` | Avalonia 应用入口、全局资源、创建主窗口 |
| `Program.cs` | 进程入口、Avalonia 初始化 |
| `app.manifest` | DPI 等 Windows 清单 |
| `Beacon.App.csproj` | 工程文件 |

## 目录

| 目录 | 职责 |
|---|---|
| `Views/MainWindow.*` | 主窗口：标题栏、导航、侧栏宿主、页面切换、启动流程 |
| `Views/Home/` | 主页内容与主页侧栏 |
| `Views/Account/` | 账号管理（离线 + 微软登录） |
| `Views/Instance/` | 实例管理（文件夹、版本、修复） |
| `Views/Settings/` | 全局设置内容与设置侧栏 |
| `Views/Download/` | 下载页内容、侧栏与各子项的加载状态 |
| `Services/` | 应用级服务（`LauncherContext`、窗口尺寸存储） |
| `Styles/` | 全局样式（`dialog-*` 等） |
| `Animations/` | 页面/侧栏/指示块动画、六边形加载动效 |
| `Assets/` | 应用图标与静态资源 |

## 预留扩展位

后续按需要创建，不要提前堆空文件：

- `Views/More/`：更多页目前是 MainWindow 中的空白占位，需要时再拆到此目录
- `Views/Shared/`：通用控件、模态框、布局片段
- `ViewModels/`：当前 UI 使用 code-behind；页面复杂度上升后再引入 MVVM
- `Converters/`：值转换器

## 新增页面

1. 在 `Views/<Feature>/` 下创建 `XxxView.axaml` 和 `XxxView.axaml.cs`
2. `x:Class` 与命名空间使用 `Beacon.App.Views.<Feature>`
3. 在 `MainWindow` 中注册页面与侧栏，并补对应 `using`
