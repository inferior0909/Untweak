<div align="center">

# Untweak

**支持备份与还原的开源 Windows 10/11 游戏环境检查与优化工具**

![Platform](https://img.shields.io/badge/Windows-10%20%7C%2011%20x64-0078D4?logo=windows&logoColor=white)
![Runtime](https://img.shields.io/badge/.NET%20Framework-4.8-512BD4?logo=dotnet&logoColor=white)
![License](https://img.shields.io/badge/License-GPL--3.0--only-2F5A91)
![Language](https://img.shields.io/badge/Language-%E4%B8%AD%E6%96%87%20%7C%20English-4C5561)

**简体中文** · [English](README.en.md) · [推荐依据与参考资料](docs/DESIGN_AND_EVIDENCE.md)

</div>

---

## 为什么做 Untweak？

网上各种“调机器教程”、“系统最新优化”层出不穷，它们常常会把一堆来路不明的批处理命令、组策略和注册表值塞进系统，顺手再“帮”你关掉安全防护、教你“手动调整”虚拟内存分配等等。这么做一旦日后系统出问题，你根本没法完整恢复回原来的样子。

Untweak 的做法恰恰相反：

- **先只读检查，不乱改**：软件用普通权限就能启动，只读取硬件、电源、存储、网络与安全状态，并把当前的初始设置保存在本地，不会改动任何系统设置。应用或还原系统级设置、创建还原点、开启固态硬盘 TRIM 或采集帧数时，软件会按需申请管理员权限。
- **改动前保存原值**。首次打开时会自动备份能读取的设置。「单项还原」只撤销对应的一项，「全部还原」会把已记录的设置恢复到最初保存的值，包括后来在其他软件里改过的设置。也可以一键创建 Windows 系统还原点。
- **有据可查，拒绝玄学**：里面的每项推荐设置都有微软官方文档、硬件媒体评测或显卡驱动说明作为依据（见 [推荐依据与关键决定](docs/DESIGN_AND_EVIDENCE.md)），绝不触碰安全红线。
- **自带前后实测对比**：内嵌 Intel 开源的 [PresentMon v2.6.1](https://github.com/GameTechDev/PresentMon)，按「优化前 → 应用更改 → 优化后」进行控制变量法测试，用平均帧数、1% Low、帧时间和延迟这些量化数据来看真实变化。
- **单文件，零依赖**：使用 64 位 C# + WPF 编写，基于 Windows 自带的 `.NET Framework 4.8`。不依赖第三方界面库，不加载内核驱动，也不释放临时脚本，下载一个 `.exe` 就能直接用。

---

## 界面预览

| 系统体检（浅色中文） | Windows 优化（浅色中文） |
| :---: | :---: |
| ![系统体检](docs/screenshots/checkup.png) | ![Windows 优化](docs/screenshots/windows_tweaks.png) |
| **显卡设置（深色中文 · NVIDIA）** | **效果验证（浅色中文）** |
| ![显卡设置](docs/screenshots/gpu_nvidia.png) | ![效果验证](docs/screenshots/verify.png) |

> 界面左下角可以随时切换 **浅色 / 深色主题** 和 **简体中文 / English**，第一次打开时会自动跟随你的系统设置。

---

## 主要功能

### 1. 系统体检（16 项只读检查）
用普通权限打开就能看完 16 项和游戏体验有关的状态。建议处理的问题会排在最上面，旁边有 `?` 按钮写明操作步骤。本机的显卡、处理器、内存、显示器、系统盘和网络信息会放在中间的卡片里。需要动手时，也可以在首页进行一键创建系统还原点、打开系统保护、打开备份文件夹等操作。

<details>
<summary>展开查看全部 16 项检查内容</summary>

- 设备形态（台式机 / 笔记本）
- 系统状态（全新安装 / 日常使用中）
- 显示器当前刷新率 vs 最高可用刷新率
- 可变刷新率（VRR / G-SYNC / FreeSync）
- Resizable BAR / SAM 状态
- 硬件加速 GPU 计划（HAGS）
- 内存容量、内存条数和运行频率。仅凭内存条数无法判断是否为双通道。
- 当前电源计划与处理器类型提示（AMD 双 CCD X3D / Intel 大小核）
- 处理器型号
- 独立显卡型号和官方驱动接口状态
- 鼠标加速（提高指针精确度）
- 固态硬盘 TRIM 状态
- 系统盘剩余空间
- 虚拟内存（Pagefile）是否被关掉
- 网络连接方式（有线 / Wi-Fi）和当前速率
- 反作弊安全项（Secure Boot 安全启动和 HVCI 内存完整性）

</details>

### 2. Windows 优化（16 项）
能用 Windows 原生接口和用户级设置的，就不去动组策略或乱改系统级键值。不适用于当前系统版本或处理器类型的选项会自动锁定。

<details>
<summary>展开查看全部 16 项设置</summary>

- **常规与电源**：电源计划与电源模式、游戏模式、后台录制（GameDVR）
- **输入设备**：提高指针精确度（鼠标加速）、鼠标指针速度、粘滞键 / 筛选键 / 切换键弹窗
- **图形与音频**：通话音频设置、窗口化游戏优化、硬件加速 GPU 计划（HAGS）
- **系统行为**：Windows 更新传递优化、动画效果与透明效果、系统推荐与广告提示
- **进阶选项**：Windows 搜索索引（WSearch）、合并系统服务进程（SvcHost）、后台电源节流（EcoQoS）、Game Bar 快捷呼出

</details>

### 3. 显卡设置（直接调用官方驱动接口）
会自动识别你的独立显卡，并通过显卡厂商公开的官方接口读写全局设置，省得自己在不同菜单里来回翻。如果没检测到受支持的独显驱动，会给出提示并禁用修改按钮。

- **NVIDIA（`nvapi64.dll` · 最多 14 项）**：左上角放了「打开 / 下载 NVIDIA App」的按钮和说明。切换 G-SYNC 时，「垂直同步」和「最大帧速率」的推荐值会跟着一起变。像缩放模式、缩放设备以及部分新驱动上的低延迟模式，官方没给第三方开放修改接口，软件会自动锁定并告诉你去哪里调。
- **AMD（`amdadlx64.dll` · 最多 10 项 · 实验性支持）**：包含 Anti-Lag、关闭常见副作用选项、FreeSync（联动等待垂直刷新与 FRTC）、Enhanced Sync、缩放模式、各向异性过滤、形态抗锯齿和曲面细分模式。
  > **说明**：开发者目前没有 AMD 独显真实机器，所以功能暂时标为**实验性支持**，欢迎 A 卡用户提 Issue 反馈实际使用情况。

<details>
<summary>展开查看 NVIDIA 和 AMD 的完整设置列表</summary>

- **NVIDIA**：低延迟模式 · 电源管理模式 · 着色器缓存大小 · G-SYNC · 垂直同步 · 最大帧速率 · 首选刷新率 · 缩放模式 · 缩放设备 · 各向异性过滤 · 纹理过滤 - 质量 · 抗锯齿 - FXAA · 线程优化 · Vulkan/OpenGL 现行方法
- **AMD（实验性）**：Radeon Anti-Lag · 关闭常见副作用选项 · FreeSync · 等待垂直刷新 · 帧率目标控制（FRTC）· Radeon Enhanced Sync · 缩放模式 · 各向异性过滤 · 形态抗锯齿（MLAA）· 曲面细分模式

</details>

### 4. 效果验证（内置 PresentMon v2.6.1）
内嵌了 Intel 开源的 [PresentMon v2.6.1](https://github.com/GameTechDev/PresentMon)（MIT 协议）。申请管理员权限后，软件会把它释放到只有管理员能写的 `%ProgramData%\Untweak\bin` 目录，并在运行前核对 SHA-256 校验值。

操作分三步：**① 优化前 → ② 应用更改 → ③ 优化后**。进游戏后按 `F11` 自动记录 60 秒（测完会有提示音），然后给出**平均帧数、1% Low、P99 帧时间、显示延迟、显卡帧时间和处理器帧时间**的前后对比。

采集器必须正常退出，且同一画面来源至少有 100 个有效帧间隔，合计覆盖至少 59 秒。首尾帧允许有 1 秒余量。未达标时不会保存本次成绩，请重新测试。

---

## 绝不触碰的安全红线

| 不会修改的项目 | 原因 |
| :--- | :--- |
| 安全启动（Secure Boot） | 不少现代反作弊和系统启动安全都依赖它 |
| 内存完整性（VBS / HVCI） | Windows 核心防护，部分反作弊要求开启 |
| Windows Defender 杀毒 | 不为了可能不存在的帧数提升去牺牲电脑安全 |
| Windows Update 核心更新 | 系统更新照常下载安装，软件只能关掉「和其他电脑共享更新文件」这一项 |
| 系统商店与已装软件 | 不帮用户“精简”系统，也不会卸掉你装的软件 |
| 全局关闭全屏优化（FSO） | 微软实测数据表明 FSO 的表现不比独占全屏差 |
| 关闭虚拟内存（Pagefile） | 关掉容易导致大型游戏和软件直接闪退 |
| 禁用 `SysMain` | 对游戏帧率没什么帮助，还可能拖慢日常打开程序 |
| 来路不明的注册表修改 | 不塞各种“手感优化”参数 |
| 第三方内核驱动与临时脚本 | 不带内核驱动，也不会在电脑里生成 `.bat` / `.ps1` 脚本 |

---

## 备份与还原

遇到无法完整备份的注册表值时，程序会跳过对应设置并报告原因。新备份同时记录 Windows 搜索服务的启动方式和运行状态。如果旧备份没有记录运行状态，还原时会启动未禁用的搜索服务。

旧备份没有记录电池供电模式时，程序会在首次读到时补记，保留原来的接电设置。如果备份文件缺少鼠标、无障碍快捷键或显卡设置的必填原值，程序会保留原文件，暂停依赖这份备份的修改和还原。

1. **系统还原点**：在首页可以直接调用 Windows 自带的创建还原点功能。
2. **全部还原**：使用的是首次打开 Untweak 时保存在 `%LocalAppData%\Untweak\backup_snapshot.json` 里的 Windows 和显卡设置。升级到新版时会保留旧备份里的原值。新增或当时读不到的选项，会在第一次能读到时补记下来。点完「全部还原」后，这份最初的快照依然会保留。
3. **单项还原**：只撤销你点的那一项，回到本轮第一次改动前的状态。比如单独还原「窗口化游戏优化」，不会影响后来调整过的可变刷新率。还原后再改同一项，会重新记一份撤销记录。

| 原本的状态 | 还原时会做什么 |
| :--- | :--- |
| 原本不存在 / 驱动默认值 | 直接删掉新增的覆盖项 |
| 系统或驱动预定义值 | 恢复成预定义默认值 |
| 你自己改过的值 | 按原样写回最初的值 |

---

## 下载、校验与本地编译

### 直接下载
去本仓库的 **Releases** 页面下载最新的 `.exe` 文件。只有一个 `.exe` 文件，不用安装。

下载指纹文件（`SHA256SUMS.txt`）后，可以在 PowerShell 里核对一下文件指纹：

```powershell
Get-FileHash .\Untweak.exe -Algorithm SHA256
```

只要结果和指纹文件里的一致，就可以放心运行。

### 自己从源码编译

需要 Windows 10/11 和 `.NET SDK`（比如 .NET 8 SDK），编译出来运行的是系统自带的 `.NET Framework 4.8`（64 位）。

```powershell
dotnet build Untweak.csproj -c Release
```

生成的程序在 `bin\Release\net48\Untweak.exe`。

想先做一次只读自检（不会改任何系统设置）：

```powershell
.\bin\Release\net48\Untweak.exe --self-check
```

---

## 常见问题

<details>
<summary><b>第一次打开时 Windows 弹出 SmartScreen 提示怎么办？</b></summary>

软件目前没有买签名证书，所以未签名的 `.exe` 首次运行时系统会有提醒。你可以先核对指纹之后再用，或者干脆拉取源码自己编译一份。

</details>

<details>
<summary><b>用 Untweak 会被游戏反作弊封号吗？</b></summary>

Untweak 的所有修改都不会注入游戏进程。Untweak 本身不加载内核驱动、不改游戏文件，也不会关掉安全启动和内存完整性。效果验证调用的是 Intel 官方开源的 PresentMon。如果个别游戏拦住了 `F11` 热键，换一款带跑分模式的游戏测就行。

</details>

<details>
<summary><b>为什么有几项显示「已锁定」，点不了？</b></summary>

遇到下面三种情况，软件会主动锁住选项并写明原因，省得改了没用或者出问题：
1. 当前 Windows 版本不支持（例如低于 Win11 22H2 的「窗口化游戏优化」、低于 Win10 2004 的「硬件加速 GPU 计划」），或者精简版系统里缺少对应组件（例如没有 Windows 搜索服务）。
2. 硬件需要保护（例如 AMD 双 CCD X3D 处理器上的「游戏模式」）。
3. 微软或硬件厂商没有开放接口（例如单独关掉 `Win+G`、缩放模式与缩放设备，以及部分新驱动上的低延迟模式）。

</details>

<details>
<summary><b>不想用了，怎么彻底还原并清理掉？</b></summary>

1. 打开 Untweak，在「Windows 优化」或「显卡设置」页点左下角的 **「全部还原」**。
2. 如果之前改过带「需重启」标签的项目，再重启一次电脑。
3. 删掉 `Untweak.exe` 和 `%LocalAppData%\Untweak` 文件夹（如果用过效果验证，也可以用管理员权限删掉 `%ProgramData%\Untweak`）。

</details>

---

## 参考资料与开源协议

- **推荐依据与关键决定**：每项设置为什么这么推荐、几个关键取舍，以及官方资料与评测对照，都在 [docs/DESIGN_AND_EVIDENCE.md](docs/DESIGN_AND_EVIDENCE.md)。
- **本项目协议**：[GNU General Public License v3.0 only (`GPL-3.0-only`)](LICENSE)。
- **第三方组件**：内嵌的 Intel [PresentMon v2.6.1](https://github.com/GameTechDev/PresentMon) 采用 MIT 协议，许可证原文见 [Assets/PresentMon-LICENSE.txt](Assets/PresentMon-LICENSE.txt)。
