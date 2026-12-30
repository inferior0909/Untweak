# Untweak 推荐依据与关键决定

这里整理了 Untweak 中每项推荐设置的理由、几个关键取舍，以及对应的官方资料和评测出处。

正文里的 \[1\] 这类编号都可以点，会直接跳到文末对应的参考资料。

## 目录

1. [关键决定](#1-关键决定)
2. [Windows 设置推荐理由](#2-windows-设置推荐理由)
3. [显卡设置推荐理由](#3-显卡设置推荐理由)
4. [参考资料](#4-参考资料)

---

## 1. 关键决定

### 1.1 为什么用「平衡计划 + 最佳性能模式」，不用「高性能 / 卓越性能」

- **现代电源模式只在「平衡」计划下可用**：按微软官方文档，切换到传统的「高性能」「卓越性能」或自定义电源计划后，Windows 设置里的电源模式滑块会失效，同时也会影响 EcoQoS 后台调度 [1] [2] [3] [4]。
- **兼顾响应、待机功耗与现代调度的默认方案**：「平衡」计划搭配「最佳性能」模式，目的是在保持游戏响应的同时，让后台服务、更新和索引仍可由系统按 EcoQoS 标记放到更省电的核心和频率上，给前台游戏留出散热余量 [3] [4] [5] [6]。这是面向大多数现代 Windows 设备的通用默认推荐。
- **关于具体平台实测的参考范围**：以 Tom's Hardware 与 TechPowerUp 对 Intel Core Ultra 200S 系列桌面处理器在 Windows 11 24H2 与新 BIOS 下的复测 [12]，以及 Puget Systems 的功耗与能效实测 [13] 作为参考案例，补丁更新后「平衡」模式的早期调度偏差已修正，长期全局固定传统「高性能」并未带来普遍帧率收益，反而会抬高待机功耗。不同代际平台表现仍有差异，建议用「效果验证」以本机实测为准。

### 1.2 为什么 AMD 双 CCD X3D 处理器要额外保护

参考 GamersNexus 与 TechPowerUp 在双 CCD 锐龙处理器评测中的实测结果 [7] [8]，AMD 的双 CCD 锐龙 X3D 处理器需要「平衡」电源计划、游戏模式和 Game Bar 一起配合，才能把游戏优先放到大缓存核心上。所以在这类处理器上，软件会：

- 自动隐藏「高性能 / 卓越性能」选项。
- 如果「游戏模式」已开启，软件会自动锁定，防止误关。
- 关闭后台录制（GameDVR）时，只关回放缓冲，保留 Game Bar 识别游戏的能力。

### 1.3 为什么不建议关闭 Intel 能效核（E-Core）

目前常见处理器里，调度机制最需要单独留意的，除了上面的 AMD 双 CCD 锐龙 X3D 处理器，就是采用大小核架构的 Intel 处理器。在正常配合 Windows 11 调度器使用时，能效核负责分担后台和多线程任务，不必手动关闭。以较新的 Intel Core Ultra 200 系列为例，按 TechPowerUp 的架构分析 [9]，这一代取消了性能核超线程，转而依靠能效核补足多线程算力；在 Chips and Cheese 的游戏实测中，哪怕只用能效核也能流畅运行不少游戏 [10]；PC Gamer 的评测结果也显示，关掉能效核对提升游戏帧率并无普遍帮助，反而会明显拖慢多线程性能 [11]。

### 1.4 为什么保留全屏优化（FSO）

微软的实测数据表明，全屏优化（FSO）的游戏表现不比传统独占全屏差 [19]。如果再打开「窗口化游戏优化」这一功能，还能明显降低无边框窗口游戏的延迟 [18]。

### 1.5 为什么台式机和笔记本的显卡功耗推荐方案不同

笔记本厂商具备独立的功耗和散热策略，所以 Untweak 会先看有没有电池来区分设备形态 [14]。不少竞技网游或开启限帧后显卡负载只有 20%–50%，驱动在「正常」模式下可能为了省电频繁升降频率状态，在轻重场景切换瞬间带来帧时间波动；插电台式机没有续航限制且散热余量更充足，作为游戏向工具默认把更稳定的频率响应放在待机省电前面，因此台式机默认推荐「最高性能优先」。笔记本默认推荐「正常」，从而兼顾续航和温度。

**注意**：全局开启「最高性能优先」后，桌面待机功耗通常会高一些（随显卡型号与多屏/高刷配置不同，约多 15–40W）。如果日常以办公/挂机为主、更在意待机省电与低温，可直接选回「正常」，或改为在 NVIDIA App 里仅对轻负载竞技游戏单独开启「最高性能优先」。

### 1.6 为什么这几项默认锁定，不能改？

- **Game Bar 快捷呼出**：Windows 原生没有单独关掉 `Win+G` 快捷键的开关，而且 AMD 双 CCD X3D 处理器出于前面提到的额外保护，必须保留 Game Bar [7] [8]。
- **NVIDIA 缩放模式与缩放设备**：官方的公开接口没给第三方开放，直接去 NVIDIA App 或控制面板里调更稳妥 [30]。
- **NVIDIA 低延迟模式**：部分新驱动限制了第三方同步写入这一项。检测到不能写时，软件会自动锁定并给出设置路径。如果游戏里已经开了 Reflex，本来也会自动覆盖驱动里的低延迟模式 [25] [30]。

另外，如果某项功能当前系统、驱动或显示器不支持，或触发了前面的 X3D 处理器保护，软件也会自动锁住并写明原因。

---

## 2. Windows 设置推荐理由

### 2.1 常规与电源

| 设置项 | 默认推荐 | 理由与说明 | 依据 |
| :--- | :--- | :--- | :--- |
| **电源计划与电源模式** | 平衡 + 最佳性能 | 兼顾满载响应和低待机功耗，不会打乱现代处理器调度。 | [1] [2] [7] [8] [12] [13] |
| **游戏模式** | 开 | 玩游戏时可以减少后台更新和弹窗打扰，并且能更好地配合官方的核心调度策略。 | [7] [8] |
| **后台录制（GameDVR）** | 关 | 停掉后台的持续录屏，减少显卡占用和微卡顿（部分 Win10 版本默认是开的）。AMD 双 CCD X3D 处理器上只关回放缓冲，保留 Game Bar 的识别功能。 | [7] [8] |

### 2.2 输入设备

| 设置项 | 默认推荐 | 理由与说明 | 依据 |
| :--- | :--- | :--- | :--- |
| **提高指针精确度（鼠标加速）** | 关 | 关掉系统加速，让游戏里每次移动鼠标的距离稳定一致。 | [24] |
| **鼠标指针速度** | 第 6 格（原始值） | 就是经典控制面板滑条的正中间，不额外加快或放慢指针移动。 | [24] |
| **粘滞键 / 筛选键 / 切换键弹窗** | 关 | 防止游戏里连按 Shift 弹出提示框从而切回桌面。只清掉热键弹窗开关。如果你本来就主动开了无障碍功能，这一选项会帮你保留。 | [16] |

### 2.3 图形与音频

| 设置项 | 默认推荐 | 理由与说明 | 依据 |
| :--- | :--- | :--- | :--- |
| **检测到通信活动时** | 不执行任何操作 | 防止一开语音软件，系统就把游戏声音自动压低。 | [17] |
| **窗口化游戏优化** | 开 | 降低无边框窗口模式游戏的画面延迟，体验更接近全屏。低于 Windows 11 22H2 时自动锁定。 | [18] |
| **硬件加速 GPU 计划（HAGS）** | 开（需重启） | 让显卡自己管理画面调度，也是 DLSS 帧生成等功能的必要前提。低于 Windows 10 2004 时自动锁定。 | [23] |

### 2.4 系统行为

| 设置项 | 默认推荐 | 理由与说明 | 依据 |
| :--- | :--- | :--- | :--- |
| **Windows 更新传递优化** | 关 | Windows 默认会把更新文件传给别的电脑，也会从别的电脑下载。关掉后既不上传给别人，也不从别人那里下载，避免打游戏时后台上传占用网速。系统更新仍会从微软服务器正常下载安装。 | [20] |
| **动画效果与透明效果** | 按个人习惯 | 关掉后桌面操作看起来更干脆，但没了动画和透明效果，对游戏帧率几乎没影响。 | |
| **系统推荐与广告提示** | 关 | 关掉开始菜单、锁屏、资源管理器里的推广和引导提示。 | |

### 2.5 进阶选项

| 设置项 | 默认推荐 | 理由与说明 | 依据 |
| :--- | :--- | :--- | :--- |
| **Windows 搜索索引（WSearch）** | 开 | 关掉对游戏帧率几乎没帮助，反而会让开始菜单和文件夹搜文件明显变慢。 | |
| **合并系统服务进程（SvcHost）** | 关（需重启） | 内存超过 3.5 GB 时，Windows 默认会把服务进程拆开。合并只是让任务管理器里的进程数看着少一点，对游戏帧率没提升，还会降低稳定性。 | [21] |
| **后台电源节流（EcoQoS）** | 开（需重启） | 自动降低后台网页和软件的耗电与发热，不会限制前台游戏性能。 | [3] [4] [5] [6] |
| **Game Bar 快捷呼出** | 锁定 | Windows 没有单独关掉 `Win+G` 的开关。怕误触可以直接用键盘的锁 Win 键。普通电脑也能在「系统 → 系统组件」里限制后台，但 AMD 双 CCD X3D 处理器必须保留。 | [7] [8] |

---

## 3. 显卡设置推荐理由

### 3.1 NVIDIA（最多 14 项）

| # | 设置项 | 默认推荐 | 理由与说明 | 依据 |
| :--- | :--- | :--- | :--- | :--- |
| 1 | **低延迟模式** | 开 | 缩短操作到画面的延迟。游戏里开了 Reflex 时以游戏为准。驱动限制第三方同步写入时会自动锁定，并指引去 NVIDIA App 里改。 | [25] [30] |
| 2 | **电源管理模式** | 台式机：最高性能优先<br>笔记本：正常 | 避免显卡在轻载场景频繁升降频率带来帧时间波动。全局开启后待机功耗会变高（约 15-40W），在意待机省电可改为「正常」，并在 NVIDIA App 里为特定竞技游戏单独开启「最高性能优先」。 | [14] [30] |
| 3 | **着色器缓存大小** | 系统盘剩余空间 ≥ 50 GB：无限制<br>否则：驱动程序默认值 | 硬盘空间够用时可以保留更多游戏的着色器缓存，避免换游戏时旧缓存被清掉导致重新卡顿。 | [30] |
| 4 | **G-SYNC** | 全屏模式（显示器支持时） | 让显示器刷新率跟着帧率走，显示器不支持时隐藏该项。切换后会自动联动下面「垂直同步」和「最大帧速率」的推荐值。 | [28] [30] |
| 5 | **垂直同步** | 无 G-SYNC：使用 3D 应用程序设置<br>有 G-SYNC：开 | 含「快（Fast Sync）」「自适应」「自适应（半刷新率）」选项，方便按刷新率和帧率场景选择。 | [28] [30] |
| 6 | **最大帧速率** | 无 G-SYNC：关<br>有 G-SYNC：主屏最高刷新率减 3（仅副屏支持时按该副屏算） | 参考 Blur Busters 的 G-SYNC 实测，配合 G-SYNC 限帧可防止帧率顶到上限后触发传统垂直同步延迟。**如果某款游戏支持 NVIDIA Reflex 或自带更稳定的帧率上限，可优先使用游戏内设置，不强求一定全局限帧**。 | [28] |
| 7 | **首选刷新率** | 最高可用 | 驱动默认是「应用程序控制的」，改成最高可用能避免全屏游戏误跑低刷新率。 | [26] |
| 8 | **缩放模式** | 锁定，按个人习惯 | 官方没开放修改接口，软件里给出纵横比 / 无缩放 / 全屏幕 / 整数缩放 4 项说明和设置位置。 | [30] |
| 9 | **缩放设备** | 锁定，推荐 GPU | 官方没开放修改接口。具体原因见下面说明。 | [28] [30] [31] |
| 10 | **各向异性过滤** | 应用程序控制的 | 提升远处地面、墙面等倾斜纹理的清晰度。游戏里自带这个选项时，建议优先在游戏里调。 | [30] |
| 11 | **纹理过滤 - 质量** | 质量 | 总控开关，画质接近「高质量」且负载更低。具体原因见下面说明。 | [29] [30] |
| 12 | **抗锯齿 - FXAA** | 关 | 能减少锯齿，但会让整个画面变糊，不容易辨认远处目标。 | [30] |
| 13 | **线程优化** | 自动 | 交给驱动自己判断就好。强行开启可能会让个别老游戏卡顿。 | [30] |
| 14 | **Vulkan/OpenGL 现行方法** | 自动 | 只对 Vulkan / OpenGL 游戏生效。遇到窗口化延迟或画面异常时，再手动切换尝试。 | [30] |

#### 三个常见疑问

- **G-SYNC 怎么搭配最好**：参考显示器测试网站 Blur Busters 在《G-SYNC 101》中的实测结论，开启 G-SYNC 时，推荐在驱动里把垂直同步设为「开」，同时把最大帧速率限制在显示器最高刷新率减 3 帧 [28]。
- **缩放设备为什么推荐 GPU**：原生分辨率下不会触发缩放，GPU 和显示器延迟完全一样。非原生分辨率（比如 4:3 拉伸、低分辨率或整数缩放）下，按 Blur Busters 的实测与厂商说明 [28] [30] [31]，现代 GPU 硬件缩放延迟低于 1 ms，画面清晰，还能避开切屏（Alt+Tab）时的长时间黑屏。只有需要使用显示器机身菜单（OSD）自带的模拟小尺寸或缩放模式（比如部分电竞屏的 Display Mode）时，才需要切回「显示器」。
- **纹理过滤为什么只调「质量」一项**：NVIDIA 把「质量」做成了总控开关，三线性优化和各向异性采样优化会跟着它自动调整。而在开着 DLSS 的游戏里，负 LOD 偏移必须保持默认的「允许」，如果强行改成「锁定」，贴图会明显变糊 [29] [30]。

### 3.2 AMD（10 项 · 实验性支持）

> 开发者目前没有 AMD 独显真实机器，所以功能暂时标为**实验性支持**，欢迎 A 卡用户提 Issue 反馈实际使用情况。

| # | 设置项 | 默认推荐 | 理由与说明 | 依据 |
| :--- | :--- | :--- | :--- | :--- |
| 1 | **Radeon Anti-Lag** | 按个人习惯 | 标准的驱动降延迟功能，不影响反作弊。仅与 Radeon Chill 互斥，开启前会先备份并关闭 Chill，不改动 Radeon Boost。 | [27] |
| 2 | **关闭常见副作用选项** | 开 | 一键关掉 Radeon Boost（动态降分辨率）、RSR（Radeon Super Resolution 超分辨率）和 AFMF（AMD Fluid Motion Frames 插帧）这些容易让画面发糊或延迟波动的附加特效。若三项原本就全关且没有可恢复的备份，会禁用「关」并提示去 AMD Software 开启。 | [27] |
| 3 | **FreeSync** | 开（显示器支持时） | 开启后会自动联动下面「等待垂直刷新」和「帧率目标控制」的推荐值。 | [27] [28] |
| 4 | **等待垂直刷新** | 无 FreeSync：除非应用指定，否则关闭<br>有 FreeSync：始终开启 | 普通显示器开垂直同步会增加延迟，只有在开启 FreeSync 时才建议配合限帧打开。 | [27] [28] |
| 5 | **帧率目标控制（FRTC）** | 无 FreeSync：关<br>有 FreeSync：主屏最高刷新率减 3 | 参考 Blur Busters 的可变刷新率实测，配合 FreeSync 和等待垂直刷新一起使用。如果某款游戏自带更稳定的帧率上限，可优先使用游戏内设置，不强求一定全局限帧。 | [27] [28] |
| 6 | **Radeon Enhanced Sync** | 关 | 帧率接近或低于刷新率时容易出现卡顿。 | [27] |
| 7 | **缩放模式** | 按个人习惯 | 提供保持纵横比 / 全屏 / 居中三种选项；显卡缩放关闭时会显示「显卡缩放已关闭」，选定任一模式后应用会自动开启，还原时恢复原状态。 | [27] |
| 8 | **各向异性过滤** | 使用应用程序设置 | 游戏里自带这个选项时，建议优先在游戏里调。 | [27] |
| 9 | **形态抗锯齿（MLAA）** | 关 | 会降低整体画面清晰度，不利于辨认远处目标。 | [27] |
| 10 | **曲面细分模式** | AMD 优化 | 交给驱动自动平衡画质和性能就好。 | [27] |

AMD 驱动里有几项功能互相排斥（Anti-Lag 与 Chill、等待垂直刷新与 Enhanced Sync），开了一项会影响另一项 [27]。修改前会连同互斥项一并保存原始状态；应用和还原时都会按驱动要求的顺序写入（先启用功能再写数值，FRTC 会先检查允许的帧率范围；还原时只恢复当前单项，以及应用它时一并改动的互斥项）并立刻读回核对，未生效或读回失败时会保留备份。驱动升级后新增了原本不支持的功能时，只补录新功能的原始值，不覆盖旧备份。同时有 AMD 独显和核显时，只读写独显；只有核显时照常改核显。FreeSync 和缩放模式跟着屏幕走，RSR 和 AFMF 是驱动的全局开关，都不按显卡区分。任何一项写入失败或核对不上时，会自动退回到这次修改之前的状态并报告失败；多显卡筛选（优先独显）与写入失败自动退回这两点目前只用模拟驱动测过，作者暂时没有 AMD 独显实机可以测试。

### 3.3 接了几块屏幕时怎么算

- **限帧为什么推荐主屏的值**：最大帧速率和 FRTC 都对整块显卡生效，只能设一个值。如果按刷新率最低的那块屏算，主屏玩游戏时会白白少很多帧，因此开启 G-SYNC 或 FreeSync 时推荐主屏最高刷新率减 3（若仅副屏支持 G-SYNC，则推荐该副屏对应的值），没开时推荐「关」；软件同时会列出各屏去重后的预设值（合计最多 4 个，写明对应哪块屏），也能自己填。
- **G-SYNC 为什么要求主屏**：NVIDIA 要求支持 G-SYNC 的屏幕必须是 Windows 主显示器 [32]。只有副屏支持时，首页会提醒把那块屏设为主屏。
- **FreeSync 和缩放模式为什么一次统一全部屏幕**：这两项在 AMD 显卡上是每块屏各自的设置，各屏不一样时会显示「部分开启（2/3）」或「各屏不同」。选一次统一全部屏幕更省事，不用逐块去改，还原时每块屏仍会恢复各自原来的值。
- **副屏刷新率低为什么不提醒**：副屏用 60 Hz 很常见，提醒反而烦人。所以首页只在主屏的刷新率没开到最高时提醒。

---

## 4. 参考资料

以下按主题列出本文及软件检测、还原点功能参考的官方文档、驱动规范与硬件评测。其中部分站点（如 `[28]` Blur Busters）启用了反爬虫策略，需在浏览器中直接打开。

### 4.1 电源管理与处理器调度（Microsoft 官方文档）

1. <a id="ref-1"></a>Microsoft. *Customize the Windows performance power slider*. Microsoft Learn. [原文链接](https://learn.microsoft.com/en-us/windows-hardware/customize/desktop/customize-power-slider)
2. <a id="ref-2"></a>Microsoft. *Change the power mode for your Windows PC*. Microsoft Support. [原文链接](https://support.microsoft.com/en-us/windows/change-the-power-mode-for-your-windows-pc-c2aff038-22c9-f46d-5ca0-78696fdf2de8)
3. <a id="ref-3"></a>Microsoft Performance Diagnostics Team. *Introducing EcoQoS*. Microsoft DevBlogs. [原文链接](https://devblogs.microsoft.com/performance-diagnostics/introducing-ecoqos/)
4. <a id="ref-4"></a>Microsoft Performance Diagnostics Team. *Reduce Process Interference with Task Manager Efficiency mode*. Microsoft DevBlogs. [原文链接](https://devblogs.microsoft.com/performance-diagnostics/reduce-process-interference-with-task-manager-efficiency-mode/)
5. <a id="ref-5"></a>Microsoft. *Heterogeneous Power Scheduling — SchedulingPolicy*. Microsoft Learn. [原文链接](https://learn.microsoft.com/en-us/windows-hardware/customize/power-settings/configuration-for-hetero-power-scheduling-schedulingpolicy)
6. <a id="ref-6"></a>Microsoft. *Heterogeneous Power Scheduling — ShortSchedulingPolicy*. Microsoft Learn. [原文链接](https://learn.microsoft.com/en-us/windows-hardware/customize/power-settings/configuration-for-hetero-power-scheduling-shortschedulingpolicy)

### 4.2 现代处理器架构与游戏调度实测（参考案例）

> 以下具体处理器型号的硬件媒体评测仅用于佐证常见特殊架构（AMD 双 CCD 锐龙 X3D、Intel 大小核）的调度行为参考，不作为所有处理器的绝对结论。

7. <a id="ref-7"></a>GamersNexus (2024, September). *AMD Ryzen 9 9950X CPU Review & Benchmarks*. [原文链接](https://gamersnexus.net/cpus/amd-ryzen-9-9950x-cpu-review-benchmarks-vs-7950x-9700x-14900k-more)
8. <a id="ref-8"></a>TechPowerUp (2025, March). *AMD Ryzen 9 9950X3D Review — Test Setup & Conclusion*. [测试环境页](https://www.techpowerup.com/review/amd-ryzen-9-9950x3d/5.html) · [结论页](https://www.techpowerup.com/review/amd-ryzen-9-9950x3d/29.html)
9. <a id="ref-9"></a>TechPowerUp (2024, October). *Intel Core Ultra 9 285K Review — Architecture*. [评测首页](https://www.techpowerup.com/review/intel-core-ultra-9-285k/) · [架构分析页](https://www.techpowerup.com/review/intel-core-ultra-9-285k/3.html)
10. <a id="ref-10"></a>Chips and Cheese (2025, August). *Skymont in Gaming Workloads*. [原文链接](https://chipsandcheese.com/p/skymont-in-gaming-workloads)
11. <a id="ref-11"></a>PC Gamer (2024, October). *Intel Core Ultra 9 285K CPU review*. [原文链接](https://www.pcgamer.com/hardware/processors/intel-core-ultra-9-285k-review/)
12. <a id="ref-12"></a>Tom's Hardware (2025, January). *Intel's Arrow Lake fix analysis*. [原文链接](https://www.tomshardware.com/pc-components/cpus/intels-arrow-lake-fix-doesnt-fix-overall-gaming-performance-or-correct-the-companys-bad-marketing-claims-core-ultra-200s-still-trails-amd-and-previous-gen-chips) · [TechPowerUp 24H2 与 0x114 微码复测](https://www.techpowerup.com/review/arrow-lake-retested-with-latest-24h2-updates-and-new-bios/)
13. <a id="ref-13"></a>Puget Systems (2024, November). *Power Draw, Cooling, and Efficiency: Intel Core Ultra 200S*. Puget Systems Labs. [原文链接](https://www.pugetsystems.com/labs/articles/power-draw-cooling-and-efficiency-intel-core-ultra-200s/)

### 4.3 Windows 系统机制与图形接口（Microsoft 官方文档）

14. <a id="ref-14"></a>Microsoft. *SYSTEM_POWER_STATUS structure*. Microsoft Learn. [原文链接](https://learn.microsoft.com/en-us/windows/win32/api/winbase/ns-winbase-system_power_status)
15. Microsoft. *SRSetRestorePointW function*. Microsoft Learn. [原文链接](https://learn.microsoft.com/en-us/windows/win32/api/srrestoreptapi/nf-srrestoreptapi-srsetrestorepointw)
16. <a id="ref-16"></a>Microsoft. *Disabling Shortcut Keys in Games*. Microsoft Learn. [原文链接](https://learn.microsoft.com/en-us/windows/win32/dxtecharts/disabling-shortcut-keys-in-games)
17. <a id="ref-17"></a>Microsoft. *Disabling the Default Ducking Experience*. Microsoft Learn. [原文链接](https://learn.microsoft.com/en-us/windows/win32/coreaudio/disabling-the-ducking-experience)
18. <a id="ref-18"></a>Microsoft DirectX Team. *Updates in Graphics and Gaming*. Microsoft DirectX DevBlog. [原文链接](https://devblogs.microsoft.com/directx/updates-in-graphics-and-gaming/)
19. <a id="ref-19"></a>Microsoft DirectX Team. *Demystifying Fullscreen Optimizations*. Microsoft DirectX DevBlog. [原文链接](https://devblogs.microsoft.com/directx/demystifying-full-screen-optimizations/)
20. <a id="ref-20"></a>Microsoft. *Delivery Optimization reference*. Microsoft Learn. [原文链接](https://learn.microsoft.com/en-us/windows/deployment/update/waas-delivery-optimization-reference)
21. <a id="ref-21"></a>Microsoft. *Service host grouping in Windows 10*. Microsoft Learn. [原文链接](https://learn.microsoft.com/en-us/windows/application-management/svchost-service-refactoring)
22. Microsoft. *Windows System Diagnostics & Settings Reference Set*. Microsoft Learn. [Introduction to the page file](https://learn.microsoft.com/en-us/troubleshoot/windows-client/performance/introduction-to-the-page-file) · [GetPerformanceInfo](https://learn.microsoft.com/en-us/windows/win32/api/psapi/nf-psapi-getperformanceinfo) · [CM_Get_First_Log_Conf](https://learn.microsoft.com/en-us/windows/win32/api/cfgmgr32/nf-cfgmgr32-cm_get_first_log_conf) · [fsutil behavior](https://learn.microsoft.com/en-us/windows-server/administration/windows-commands/fsutil-behavior) · [Variable refresh rate displays](https://learn.microsoft.com/en-us/windows/win32/direct3ddxgi/variable-refresh-rate-displays) · [Launch Windows Settings](https://learn.microsoft.com/en-us/windows/apps/develop/launch/launch-settings-app) · [Enable memory integrity](https://learn.microsoft.com/en-us/windows/security/hardware-security/enable-virtualization-based-protection-of-code-integrity)
23. <a id="ref-23"></a>Microsoft DirectX Team. *Hardware Accelerated GPU Scheduling*. Microsoft DirectX DevBlog. [原文链接](https://devblogs.microsoft.com/directx/hardware-accelerated-gpu-scheduling/)
24. <a id="ref-24"></a>Microsoft. *SystemParametersInfoW function*. Microsoft Learn. [原文链接](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-systemparametersinfow)

### 4.4 显卡驱动、显示同步与缩放规范（厂商文档与专业测试）

25. <a id="ref-25"></a>NVIDIA. *How To Reduce Lag — A Guide To Better System Latency*. NVIDIA GeForce Guides. [原文链接](https://www.nvidia.com/en-us/geforce/guides/system-latency-optimization-guide/)
26. <a id="ref-26"></a>NVIDIA & Community. *NVAPI SDK, Reference & Reference Implementation*. [NVIDIA/nvapi](https://github.com/NVIDIA/nvapi) · [NVAPI 官方文档](https://docs.nvidia.com/nvapi/) · [nvidiaProfileInspector](https://github.com/Orbmu2k/nvidiaProfileInspector)
27. <a id="ref-27"></a>AMD GPUOpen. *ADLX SDK & Anti-Lag 2 SDK*. [ADLX 主页](https://gpuopen.com/adlx/) · [ADLX 手册](https://gpuopen.com/manuals/adlx/) · [ADLX 仓库](https://github.com/GPUOpen-LibrariesAndSDKs/ADLX) · [`I3DSettings.h`](https://raw.githubusercontent.com/GPUOpen-LibrariesAndSDKs/ADLX/main/SDK/Include/I3DSettings.h) · [Anti-Lag 2 SDK](https://github.com/GPUOpen-LibrariesAndSDKs/AntiLag2-SDK) · [ADLXWrapper](https://github.com/Rem0o/ADLXWrapper)
28. <a id="ref-28"></a>Blur Busters. *G-SYNC 101: Optimal G-SYNC Settings, Conclusion & Closing FAQ*. [Optimal Settings (p.14)](https://blurbusters.com/gsync/gsync101-input-lag-tests-and-settings/14/) · [Closing FAQ (p.15)](https://blurbusters.com/gsync/gsync101-input-lag-tests-and-settings/15/)
29. <a id="ref-29"></a>NVIDIA. *DLSS SDK & Programming Guide*. [NVIDIA/DLSS](https://github.com/NVIDIA/DLSS)
30. <a id="ref-30"></a>NVIDIA. *NVIDIA App*（官方说明与内置多语言词条）. [原文链接](https://www.nvidia.com/en-us/software/nvidia-app/)
31. <a id="ref-31"></a>BenQ ZOWIE. *ZOWIE Monitor Support — Display Mode Documentation*. [原文链接](https://zowie.benq.com/en-us/support.html)
32. <a id="ref-32"></a>NVIDIA. *NVIDIA Control Panel Help: To use variable refresh rates*. [原文链接](https://www.nvidia.com/content/Control-Panel-Help/vLatest/en-us/mergedProjects/Display/To_use_variable_refresh_rates.htm)

[1]: #ref-1
[2]: #ref-2
[3]: #ref-3
[4]: #ref-4
[5]: #ref-5
[6]: #ref-6
[7]: #ref-7
[8]: #ref-8
[9]: #ref-9
[10]: #ref-10
[11]: #ref-11
[12]: #ref-12
[13]: #ref-13
[14]: #ref-14
[16]: #ref-16
[17]: #ref-17
[18]: #ref-18
[19]: #ref-19
[20]: #ref-20
[21]: #ref-21
[23]: #ref-23
[24]: #ref-24
[25]: #ref-25
[26]: #ref-26
[27]: #ref-27
[28]: #ref-28
[29]: #ref-29
[30]: #ref-30
[31]: #ref-31
[32]: #ref-32
