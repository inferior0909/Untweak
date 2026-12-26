<div align="center">

# Untweak

**开源、透明、100% 可逆、基于实证的 Windows 10/11 游戏环境体检与优化工具**

![Platform](https://img.shields.io/badge/Windows-10%20%7C%2011%20x64-0078D4?logo=windows&logoColor=white)
![Runtime](https://img.shields.io/badge/.NET%20Framework-4.8-512BD4?logo=dotnet&logoColor=white)
![License](https://img.shields.io/badge/License-GPL--3.0--only-2F5A91)
![Language](https://img.shields.io/badge/Language-%E4%B8%AD%E6%96%87%20%7C%20English-4C5561)

**简体中文** · [English](README.en.md) · [推荐依据与 31 条参考资料](docs/DESIGN_AND_EVIDENCE.md)

</div>

---

## 为什么选择 Untweak？

市面上的“一键游戏优化器”常常把一堆来路不明的批处理塞进系统，顺手关掉安全防护、虚拟内存甚至搜索服务，出问题后也无法完整恢复。Untweak 的做法恰恰相反：

| 原则 | 具体做法 |
| :--- | :--- |
| **先只读体检，不乱改** | 普通权限启动，零改动读完 16 项硬件、显示、电源、存储、网络与安全状态。只有你点击「应用」时才按需申请管理员权限。 |
| **100% 精准可逆** | 首次修改任意一项前自动保存原始快照（永不覆盖基线）；支持单项还原、一键全部还原，也支持一键创建系统还原点。 |
| **有据可查，拒绝玄学** | 每项推荐值都有微软官方文档、硬件评测或驱动说明对照（见 [设计依据文档](docs/DESIGN_AND_EVIDENCE.md)），绝不碰安全红线。 |
| **自带前后实测对比** | 内嵌 Intel 开源 [PresentMon v2.6.1](https://github.com/GameTechDev/PresentMon)，按 `优化前 → 应用更改 → 优化后` 三步量化帧率、1% Low 与延迟变化。 |
| **纯净单文件，零依赖** | 纯 64 位 C# + WPF，基于 Windows 自带的 `.NET Framework 4.8`。无第三方界面库、无内核驱动、无临时 `.bat`/`.ps1` 脚本。 |

---

## 界面预览

| 系统体检（浅色中文） | Windows 优化（浅色中文） |
| :---: | :---: |
| ![系统体检](docs/screenshots/checkup.png) | ![Windows 优化](docs/screenshots/windows_tweaks.png) |
| **显卡设置（深色中文 · NVIDIA）** | **效果验证（浅色中文）** |
| ![显卡设置](docs/screenshots/gpu_nvidia.png) | ![效果验证](docs/screenshots/verify.png) |

> 界面支持 **浅色 / 深色主题** 与 **简体中文 / English** 一键切换，首次启动自动跟随系统设置。

---

## 核心功能

### 1. 系统体检（16 项只读检测）
普通权限启动即完成检测，待处理项置顶展示并附带 `?` 分步操作指引；显卡、处理器、内存、显示器、系统盘与网络以硬件卡片直观呈现，支持一键创建系统还原点、打开系统保护、打开备份目录与启用 SSD TRIM。

<details>
<summary>展开查看全部 16 项检测内容</summary>

- 设备形态（台式机 / 笔记本）
- 系统状态（全新安装 / 日常使用中）
- 显示器当前刷新率 vs 最高可用刷新率
- 可变刷新率（VRR / G-SYNC / FreeSync）
- Resizable BAR / SAM 状态（纯原生接口检测，无需内核驱动）
- 硬件加速 GPU 计划（HAGS）
- 内存容量、通道数（单 / 双通道）与运行频率
- 当前电源计划与异构处理器兼容提示（AMD 双 CCD X3D / Intel 大小核）
- 处理器型号
- 独立显卡型号与官方驱动接口状态
- 鼠标加速（提高指针精确度）
- 固态硬盘 TRIM 状态（仅检测 NTFS）
- 系统盘剩余空间
- 虚拟内存（Pagefile）是否被禁用
- 网络类型（有线 / Wi-Fi）与协商速率（识别百兆慢线）
- 反作弊安全项（Secure Boot 安全启动与 HVCI 内存完整性，仅只读展示）

</details>

### 2. Windows 优化（16 项）
全部开关语义统一（「开」即开启对应 Windows 功能），优先使用原生系统接口与用户级设置，自动根据系统版本与处理器架构启用保护锁定。提供「全部设为推荐」、放弃未应用更改、单项还原与全部还原。

<details>
<summary>展开查看全部 16 项设置</summary>

- **常规与电源**：电源计划与电源模式（平衡 + 最佳性能；AMD 双 CCD X3D 自动隐藏高性能 / 卓越性能）、游戏模式（X3D 开启时自动锁定）、后台录制（GameDVR，X3D 上仅关闭回放缓冲）
- **输入设备**：提高指针精确度（鼠标加速）、经典 11 格鼠标指针速度滑块、粘滞键 / 筛选键 / 切换键弹窗
- **图形与音频**：检测到通信活动时、窗口化游戏优化（低于 Win11 22H2 自动锁定）、硬件加速 GPU 计划（低于 Win10 2004 自动锁定）
- **系统行为**：Windows 更新传递优化（WMI + `HKU\S-1-5-20`，仅关闭 P2P 上传）、动画效果与透明效果、系统推荐与广告提示（区分 Win10 / Win11）
- **进阶选项**：Windows 搜索索引（WSearch）、合并系统服务进程（SvcHost）、后台电源节流（EcoQoS）、Game Bar 快捷呼出（无原生 `Win+G` 单独开关，永久锁定并给出操作指引）

</details>

### 3. 显卡设置（官方驱动接口直连）
自动识别独立显卡并直接调用官方公开接口读写全局设置，无需在第三方控制面板里反复翻找。未检测到受支持的独显驱动时自动提示并禁用写入按钮。

- **NVIDIA（`nvapi64.dll` · 14 项）**：顶部内置「打开 / 下载 NVIDIA App」快捷入口与说明引导；G-SYNC 状态会实时联动「垂直同步」与「最大帧速率」的推荐值。驱动未向第三方开放的选项（如新驱动下的低延迟模式、缩放模式与缩放设备）会自动锁定并给出明确指引。
- **AMD（`amdadlx64.dll` · 10 项 · 实验性支持）**：覆盖 Anti-Lag、关闭常见副作用选项、FreeSync（联动等待垂直刷新与 FRTC）、Enhanced Sync、缩放模式、各向异性过滤、形态抗锯齿与曲面细分模式。
  > **提示**：目前缺乏 AMD 独显真机环境，读写与还原暂标记为**实验性支持**，欢迎 A 卡用户提交 Issue 反馈实测结果。

<details>
<summary>展开查看 NVIDIA 与 AMD 完整设置列表</summary>

**NVIDIA（14 项）**
低延迟模式 · 电源管理模式 · 着色器缓存大小 · G-SYNC · 垂直同步（含 Fast Sync / 自适应 / 自适应半刷新率）· 最大帧速率 · 首选刷新率 · 缩放模式（锁定指引）· 缩放设备（锁定指引）· 各向异性过滤（含关）· 纹理过滤 - 质量 · 抗锯齿 - FXAA · 线程优化 · Vulkan/OpenGL 现行方法

**AMD（10 项，实验性）**
Radeon Anti-Lag · 关闭常见副作用选项 · FreeSync · 等待垂直刷新 · 帧率目标控制（FRTC）· Radeon Enhanced Sync · 缩放模式 · 各向异性过滤 · 形态抗锯齿（MLAA）· 曲面细分模式

</details>

### 4. 效果验证（内置 PresentMon v2.6.1）
内嵌 Intel 开源 [PresentMon v2.6.1](https://github.com/GameTechDev/PresentMon)（MIT 协议）。提权后释放至管理员受保护目录 `%ProgramData%\Untweak\bin` 并严格校验 SHA-256 指纹。

按照 **① 优化前 → ② 应用更改 → ③ 优化后** 三步操作：进入游戏后按 `F11` 自动采集 60 秒（结束时会有提示音），自动生成包含 **平均帧数、1% Low、P99 帧时间、显示延迟、显卡帧时间、处理器帧时间** 的对比报告。

---

## 绝不触碰的安全红线

| 拒绝修改的项目 | 原因 |
| :--- | :--- |
| 安全启动（Secure Boot） | 现代反作弊与系统启动安全的基础 |
| 内存完整性（VBS / HVCI） | Windows 核心防护，部分反作弊明确依赖 |
| Windows Defender 杀毒 | 不拿系统安全换取虚无缥缈的帧率 |
| Windows Update 核心更新 | 仅提供关闭后台 P2P 上传选项，不影响正常更新 |
| 系统商店与已装软件 | 不做激进精简，不卸载用户软件 |
| 全局关闭全屏优化（FSO） | 微软遥测证实 FSO 性能不亚于甚至优于独占全屏 |
| 关闭虚拟内存（Pagefile） | 易导致大型游戏和软件闪退 |
| 禁用 `SysMain` | 对游戏帧率无实际益处，反而可能拖慢日常加载 |
| 无依据的网络 / 网卡注册表 | 拒绝来源不明的 TCP “神油”参数 |
| 第三方内核驱动与临时脚本 | 零内核驱动、零 `.bat` / `.ps1` 落地脚本 |

---

## 备份与精准还原

1. **系统级备份**：体检页支持一键调用 Windows 原生 `SRSetRestorePointW` 创建系统还原点。
2. **工具级快照**：首次修改任意一项前，会先将其原始状态写入 `%LocalAppData%\Untweak\backup_snapshot.json`（原子写入，且**永不覆盖最初那份基线**）。
3. **三态精准还原**：

| 修改前的原始状态 | 还原时的行为 |
| :--- | :--- |
| 原本不存在 / 驱动默认值 | 直接删除新增覆盖，绝不乱写 `0` |
| 系统或驱动预定义值 | 恢复为预定义默认值 |
| 用户自定义过的值 | 原样写回最初的值 |

---

## 下载、校验与本地构建

### 直接下载
前往本仓库的 **Releases** 页面下载最新的 `Untweak.exe` 与 `SHA256SUMS.txt`（单文件绿色版，无需安装，也不需要附带 `.config`）。

在 PowerShell 中核对校验值：

```powershell
Get-FileHash .\Untweak.exe -Algorithm SHA256
```

将其输出与 `SHA256SUMS.txt` 中的哈希值对比一致后即可放心运行。

### 从源码构建

环境要求：Windows 10/11 + `.NET SDK`（如 .NET 8 SDK），编译目标为系统预装的 `.NET Framework 4.8`（x64）。

```powershell
dotnet build Untweak.csproj -c Release
```

输出文件位于 `bin\Release\net48\Untweak.exe`。

运行只读自检（不会修改任何系统设置）：

```powershell
.\bin\Release\net48\Untweak.exe --self-check
```

---

## 常见问题（FAQ）

<details>
<summary><b>首次打开弹出 Windows SmartScreen“已保护你的电脑”怎么办？</b></summary>

开源个人项目未购买昂贵的商业代码签名证书，未签名的 `.exe` 首次下载运行时 Windows 会弹出提示。你可以核对 Releases 附带的 `SHA256SUMS.txt`，或直接拉取源码在本地自行编译。

</details>

<details>
<summary><b>使用 Untweak 会触发游戏反作弊封号吗？</b></summary>

Untweak 不注入任何游戏进程、不加载内核驱动、不修改游戏文件，也绝不关闭安全启动与内存完整性。效果验证功能使用 Intel 官方开源的 PresentMon（通过 Windows 事件跟踪只读采集帧时间）；如果某款反作弊游戏拦截了 `F11` 热键，换一款带跑分模式的游戏测量即可。

</details>

<details>
<summary><b>为什么有几项显示「已锁定」无法点击？</b></summary>

以下三种情况会主动锁定选项并给出指引，避免误改无效或危险的设置：
1. 系统版本不支持（例如低于 Win11 22H2 的「窗口化游戏优化」、低于 Win10 2004 的 HAGS）。
2. 硬件架构保护（例如 AMD 双 CCD X3D 处理器上的「游戏模式」）。
3. 微软或 NVIDIA 未向第三方开放控制接口（例如 `Win+G` 单独关闭开关、缩放模式与缩放设备，以及部分新驱动上的低延迟模式）。

</details>

<details>
<summary><b>如何彻底还原所有修改并卸载 Untweak？</b></summary>

1. 打开 Untweak，在「Windows 优化」或「显卡设置」页点击左下角 **「全部还原」**。
2. 如曾修改「需重启」项，重启一次电脑。
3. 删除 `Untweak.exe`，以及配置与备份目录 `%LocalAppData%\Untweak`（如曾运行过效果验证，也可按管理员权限删除 `%ProgramData%\Untweak`）。

</details>

---

## 设计依据与开源协议

- **设计与实证文档**：每项设置的推荐理由、关键决定、虚拟机实测记录，以及 31 条官方资料与评测对照见 [docs/DESIGN_AND_EVIDENCE.md](docs/DESIGN_AND_EVIDENCE.md)。
- **本项目协议**：[GNU General Public License v3.0 only (`GPL-3.0-only`)](LICENSE)。
- **第三方组件**：内嵌的 Intel [PresentMon v2.6.1](https://github.com/GameTechDev/PresentMon) 命令行工具采用 MIT 许可证，许可证原文见 [Assets/PresentMon-LICENSE.txt](Assets/PresentMon-LICENSE.txt)。
