<img src="https://raw.githubusercontent.com/inferior0909/Untweak/v0.1.1/Assets/Icon/icon.png" alt="Untweak" width="96">

## Untweak v0.1.1（中文）

开源的 Windows 10/11（64 位）游戏环境检查与优化工具：改之前先备份，随时能还原，单文件免安装。

### v0.1.1 更新内容
- **核心逻辑与功能升级**：
  - **写入后严格回读与自动撤回**：所有核心设置项（涵盖 Windows 专属设置与显卡项）在写入后强制回读校验，一旦未生效或有偏差立刻自动撤回本次修改并引导报错，确保每次操作“要么完全成功，要么毫发无损”。
  - **效果验证强化**：测帧对比现在会自动核对前后的游戏进程名与显示参数（分辨率/刷新率），防止跨游戏对比；对比结论不再取百分比均值，而是根据平均帧数与 1% Low 各自的方向给出客观定性判断，并将“帧时间”指标正名为“忙碌耗时”（仅作中性参考）。
  - **恢复初始设置预览**：原「全部还原」更名为「恢复初始设置」，并在执行前弹窗预览将要恢复的具体项目清单（明确区分本工具改过的与在其他地方改过的设置）。
  - **NVIDIA 显卡建议更新**：台式机继续默认推荐「最高性能优先」保障频率稳定，而笔记本显卡默认推荐「正常」模式以兼顾续航和温度。
- **备份、还原与稳定性改进**：
  - 修复「Windows 更新传递优化」首次备份不完整时，「恢复初始设置」可能误报成功或清掉完整单项备份的问题。
  - 多步骤写入的 Windows 设置中途失败时，自动撤回已改步骤并保留原始备份；还原操作增加回读校验；备份搜索服务延迟启动项时准确区分“不存在”与“读取异常”。
  - 管理员子进程新增单次请求编号核对与还原结果前置确认；效果验证新增采集总等待超时保护。
- **界面与交互优化**：
  - 错误弹窗和 AMD 驱动异常页的报错正文改为可选中复制；多块显示器首页补充「可变刷新率」状态；深浅色主题对比度调优，底部状态提示支持换行。
  - 接通「关于」页的爱发电及深浅色自适应微信/支付宝赞助入口（海外暂未开通）。
- **构建与安全溯源**：
  - 在 GitHub Actions 工作流中新增官方**构建溯源证明（Build Provenance）**，配套文档已更新严谨的安全指引：用户除了比对 SHA-256 指纹外，还可用 `gh attestation verify` 确保证明链。
  - 自动构建固定至 `windows-2025` 与 `.NET 8.0.4xx`，精简统一中英文 README 与已知问题。

### 权限说明（哪些操作会弹出管理员授权 / UAC）
软件默认用**普通权限**启动，只读体检和大多数用户级 Windows 设置都不会申请管理员权限。只有执行以下 4 类操作时，才会按需弹出 Windows 管理员授权（UAC）：
1. 应用或还原**系统级 Windows 设置**与**显卡设置**。
2. 创建 Windows 系统还原点。
3. 开启系统盘固态硬盘 TRIM。
4. 运行内置 PresentMon 进行 60 秒帧数对比验证。

