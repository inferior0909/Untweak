# Untweak 推荐依据与关键决定

本文说明 Untweak 中每一项推荐设置的理由、几个最容易被问到的关键决定、虚拟机实测记录，以及所依据的 31 条官方资料与硬件评测原文。

正文中的 \[R1\] 这类编号均可点击跳转到文末对应的参考资料。

## 目录

1. [关键决定](#1-关键决定)
2. [Windows 设置推荐理由（16 项）](#2-windows-设置推荐理由16-项)
3. [显卡设置推荐理由](#3-显卡设置推荐理由)
4. [虚拟机实测验证](#4-虚拟机实测验证)
5. [参考资料（31 条）](#5-参考资料31-条)

---

## 1. 关键决定

### 1.1 为什么用「平衡计划 + 最佳性能模式」，不用「高性能 / 卓越性能」

- **现代电源模式只在「平衡」计划下生效**：切换到传统「高性能」或「卓越性能」后，Windows 设置里的电源模式滑块会失效 [R1] [R2]。
- **保留 EcoQoS 后台调度**：Windows 会根据 EcoQoS 标记把后台服务、更新和索引放到更省电的核心与频率上，为前台游戏留出散热余量 [R3] [R4] [R5] [R6]。
- **没有额外帧率收益，反而更费电**：新版 Windows 11 24H2 的电源管理包已解决早期「平衡」模式掉帧问题，继续使用传统「高性能」只会抬高待机功耗 [R12] [R13]。

### 1.2 为什么 AMD 双 CCD X3D 处理器有额外保护

AMD 12 / 16 核 X3D 处理器包含两个计算模块（CCD），需要依赖 **平衡电源计划 + 游戏模式 + Game Bar** 共同协作，才能在玩游戏时停放另一半核心并把游戏优先分配给大缓存核心 [R7] [R8]。因此在这类处理器上：

- 自动隐藏「高性能 / 卓越性能」选项；
- 「游戏模式」已开启时自动锁定，防止误关；
- 关闭后台录制（GameDVR）时只关闭回放缓冲，保留 Game Bar 的游戏识别能力。

### 1.3 为什么不建议关闭 Intel 能效核（E-Core）

现代 Intel 处理器（如 Core Ultra 200S）取消了性能核超线程，新能效核 Skymont 同频效率提升明显并接管了多线程并发任务 [R9]。实测表明单独用能效核也能流畅运行游戏 [R10]，全关能效核对游戏没有实质收益，反而会明显损失多线程性能 [R11]。

### 1.4 为什么保留全屏优化（FSO）、虚拟内存与安全项

- 微软大规模用户数据表明，全屏优化（FSO）的表现不亚于甚至优于传统独占全屏 [R19]；配合「窗口化游戏优化」还能明显降低无边框窗口游戏的延迟 [R18]。
- 虚拟内存（Pagefile）决定系统总的可分配内存上限，关闭后容易导致大型游戏和软件闪退 [R22]。
- 完整的不触碰清单见 README 的 [绝不触碰的安全红线](../README.md#绝不触碰的安全红线)。

### 1.5 为什么台式机和笔记本的显卡功耗策略不同

笔记本依赖电池和厂商自带的功耗与散热调度，因此根据系统电池状态自动区分设备形态 [R14]：台式机默认推荐「最高性能优先」（避免轻载降频），笔记本默认推荐「正常」（兼顾续航与温控）。

### 1.6 为什么部分选项选择「锁定 + 指引」，而不是强行修改

- **Game Bar 快捷呼出**：Windows 原生没有单独关闭 `Win+G` 的开关，且 AMD 双 CCD X3D 必须保留 Game Bar 后台 [R7] [R8]。
- **NVIDIA 缩放模式与缩放设备**：官方公开接口未向第三方开放缩放控制，直接引导至 NVIDIA App 或控制面板修改更可靠 [R30]。
- **NVIDIA 低延迟模式（部分新驱动）**：部分新版驱动限制了第三方对该项的同步写入；检测到不可写时自动锁定并给出操作路径，同时游戏内若开启 Reflex，本就会自动覆盖驱动级低延迟模式 [R25] [R30]。

---

## 2. Windows 设置推荐理由（16 项）

所有开关语义统一：「开」即启用对应 Windows 功能。

### 2.1 常规与电源

| 设置项 | 默认推荐 | 理由与注意事项 | 依据 |
| :--- | :--- | :--- | :--- |
| **电源计划与电源模式** | 平衡 + 最佳性能 | 兼顾满载响应与低待机功耗，不打乱现代处理器调度。AMD 双 CCD X3D 隐藏高性能 / 卓越性能；现代待机设备无传统高性能计划时自动隐藏。 | [R1] [R2] [R7] [R8] [R12] [R13] |
| **游戏模式** | 开 | 玩游戏时减少后台更新与弹窗打扰，并配合核心调度。AMD 双 CCD X3D 已开启时锁定。 | [R7] [R8] |
| **后台录制（GameDVR）** | 关 | 停止后台持续录制游戏画面，降低显卡占用与微卡顿（部分 Win10 版本默认开）。AMD 双 CCD X3D 仅关回放缓冲，保留 Game Bar 识别。 | [R7] [R8] |

### 2.2 输入设备

| 设置项 | 默认推荐 | 理由与注意事项 | 依据 |
| :--- | :--- | :--- | :--- |
| **提高指针精确度（鼠标加速）** | 关 | 关闭系统加速，保证游戏中每次移动鼠标的距离稳定一致。 | [R24] |
| **鼠标指针速度** | 第 6 格（原始值） | 对应经典控制面板 11 格滑条正中位置，不额外加快或放慢指针移动。 | [R24] |
| **粘滞键 / 筛选键 / 切换键弹窗** | 关 | 防止游戏里连按 Shift 弹出提示框切回桌面；仅清除热键弹窗标志，若用户已主动启用无障碍功能则保留。 | [R16] |

### 2.3 图形与音频

| 设置项 | 默认推荐 | 理由与注意事项 | 依据 |
| :--- | :--- | :--- | :--- |
| **检测到通信活动时** | 不执行任何操作 | 防止进入语音软件时系统自动压低游戏音量。 | [R17] |
| **窗口化游戏优化** | 开 | 降低无边框窗口模式游戏的画面延迟，使其更接近全屏体验；低于 Windows 11 22H2 时自动锁定。 | [R18] |
| **硬件加速 GPU 计划（HAGS）** | 开（需重启） | 让显卡直接管理画面调度，也是 DLSS 帧生成等功能的必要前提；低于 Windows 10 2004 时自动锁定。 | [R23] |

### 2.4 系统行为

| 设置项 | 默认推荐 | 理由与注意事项 | 依据 |
| :--- | :--- | :--- | :--- |
| **Windows 更新传递优化** | 关 | 仅关闭后台 P2P 上传共享，避免打游戏时突然抢占网速；不影响正常从微软官方下载更新。 | [R20] |
| **动画效果与透明效果** | 按个人习惯 | 关闭后桌面视觉更干脆，但失去动画与透明感，对游戏帧率几乎无影响。 | |
| **系统推荐与广告提示** | 关 | 关闭开始菜单、锁屏、资源管理器等位置的推广与引导提示（区分 Win10 / Win11 对应项目）。 | |

### 2.5 进阶选项

| 设置项 | 默认推荐 | 理由与注意事项 | 依据 |
| :--- | :--- | :--- | :--- |
| **Windows 搜索索引（WSearch）** | 开 | 关闭对游戏帧率几乎没有帮助，反而会让开始菜单和文件夹搜文件明显变慢。 | |
| **合并系统服务进程（SvcHost）** | 关（需重启） | 内存大于 3.5 GB 时 Windows 默认拆分服务进程以隔离故障；合并只减少任务管理器进程数，不提升游戏性能且降低稳定性。 | [R21] |
| **后台电源节流（EcoQoS）** | 开（需重启） | 自动降低后台网页和软件的耗电与发热，不会限制前台游戏性能。 | [R3] [R4] [R5] [R6] |
| **Game Bar 快捷呼出** | 锁定 | 无原生单独关闭 `Win+G` 的开关。防误触优先用键盘锁 Win 键；普通电脑可在「系统 → 系统组件」限制后台，AMD 双 CCD X3D 必须保留。 | [R7] [R8] |

---

## 3. 显卡设置推荐理由

### 3.1 NVIDIA（14 项）

| # | 设置项 | 默认推荐 | 理由与注意事项 | 依据 |
| :--- | :--- | :--- | :--- | :--- |
| 1 | **低延迟模式** | 开 | 缩短操作到画面延迟；游戏内开启 Reflex 时以游戏为准。驱动限制第三方同步时自动锁定并引导至 NVIDIA App。 | [R25] [R30] |
| 2 | **电源管理模式** | 台式机：最高性能优先<br>笔记本：正常 | 避免轻载降频；台式机待机耗电会多约 30–40W。 | [R14] [R30] |
| 3 | **着色器缓存大小** | 剩余空间 ≥ 50 GB：无限制<br>否则：驱动程序默认值 | 空间充足时保留更多游戏着色器缓存，防止切换游戏时旧缓存被清理导致重新卡顿。 | [R30] |
| 4 | **G-SYNC** | 全屏模式（显示器支持时） | 同步显示器刷新率与帧率，开启后自动联动下方「垂直同步」和「最大帧速率」推荐值。 | [R28] [R30] |
| 5 | **垂直同步** | 无 G-SYNC：使用 3D 应用程序设置<br>有 G-SYNC：开 | 含「快（Fast Sync）」「自适应」「自适应（半刷新率）」选项，满足不同刷新率与帧率场景。 | [R28] [R30] |
| 6 | **最大帧速率** | 无 G-SYNC：关<br>有 G-SYNC：最高刷新率减 3 | 配合 G-SYNC 防止帧率顶到上限触发传统垂直同步延迟。 | [R28] |
| 7 | **首选刷新率** | 最高可用 | 驱动默认为「应用程序控制的」，改为最高可用可避免全屏游戏误跑低刷新率。 | [R26] |
| 8 | **缩放模式** | 锁定，按个人习惯 | 官方未开放接口，提供纵横比 / 无缩放 / 全屏幕 / 整数缩放 4 项说明及设置路径。 | [R30] |
| 9 | **缩放设备** | 锁定，推荐 GPU | 官方未开放接口；说明见下方小节。 | [R28] [R30] [R31] |
| 10 | **各向异性过滤** | 应用程序控制的 | 提升远处地面、墙面等倾斜纹理清晰度，游戏内有该选项时优先在游戏内调整。 | [R30] |
| 11 | **纹理过滤 - 质量** | 质量 | 总控开关，画质接近「高质量」且负载更低；说明见下方小节。 | [R29] [R30] |
| 12 | **抗锯齿 - FXAA** | 关 | 减少锯齿但会整体软化画面，影响远处目标辨认。 | [R30] |
| 13 | **线程优化** | 自动 | 交由驱动自动判断，强行开启可能导致个别老游戏卡顿。 | [R30] |
| 14 | **Vulkan/OpenGL 现行方法** | 自动 | 仅影响 Vulkan / OpenGL 游戏；遇到窗口化延迟或画面异常时可手动切换。 | [R30] |

#### 几个常见关键说明

- **G-SYNC 黄金组合**：开启 G-SYNC 时，推荐在驱动内将垂直同步设为「开」，同时把最大帧速率限制在显示器最高刷新率减 3 帧 [R28]。
- **缩放设备为什么推荐 GPU**：原生分辨率下不触发缩放，GPU 与显示器延迟完全相同；非原生分辨率（如 4:3 拉伸、低分辨率或整数缩放）下，现代 GPU 硬件缩放延迟低于 1 ms，画面清晰且能避免切屏（Alt+Tab）黑屏。仅在需要使用显示器机身菜单（OSD）自带的模拟小尺寸/缩放模式（例如部分电竞屏的 Display Mode）时，才需要切回「显示器」 [R28] [R30] [R31]。
- **纹理过滤为什么只调「质量」一项**：NVIDIA 将「质量」设为总控开关，三线性优化和各向异性采样优化由驱动按质量档自动联动；而在开启 DLSS 的游戏里，负 LOD 偏移必须保持默认「允许」，若强行改为「锁定」会导致贴图明显发糊 [R29] [R30]。

### 3.2 AMD（10 项 · 实验性支持）

> 目前缺乏 AMD 独立显卡真机环境，读写与还原标记为实验性支持，欢迎 A 卡用户反馈实测结果。

| # | 设置项 | 默认推荐 | 理由与注意事项 | 依据 |
| :--- | :--- | :--- | :--- | :--- |
| 1 | **Radeon Anti-Lag** | 按个人习惯 | 安全标准的驱动降延迟功能，不影响反作弊；与 Chill / Boost 互斥，修改前会整组备份。 | [R27] |
| 2 | **关闭常见副作用选项** | 开 | 一键关闭动态降分辨率、插帧等容易导致画面发糊或延迟波动的附加特效。 | [R27] |
| 3 | **FreeSync** | 开（显示器支持时） | 开启后自动联动下方「等待垂直刷新」和「帧率目标控制」推荐值。 | [R27] [R28] |
| 4 | **等待垂直刷新** | 无 FreeSync：除非应用指定，否则关闭<br>有 FreeSync：始终开启 | 普通显示器开垂直同步会增加延迟，仅在 FreeSync 下建议开启并配合限帧。 | [R27] [R28] |
| 5 | **帧率目标控制（FRTC）** | 无 FreeSync：关<br>有 FreeSync：最高刷新率减 3 | 与 FreeSync、垂直刷新配合使用。 | [R27] [R28] |
| 6 | **Radeon Enhanced Sync** | 关 | 帧率接近或低于刷新率时容易产生卡顿。 | [R27] |
| 7 | **缩放模式** | 按个人习惯 | 提供保持纵横比 / 全屏 / 居中。 | [R27] |
| 8 | **各向异性过滤** | 应用程序控制的 | 游戏内有该选项时优先在游戏内调整。 | [R27] |
| 9 | **形态抗锯齿（MLAA）** | 关 | 会降低整体画面清晰度，影响辨认远处目标。 | [R27] |
| 10 | **曲面细分模式** | AMD 优化 | 交由驱动自动平衡画质与性能。 | [R27] |

AMD 部分功能在驱动层面存在互斥关系（启用一项会自动关闭另一项）[R27]，因此修改前会整组保存原始状态，还原时仅恢复当前单项相关字段并按安全顺序写回。

---

## 4. 虚拟机实测验证

以下验证记录基于干净的 Hyper-V 虚拟机环境（不涉及个人日常主机配置）。

| 验证项 | Windows 11 专业版（Build 26300） | Windows 10 专业版（Build 19045） |
| :--- | :--- | :--- |
| 只读自检（`--self-check`） | 通过 | 通过 |
| 适用项写入与读回 | 8 / 8 通过 | 7 / 7 通过 |
| 窗口化游戏优化 | 正常写入并生效 | 正确锁定并拒绝写入 |
| 单项还原与全部还原 | 16 项零差异 | 16 项零差异 |
| 安全红线（Defender / SysMain / 虚拟内存） | 未触碰 | 未触碰 |
| 开启 SSD TRIM | 成功 | 成功 |
| 系统还原点 | 全新未开启系统保护时给出明确指引 | 成功创建 |
| PresentMon 测帧子进程 | 校验、启动与取消清理通过 | 校验、启动与取消清理通过 |

> 说明：
> - 鼠标加速（`SPI_SETMOUSE`）需要在交互式桌面会话中生效；在后台非交互式远程会话里调用会返回 Win32 1459 错误，需在正常桌面下验证。
> - AMD 独立显卡（`ADLX`）的真机读写与还原尚待社区补充实测。

---

## 5. 参考资料（31 条）

每条资料均附链接；有对应原文的，附英文原句与白话翻译。

> 注：Blur Busters 的两篇链接（[R28]）拒绝程序自动抓取，需使用浏览器打开核对。

### 5.1 电源模式与后台调度（微软官方）

#### <a id="r1"></a>R1 Microsoft Learn：电源模式滑块仅挂靠在「平衡」电源计划

* 链接：[Customize the Windows performance power slider](https://learn.microsoft.com/en-us/windows-hardware/customize/desktop/customize-power-slider)
* 英文原句：
  > *"The slider will appear on a device only when the Balanced power plan, or any plan that is derived from Balanced, is selected. There is not an option for either users or OEMs to remove the slider UX."*
* 白话翻译：电源模式滑块只会在选择了「平衡」电源计划，或从「平衡」派生出的计划时才可用。

#### <a id="r2"></a>R2 Microsoft Support：切换自定义/高性能计划会锁死现代电源模式

* 链接：[Change the power mode for your Windows PC](https://support.microsoft.com/en-us/windows/change-the-power-mode-for-your-windows-pc-c2aff038-22c9-f46d-5ca0-78696fdf2de8)
* 英文原句：
  > *"If you can't change the power mode, a custom power plan might be selected"*
* 白话翻译：如果你无法更改「电源模式」，通常是因为选中了非默认的自定义/高性能电源计划。

#### <a id="r3"></a>R3 Microsoft DevBlogs：EcoQoS 将后台任务自动引导至能效核与高能效频率

* 链接：[Introducing EcoQoS](https://devblogs.microsoft.com/performance-diagnostics/introducing-ecoqos/)
* 英文原句：
  > *"Windows will take this as a hint to automatically schedule this work to the most efficient processors, and to configure the processors to run at the most efficient clock speed. The usage of EcoQoS is ideal for background services, updaters, sync engines, indexing services, and more, where energy efficiency is the focus."*
* 白话翻译：Windows 会据此把后台服务、更新程序、云同步和搜索索引自动调度到最省电的核心并跑在最高效的频率上。

#### <a id="r4"></a>R4 Microsoft DevBlogs：效率模式（低优先级 + EcoQoS）为前台释放散热与算力余量

* 链接：[Reduce Process Interference with Task Manager Efficiency mode](https://devblogs.microsoft.com/performance-diagnostics/reduce-process-interference-with-task-manager-efficiency-mode/)
* 英文原句：
  > *"EcoQoS can save thermal headroom for the foreground or 'important' work by keeping the CPU from working too hard on the background work, while the lowered priority ensures that the foreground work gets to run first."*
* 白话翻译：EcoQoS 防止处理器在后台任务上过度出力，从而为前台重要任务保留散热余量，同时低优先级确保前台任务优先执行。

#### <a id="r5"></a><a id="r6"></a>R5、R6 Microsoft Learn：Windows 异构核心调度依赖 QoS 类型自动分流

* 链接：[SchedulingPolicy](https://learn.microsoft.com/en-us/windows-hardware/customize/power-settings/configuration-for-hetero-power-scheduling-schedulingpolicy) | [ShortSchedulingPolicy](https://learn.microsoft.com/en-us/windows-hardware/customize/power-settings/configuration-for-hetero-power-scheduling-shortschedulingpolicy)
* 英文原句：
  > *"SchedulingPolicy specifies the preference (or constraint) in processor scheduling for long running threads on systems with processors with heterogeneous architecture... Value of Automatic lets the OS determines the policy based on system configuration and QoS type."*
* 白话翻译：在异构大小核处理器上，默认的“自动”策略由系统结合硬件结构与任务的 QoS 类型动态分配核心。

### 5.2 AMD 双计算模块与 Intel Core Ultra 200S（2024–2025 年评测）

#### <a id="r7"></a>R7 GamersNexus（2024 年 9 月）：AMD 双计算模块硬性要求「平衡计划 + 最佳性能模式 + 保留 Game Bar」

* 链接：[AMD Ryzen 9 9950X CPU Review & Benchmarks](https://gamersnexus.net/cpus/amd-ryzen-9-9950x-cpu-review-benchmarks-vs-7950x-9700x-14900k-more)
* 英文原句 1：
  > *"Go to the Control Panel (the real one, not the Settings app), Power Options, and select the Balanced power plan. Balanced is required. We normally use Performance for our benchmarks, but not for chips that require this. If you want to, AMD notes that afterwards you can go into the Settings app (not the Control Panel), System, Power, and change Power Mode to Best Performance."*
* 英文原句 2：
  > *"Game Bar is the app that's responsible for deciding whether applications are games or not, which then activates Game Mode, which then parks cores."*
* 白话翻译：控制面板必须选「平衡」计划，如需更高响应再到「设置 → 系统 → 电源」把电源模式设为「最佳性能」；Game Bar 负责识别程序是否为游戏，随后激活游戏模式并停放另一半核心。

#### <a id="r8"></a>R8 TechPowerUp（2025 年 3 月）：最新 9950X3D 依然依赖 Game Mode 与活跃的 Xbox Game Bar

* 链接：[AMD Ryzen 9 9950X3D Review - Test Setup](https://www.techpowerup.com/review/amd-ryzen-9-9950x3d/5.html) | [结论页](https://www.techpowerup.com/review/amd-ryzen-9-9950x3d/29.html)
* 英文原句：
  > *"VBS enabled (Windows 11 default). Drivers: Ryzen Chipset Drivers 7.02.13.148. Game Mode enabled, Game Bar installed and active."*
  > *"While there is a manual 'remember, this is a game' override, I find all this much too complicated for the average Joe."*
* 白话翻译：2025 年最新 9950X3D 评测环境明确要求开启游戏模式并保持 Game Bar 安装活跃，不能删掉。

#### <a id="r9"></a>R9 TechPowerUp（2024 年 10 月）：Intel Arrow Lake 取消超线程，Skymont 能效核效率暴涨 32%

* 链接：[Intel Core Ultra 9 285K Review 首页](https://www.techpowerup.com/review/intel-core-ultra-9-285k/) | [架构详解页](https://www.techpowerup.com/review/intel-core-ultra-9-285k/3.html)
* 英文原句：
  > *"With Arrow Lake, these Skymont cores achieve a 32% IPC jump over the Gracemont E-cores from Raptor Lake. Besides the increased IPC, these E-cores even run at higher clock speeds than Gracemont, which means multithreaded productivity workloads are in for a treat."*
  > *"This 32% IPC uplift of the 'Skymont' E-cores on 'Arrow Lake' play a crucial role in ensuring that the processor ends up posting generational gains in multithreaded productivity performance, despite the P-cores no longer featuring Hyper-Threading."*
* 白话翻译：性能核取消了超线程，新能效核 Skymont 同频效率暴涨 32% 且频率更高，扛起了多线程算力的主力。

#### <a id="r10"></a>R10 Chips and Cheese（2025 年 8 月）：单独用 285K 的 Skymont 能效核跑游戏也能流畅无卡顿

* 链接：[Skymont in Gaming Workloads](https://chipsandcheese.com/p/skymont-in-gaming-workloads)
* 英文原句：
  > *"I played a variety of games on the Core Ultra 9 285K with affinity set to the 16 E-Cores. All were able to achieve more than playable framerates with few stutters or other issues."*
* 白话翻译：即便把游戏强行只绑在 285K 的 16 个能效核上跑，多款现代游戏也能流畅运行且几乎无卡顿。

#### <a id="r11"></a>R11 PC Gamer（2024 年 10 月）：285K 全关能效核对游戏无实质收益、反伤多线程

* 链接：[Intel Core Ultra 9 285K CPU review](https://www.pcgamer.com/hardware/processors/intel-core-ultra-9-285k-review/)
* 英文原句：
  > *"The P-cores no longer have any ability to handle two threads simultaneously, as the much-improved E-cores essentially take over threads that would be otherwise directed to the old P-core HyperThreading. Not that this impacts gaming very much. I ran through all of the benchmarks with the E-cores all disabled, and apart from in cases where multithreading is everything, the eight single-threaded P-cores managed the game tests perfectly well by themselves."*
* 白话翻译：能效核已接管过去性能核超线程承担的并发工作，关掉能效核并不会让游戏变快，还会彻底损失多线程并发能力。

#### <a id="r12"></a>R12 Tom's Hardware（2025 年 1 月）：Intel 新版电源管理包修复了「平衡」计划下的性能

* 链接：[Intel's Arrow Lake fix analysis](https://www.tomshardware.com/pc-components/cpus/intels-arrow-lake-fix-doesnt-fix-overall-gaming-performance-or-correct-the-companys-bad-marketing-claims-core-ultra-200s-still-trails-amd-and-previous-gen-chips)（另参考：[TechPowerUp 24H2 与 0x114 微码复测](https://www.techpowerup.com/review/arrow-lake-retested-with-latest-24h2-updates-and-new-bios/)）
* 英文原句：
  > *"Intel says the newer version has an improved Power Performance Management (PPM) package that ensures good performance when using the balanced power profile."*
* 白话翻译：新版 Windows 11 24H2 的电源性能管理包专门用来保证 Core Ultra 200S 在「平衡」电源计划下发挥完整性能。

#### <a id="r13"></a>R13 Puget Systems（2024 年 11 月）：平衡 vs 高性能待机功耗实测对比

* 链接：[Power Draw, Cooling, and Efficiency: Intel Core Ultra 200S](https://www.pugetsystems.com/labs/articles/power-draw-cooling-and-efficiency-intel-core-ultra-200s/)
* 英文原句：
  > *"Given our testing, at idle, the 200S processors draw about 10 Watts in the Balanced mode and 15 Watts in High Performance (with about 2 of those Watts being due to the iGPU, so not present on a K-SKU processor). This is incredibly low for a desktop processor (for reference, the 14900K was 15 W and 28 W...)"*
* 白话翻译：传统「高性能」会让待机功耗明显上涨（200S 从 10W 涨到 15W，14900K 从 15W 涨到 28W）。

### 5.3 体检、还原点与 Windows 设置（微软官方）

#### <a id="r14"></a>R14 Microsoft Learn：用 `SYSTEM_POWER_STATUS` 识别台式机与笔记本

* 链接：[SYSTEM_POWER_STATUS structure](https://learn.microsoft.com/en-us/windows/win32/api/winbase/ns-winbase-system_power_status)
* 英文原句：
  > *"128 — No system battery"*
* 白话翻译：`BatteryFlag` 返回 `128` 代表机器没有系统电池（台式机），据此决定是否默认推荐 NVIDIA 最高性能优先。

#### <a id="r15"></a>R15 Microsoft Learn：`SRSetRestorePointW` 与 24 小时节流机制

* 链接：[SRSetRestorePointW function](https://learn.microsoft.com/en-us/windows/win32/api/srrestoreptapi/nf-srrestoreptapi-srsetrestorepointw)
* 英文原句：
  > *"System Restore sets the IISequenceNumber member of the STATEMGRSTATUS structure to the sequence number for the restore point created previously in the day... if any restore points have been created in the last 24 hours."*
* 白话翻译：24 小时内已有还原点时，系统默认会跳过新建并复用旧编号，工具必须对此做明确检测和处理。

#### <a id="r16"></a>R16 Microsoft Learn：游戏中安全关闭无障碍快捷键弹窗

* 链接：[Disabling Shortcut Keys in Games](https://learn.microsoft.com/en-us/windows/win32/dxtecharts/disabling-shortcut-keys-in-games)
* 英文原句：
  > *"Simply using the SHIFT key as a game button can inadvertently execute the StickyKeys shortcut which may display a warning dialog. To avoid these issues, you should disable these keys when running in full-screen mode..."*
* 白话翻译：游戏中频繁按 Shift 极易误触粘滞键弹窗，应通过 `SystemParametersInfo` 按位禁用快捷键触发并在需要时完整还原。

#### <a id="r17"></a>R17 Microsoft Learn：关闭通信音频自动压低音量（Audio Ducking）

* 链接：[Disabling the Default Ducking Experience](https://learn.microsoft.com/en-us/windows/win32/coreaudio/disabling-the-ducking-experience)
* 说明：官方说明了 Windows 检测到语音通信时默认自动压低其他程序音量的机制及关闭入口（对应纯用户级键 `UserDuckingPreference = 3`）。

#### <a id="r18"></a>R18 Microsoft DirectX DevBlog：Windows 11「窗口化游戏优化」降低延迟

* 链接：[Updates in Graphics and Gaming](https://devblogs.microsoft.com/directx/updates-in-graphics-and-gaming/)
* 英文原句：
  > *"Optimizations for windowed games. This feature has the ability to significantly improve latency and unlock other exciting gaming features including Auto HDR and Variable Refresh Rate"*
* 白话翻译：「窗口化游戏优化」可显著降低老游戏无边框窗口下的延迟，并解锁可变刷新率与 Auto HDR。

#### <a id="r19"></a>R19 Microsoft DirectX DevBlog：为什么保持全屏优化（FSO）默认开启

* 链接：[Demystifying Fullscreen Optimizations](https://devblogs.microsoft.com/directx/demystifying-full-screen-optimizations/)
* 英文原句：
  > *"Our telemetry data shows that games running with Fullscreen Optimizations perform as good or better than FSE"*
* 白话翻译：微软大规模真实用户数据表明，开启全屏优化的游戏表现不亚于甚至优于传统独占全屏，因此不全局关闭它。

#### <a id="r20"></a>R20 Microsoft Learn：关闭更新传递优化 P2P 上传（`DODownloadMode = 0`）

* 链接：[Delivery Optimization reference](https://learn.microsoft.com/en-us/windows/deployment/update/waas-delivery-optimization-reference)
* 英文原句：
  > *"HTTP Only (0): This setting disables peer-to-peer caching but still allows Delivery Optimization to download content over HTTP from the download's original source or a Microsoft Content..."*
* 白话翻译：设为 `0` 会禁用 P2P 互传缓存，只保留正常的微软官方 HTTP 更新下载。

#### <a id="r21"></a>R21 Microsoft Learn：进阶激进项 `SvcHostSplitThresholdInKB` 原理与权衡

* 链接：[Service host grouping in Windows 10](https://learn.microsoft.com/en-us/windows/application-management/svchost-service-refactoring)
* 英文原句：
  > *"This change is automatic for systems with more than 3.5 GB of RAM running the Client Desktop SKU. On systems with 3.5 GB or less RAM, we'll continue to group services into a shared SvcHost process."*
* 白话翻译：内存超过 3.5 GB 时 Windows 默认拆分服务进程换取故障隔离，因此不推荐合并。

#### <a id="r22"></a>R22 Microsoft Learn：系统体检与系统设置跳转官方接口合集

* 虚拟内存（Pagefile）与提交上限：[Introduction to the page file](https://learn.microsoft.com/en-us/troubleshoot/windows-client/performance/introduction-to-the-page-file)（原句：*"supporting a system crash dump, if it's necessary, or extending the system commit limit, if it's necessary"*）| [GetPerformanceInfo](https://learn.microsoft.com/en-us/windows/win32/api/psapi/nf-psapi-getperformanceinfo)
* ReBAR 大型内存范围检测（64 位要求）：[CM_Get_First_Log_Conf](https://learn.microsoft.com/en-us/windows/win32/api/cfgmgr32/nf-cfgmgr32-cm_get_first_log_conf)（原句：*"Starting with Windows 8, CM_Get_First_Log_Conf returns CR_CALL_NOT_IMPLEMENTED when used in a Wow64 scenario."*）
* DirectStorage / BypassIO 就绪度：[BypassIO for Filter Drivers](https://learn.microsoft.com/en-us/windows-hardware/drivers/ifs/bypassio)（原句：*"BypassIO is part of the infrastructure that supports DirectStorage on Windows. It's available starting in Windows 11."*）
* 固态硬盘 TRIM 查询：[fsutil behavior](https://learn.microsoft.com/en-us/windows-server/administration/windows-commands/fsutil-behavior)
* 可变刷新率（VRR）检测：[Variable refresh rate displays](https://learn.microsoft.com/en-us/windows/win32/direct3ddxgi/variable-refresh-rate-displays)
* 有线/Wi-Fi 与网口速率检测：[GetAdaptersAddresses](https://learn.microsoft.com/en-us/windows/win32/api/iphlpapi/nf-iphlpapi-getadaptersaddresses)
* 勿扰模式系统设置跳转：[Launch Windows Settings](https://learn.microsoft.com/en-us/windows/apps/develop/launch/launch-settings-app)
* 反作弊依赖的内存完整性说明：[Enable memory integrity](https://learn.microsoft.com/en-us/windows/security/hardware-security/enable-virtualization-based-protection-of-code-integrity)

#### <a id="r23"></a>R23 Microsoft DirectX DevBlog：硬件加速 GPU 计划（HAGS）

* 链接：[Hardware Accelerated GPU Scheduling](https://devblogs.microsoft.com/directx/hardware-accelerated-gpu-scheduling/)
* 说明：官方介绍将显卡任务调度从 CPU 交由 GPU 专用调度器处理，同时也是 NVIDIA DLSS 帧生成（Frame Generation）等现代特性的必要前提。

#### <a id="r24"></a>R24 Microsoft Learn：鼠标加速与经典 11 格指针速度原生接口

* 链接：[SystemParametersInfoW function](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-systemparametersinfow)
* 说明：官方定义 `SPI_SETMOUSE`（关闭提高指针精确度时写 `{0, 0, 0}`）与 `SPI_SETMOUSESPEED`（范围 1–20，默认原始值 `10`，对应控制面板居中第 6 格）。

### 5.4 显卡设置与官方接口

#### <a id="r25"></a>R25 NVIDIA 官方系统延迟优化指南：Reflex 会自动覆盖低延迟模式

* 链接：[How To Reduce Lag - A Guide To Better System Latency](https://www.nvidia.com/en-us/geforce/guides/system-latency-optimization-guide/)
* 英文原句：
  > *"NVIDIA Reflex is more effective at reducing latency and operates independently of NVIDIA Ultra low latency mode. If both NVIDIA Reflex and the Ultra Low Latency mode are enabled, NVIDIA Reflex will override Ultra Low Latency functionality."*
* 白话翻译：NVIDIA Reflex 降延迟效果更好，若游戏内开了 Reflex，会自动接管并覆盖驱动层的低延迟模式。

#### <a id="r26"></a>R26 NVIDIA NVAPI 官方接口与纯 C# 开源实现参考

* 链接：[NVIDIA/nvapi 官方仓库](https://github.com/NVIDIA/nvapi) | [NVAPI 官方参考文档](https://docs.nvidia.com/nvapi/) | [nvidiaProfileInspector（纯 C# 标杆实现）](https://github.com/Orbmu2k/nvidiaProfileInspector)

#### <a id="r27"></a>R27 AMD ADLX 官方接口、互斥规则原句与 Anti-Lag 2 开源仓库

* 链接：[AMD ADLX 主页](https://gpuopen.com/adlx/) | [ADLX 官方手册](https://gpuopen.com/manuals/adlx/) | [GPUOpen ADLX 源码仓库](https://github.com/GPUOpen-LibrariesAndSDKs/ADLX) | [官方头文件 `I3DSettings.h`](https://raw.githubusercontent.com/GPUOpen-LibrariesAndSDKs/ADLX/main/SDK/Include/I3DSettings.h) | [Anti-Lag 2 开源 SDK](https://github.com/GPUOpen-LibrariesAndSDKs/AntiLag2-SDK) | [Rem0o/ADLXWrapper 参考封装](https://github.com/Rem0o/ADLXWrapper)
* 官方头文件 `I3DSettings.h` 英文原句：
  > *"When a mutually exclusive feature is enabled, AMD Radeon Anti-Lag is automatically disabled."*
* 白话翻译：启用互斥功能时，驱动会自动关闭原有关联开关，因此工具必须在修改前对整个互斥组拍快照。

#### <a id="r28"></a>R28 Blur Busters：G-SYNC 101 最佳设置与缩放延迟结论

* 链接：[Optimal G-SYNC Settings & Conclusion (p.14)](https://blurbusters.com/gsync/gsync101-input-lag-tests-and-settings/14/) | [Closing FAQ (p.15)](https://blurbusters.com/gsync/gsync101-input-lag-tests-and-settings/15/)
* 说明：给出可变刷新率黄金组合——驱动层开启 G-SYNC、垂直同步设为「开」作上限保护，并配合帧率限制在显示器最高刷新率以下 **3 FPS**；同时解释原生分辨率下 GPU / 显示器缩放均不触发缩放故延迟一致，非原生分辨率下现代 GPU 硬件缩放延迟极低且结果稳定。

#### <a id="r29"></a>R29 NVIDIA DLSS SDK & Programming Guide：为什么负 LOD 偏移必须保持「允许」

* 链接：[NVIDIA/DLSS (GitHub)](https://github.com/NVIDIA/DLSS)
* 说明：DLSS 从较低内部分辨率超分到目标分辨率时，需要通过负 mip-level / LOD 偏移（`DlssMipLevelBias`）按目标输出分辨率采样贴图；若在驱动里强行改为「锁定」（Clamp），偏移会被截断为 `0.0`，导致开 DLSS 的游戏贴图明显发糊。

#### <a id="r30"></a>R30 NVIDIA App 官方页面与驱动内建多语言说明

* 链接：[NVIDIA App 官方网站](https://www.nvidia.com/en-us/software/nvidia-app/)
* 说明：对照 NVIDIA App 官方简体中文 / 英文词条（`zh_CN.json` / `en_US.json`）确认：
  * **纹理过滤 - 质量为总控开关**：*"本设置允许您轻松决定是要偏重性能、质量还是两者之间的平衡。NVIDIA App 将根据用户偏好，作出所有适当的纹理过滤调整。"* / *"选择“高”质量，将关闭所有纹理过滤优化功能，以提供最佳视觉质量。"*
  * **三线性优化 / 各向异性采样优化**：前者仅影响 DirectX 程序并由质量档联动，后者官方文档注明 *"如果看到对象出现闪动，请选择“关闭”。"*
  * **垂直同步「快」（Fast Sync）**：*"快 – 与“VSYNC 关”类似，GPU 渲染不受限制，但是由于超过显示器刷新率的帧已丢失，所以不会产生撕裂现象。"*
  * **缩放 4 项与整数缩放**：`纵横比 / 无缩放 / 全屏幕 / 整数缩放` 与 `缩放设备（GPU / 显示器）`，其中整数缩放要求在 GPU 上执行缩放；`performScalingOnInfo` 原文：*"如果您希望图形卡执行所有缩放，请选择 GPU。"* / *"如果您希望显示器对 GPU 生成的图像进行缩放，请选择显示器。"*
  * **命名对齐**：`电源管理模式：正常`、`着色器缓存：驱动程序默认值`、`各向异性过滤：应用程序控制的`、`抗锯齿 - FXAA`、`Vulkan/OpenGL 现行方法：优先本机 / 优先在 DXGI 交换链上分层`。

#### <a id="r31"></a>R31 BenQ ZOWIE 官方支持文档：Display Mode 机身菜单缩放与 GPU 缩放互斥说明

* 链接：[ZOWIE Support](https://zowie.benq.com/en-us/support.html)
* 说明：卓威 XL 系列机身菜单（OSD）中的 **Display Mode** 提供 `Full`、`Aspect`、`1:1` 以及 `19"` / `22"` 等模拟小尺寸显示模式。若显卡驱动接管了缩放或仍输出原生分辨率信号，这些机身缩放选项会灰显不可选，此时才需在驱动中将缩放设备改为「显示器」。就纯延迟与画质而言，现代 GPU 硬件缩放通常低于 1 ms 且更稳定清晰（参见 [R28]），还避免显示器端缩放切屏（Alt+Tab）时的长时间黑屏，因此默认推荐始终为「GPU」。

[R1]: #r1
[R2]: #r2
[R3]: #r3
[R4]: #r4
[R5]: #r5
[R6]: #r6
[R7]: #r7
[R8]: #r8
[R9]: #r9
[R10]: #r10
[R11]: #r11
[R12]: #r12
[R13]: #r13
[R14]: #r14
[R15]: #r15
[R16]: #r16
[R17]: #r17
[R18]: #r18
[R19]: #r19
[R20]: #r20
[R21]: #r21
[R22]: #r22
[R23]: #r23
[R24]: #r24
[R25]: #r25
[R26]: #r26
[R27]: #r27
[R28]: #r28
[R29]: #r29
[R30]: #r30
[R31]: #r31
