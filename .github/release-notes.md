<img src="https://raw.githubusercontent.com/inferior0909/Untweak/v0.1.0/Assets/Icon/icon.png" alt="Untweak" width="96">

## Untweak v0.1.0（中文）

开源的 Windows 10/11（64 位）游戏环境检查与优化工具，改之前先备份，随时能还原，免安装。

### 主要功能
- **只读体检**：用普通权限就能启动，检查硬件、电源、存储、网络与安全状态，不改动系统设置。
- **按需优化**：调整系统和显卡设置、开启固态硬盘 TRIM、创建系统还原点时，才申请管理员权限。
- **备份与还原**：自动保存你原来的设置，随时可以还原。
- **帧数对比**：进游戏后按 `F11` 记录 60 秒，给出优化前后的对比（需要管理员权限）。

### 下载与说明
- **下载哪个**：下载 `Untweak.exe` 直接运行即可。`SHA256SUMS.txt` 是文件指纹，另外两个文件是开源协议。
- **核对指纹**：在 PowerShell 或命令提示符里运行 `certutil -hashfile Untweak.exe SHA256`，结果和 `SHA256SUMS.txt` 里的一致就可以放心运行（不区分大小写）。
- **SmartScreen 提醒**：软件没有购买签名证书，第一次运行时 Windows 可能弹出提醒。核对指纹无误后，点「更多信息」→「仍要运行」。
- **AMD 显卡**：目前是实验性支持。多显卡选择和失败自动退回只用模拟驱动测过，欢迎到 [Issues](https://github.com/inferior0909/Untweak/issues) 反馈使用情况。
- **开源协议**：GPL-3.0-only。

---

## Untweak v0.1.0 (English)

An open-source gaming checkup and optimizer for Windows 10/11 (64-bit). It backs up before changing anything, restores at any time, and needs no installation.

### Highlights
- **Read-only checkup**: Starts with standard user rights and inspects hardware, power, storage, network, and security status without changing system settings.
- **On-demand tweaks**: Asks for admin permission only when changing system or GPU settings, enabling SSD TRIM, or creating a restore point.
- **Backup and restore**: Saves your original settings automatically so you can restore them at any time.
- **Frame rate comparison**: Press `F11` in a game to record 60 seconds and compare before and after (requires admin permission).

### Download & Notes
- **What to download**: Download `Untweak.exe` and run it. `SHA256SUMS.txt` holds the file hash; the other two files are licenses.
- **Verify the hash**: Run `certutil -hashfile Untweak.exe SHA256` in PowerShell or Command Prompt and compare the result with `SHA256SUMS.txt` (case-insensitive).
- **SmartScreen warning**: The app is not code-signed, so Windows may warn on first launch. After verifying the hash, click **More info** → **Run anyway**.
- **AMD GPUs**: Support is experimental. Multi-GPU selection and automatic rollback have only been tested with a simulated driver. Feedback via [Issues](https://github.com/inferior0909/Untweak/issues) is welcome.
- **License**: GPL-3.0-only.