### 下载与说明
- **下载哪个**：下载 `Untweak.exe` 直接运行即可（单文件免安装）。`SHA256SUMS.txt` 是文件指纹，另外两个文件是开源协议。
- **核对文件指纹与构建溯源**：在命令提示符（CMD）或 PowerShell 里运行 `certutil -hashfile Untweak.exe SHA256`，结果和 `SHA256SUMS.txt` 一致（不区分大小写）说明文件未被篡改。如需更高级别的安全确认，可通过 `gh attestation verify` 核验官方的 GitHub Actions 构建溯源证明。
- **SmartScreen 提醒**：个人开源项目目前没有购买签名证书，第一次运行时 Windows 可能弹出提醒。核对指纹无误后，点「更多信息」→「仍要运行」。
- **AMD 显卡（实验性支持）**：AMD 显卡设置通过官方驱动接口（ADLX / `amdadlx64.dll`）读写，目前仍为**实验性支持**——开发者暂无 AMD 独显实机，多显卡筛选与写入失败自动退回仅通过模拟驱动测过。欢迎 A 卡玩家先运行只读命令 `Untweak.exe --self-check selfcheck.txt`，将报告发到 [Issues](https://github.com/inferior0909/Untweak/issues) 反馈实机情况。
- **开源协议**：GPL-3.0-only。

---

## Untweak v0.1.1 (English)

An open-source gaming checkup and optimizer for Windows 10/11 (64-bit). It backs up before changing anything, restores at any time, and runs as a single portable file.

### What's Changed in v0.1.1
- **Core Logic & Feature Upgrades**:
  - **Strict Read-Back & Auto Rollback**: All core settings (Windows & GPU) are now strictly read back after being applied. Any discrepancy instantly triggers an automatic rollback and error prompt, ensuring changes either succeed completely or leave no trace.
  - **Enhanced Verification**: The PresentMon test now verifies before/after game process names and display parameters (resolution/refresh rate) to prevent mismatched comparisons. Conclusions are determined directionally by Average FPS and 1% Low individually. The "Frame Time" metrics are renamed to neutral "Busy Time".
  - **Restore Preview**: "Restore All" is renamed to "Restore Initial Settings", which now displays a preview list of exactly what will be restored (separating tool-modified items from external changes).
  - **NVIDIA GPU Recommendations**: Desktops retain the "Prefer Maximum Performance" recommendation for consistency, while laptops default to "Normal" to balance battery life and thermals.
- **Backup, Restore & Reliability**:
  - Fixed an issue where restoring Delivery Optimization could misreport success if the initial backup was incomplete.
  - Multi-step Windows tweaks automatically roll back partial changes on failure. Restores now include read-back verifications before clearing undo records.
  - Hardened elevated worker communication with per-request IDs and staged restores on temporary backups. Added timeouts for PresentMon capture sessions.
- **UI & Usability**:
  - Error dialog texts are now selectable for easy copying. Multi-display setups show Variable Refresh Rate status. Darkened scrollbar thumbs and wrapped bottom status texts.
  - Connected the About dialog's support button to the README sponsorship section (Mainland China channels only).
- **Build & Security Provenance**:
  - Added official **Build Provenance** to the GitHub Actions workflow. Documentation updated to guide users to verify the chain using `gh attestation verify` alongside standard SHA-256 hash checks.
  - Pinned workflows to `windows-2025` and `.NET 8.0.4xx`, and streamlined English and Chinese READMEs.

### Permissions (When UAC Admin Prompts Appear)
Untweak starts with **standard user rights**—the full read-only checkup and most per-user Windows tweaks never ask for elevation. It requests Windows admin permission (UAC) on demand only when you:
1. Apply or restore **system-wide Windows settings** or **GPU settings**.
2. Create a Windows System Restore Point.
3. Enable SSD TRIM on the system drive.
4. Run the built-in PresentMon 60-second frame rate verification.

### Download & Notes
- **What to download**: Download `Untweak.exe` and run it directly. `SHA256SUMS.txt` holds the SHA-256 hash; the other two files are licenses.
- **Verify Hash & Provenance**: Run `certutil -hashfile Untweak.exe SHA256` in Command Prompt (CMD) or PowerShell and compare the output with `SHA256SUMS.txt` (case-insensitive) to ensure integrity. For advanced verification, use `gh attestation verify` to check the official GitHub Actions build provenance.
- **SmartScreen warning**: Untweak is not code-signed yet, so Windows may warn on first launch. After verifying the hash, click **More info** → **Run anyway**.
- **AMD GPUs (Experimental)**: AMD settings use the official ADLX interface (`amdadlx64.dll`) and remain **experimental**—the developer does not have a physical AMD discrete GPU, so multi-GPU selection and automatic rollback have only been tested with a simulated driver. AMD users are welcome to run the read-only command `Untweak.exe --self-check selfcheck.txt` and share the output in [Issues](https://github.com/inferior0909/Untweak/issues).
- **License**: GPL-3.0-only.
