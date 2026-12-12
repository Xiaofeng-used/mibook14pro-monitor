# CPU 传感器悬浮窗

一个仅面向 Windows 的轻量悬浮窗，用于在游戏、代码编译或其他高负载场景中实时查看：

- CPU Package 功耗（W）
- 所有 CPU 核心中的最高温度（°C）
- Xiaomi Book Pro 14（TM2424）双风扇转速（RPM；默认显示较高的一侧，右键可切换为左右风扇分别显示）

<p align="center">
  <img src="docs/overlay.png" width="400" alt="悬浮窗截图：CPU 功耗、最高温度与左右风扇转速">
</p>

## 使用

1. 双击 `CpuPowerTempOverlay.exe`，接受 Windows 管理员权限提示。读取 CPU 底层传感器通常需要该权限。
2. 首次运行若提示缺少 PawnIO，右键悬浮窗并选择“安装 PawnIO 传感器驱动”，确认后完成官方驱动安装。
3. 按住悬浮窗任意位置拖动；拖动右下角缩放手柄可调整窗口大小。缩小到紧凑尺寸时会自动只显示数值，放大后恢复标题、名称、单位和状态提示。
4. 右键悬浮窗，在“显示内容”中可分别勾选 CPU 功耗、最高温度和风扇转速，任意单项或组合均可显示。
5. 右键悬浮窗，在“显示内容”中勾选“分别显示左右风扇转速”后，风扇区域会从单行较高值展开为“左风扇”“右风扇”两行；取消勾选恢复单行显示。鼠标悬停在风扇数值上可查看左右两侧转速。
6. 三项全部取消时悬浮窗会隐藏；通过系统托盘图标右键的“显示内容”重新勾选任意一项即可恢复。
7. 右键悬浮窗还可切换刷新频率、开启鼠标点击穿透或退出。
8. 开启点击穿透后，通过系统托盘图标右键可关闭穿透；双击托盘图标可隐藏或显示悬浮窗。
9. 点击标题栏右侧“曲线”，可展开或收起最近 5 分钟的最高核心温度与 CPU 封装功耗曲线；托盘菜单也提供相同开关。

右键菜单中的风扇显示开关：

<p align="center">
  <img src="docs/context-menu.png" width="640" alt="右键菜单：显示内容 → 分别显示左右风扇转速">
</p>

默认每秒刷新一次。最高温度升高时会立即显示；降低时使用约 20%/秒的指数平滑，减少瞬时最热核心在线程切换时造成的跳动。温度达到 80°C 时显示橙色，达到 90°C 时显示红色。

历史曲线始终按时间保留最近 5 分钟，改变刷新频率不会改变历史时长。温度曲线记录原始最高核心读数以保留真实峰值，主界面的大号温度数字继续使用“快升慢降”平滑显示。

> 无边框窗口或无边框全屏游戏可以正常显示悬浮窗。Windows 独占全屏模式可能会遮住普通置顶窗口，此时请将游戏切换为“无边框全屏”。

## 构建

需要 Windows 10/11 和 .NET 8 SDK。在 PowerShell 中执行：

```powershell
.\build.ps1
```

脚本会先运行传感器聚合契约测试，再生成框架依赖的单文件程序：

```text
artifacts/win-x64/CpuPowerTempOverlay.exe
```

框架依赖版本需要目标电脑安装 [.NET 8 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/8.0)。若需要复制到未安装 .NET 的电脑，可生成体积较大的自包含版本：

```powershell
.\build.ps1 -SelfContained
```

## 传感器规则

- 温度优先读取硬件暴露的 `CPU Core Max`；否则对所有单核心温度取最大值。部分 AMD CPU 不暴露单核心温度，此时回退到 `Tctl/Tdie` 或 Package 温度。
- 功耗优先读取 `CPU Package`，AMD 平台缺少该传感器时回退到 `CPU PPT`，避免把各功耗子项相加后重复计数。
- TM2424 风扇读取仅映射 `0xFE0B0300` 的 256 字节只读窗口，并读取偏移 `0x69`、`0x6B` 的两个 16 位转速值；代码不包含 EC 写入操作。
- 不同 CPU 和虚拟机暴露的传感器不同。硬件不提供某项时，界面会显示 `--`。

### TM2424 风扇模块

TM2424 风扇模块（`XiaomiTm2424Fan`）已合入 [PawnIO 官方模块仓库](https://github.com/namazso/PawnIO.Modules)，并随 [PawnIO.Modules 0.2.12](https://github.com/namazso/PawnIO.Modules/releases/tag/0.2.12) 以官方签名发布。本项目直接内嵌该版本的已签名模块，由 PawnIO 正式驱动校验签名后加载；无需关闭 Secure Boot、内存完整性或修改 Windows 启动配置，也无需单独安装模块或驱动以外的组件。

模块只读取 EC 共享内存中的两个 16 位转速值，不包含任何 EC 写入操作。`src/CpuPowerTempOverlay/PawnIoModules` 中保留了与上游 0.2.12 一致的模块源码，便于审阅；`build.ps1` 会在构建前校验内嵌模块的 SHA-256 和签名长度，防止被未签名或篡改的二进制替换。

若界面提示“风扇转速（模块加载失败）”，通常说明 PawnIO 驱动过旧或安装不完整，右键悬浮窗选择“安装 PawnIO 传感器驱动”更新后即可恢复。

传感器读取使用 [LibreHardwareMonitor](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor)。新版 LibreHardwareMonitor 需要 [PawnIO](https://github.com/namazso/PawnIO.Setup) 内核驱动访问 CPU 底层传感器；本工具内嵌固定的官方 2.2.0 安装器，仅在用户主动确认后运行。构建时会同时校验安装器的 SHA-256 和 Windows 数字签名，运行前会再次校验 SHA-256。

工具运行时不联网，也不会保存或上传监控数据。PawnIO 安装后会保留在系统中，可通过 Windows“设置 → 应用 → 已安装的应用”卸载。
