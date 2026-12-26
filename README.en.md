<div align="center">

# Untweak

**Open-source, transparent, 100% reversible, evidence-based Windows 10/11 gaming checkup & optimizer**

![Platform](https://img.shields.io/badge/Windows-10%20%7C%2011%20x64-0078D4?logo=windows&logoColor=white)
![Runtime](https://img.shields.io/badge/.NET%20Framework-4.8-512BD4?logo=dotnet&logoColor=white)
![License](https://img.shields.io/badge/License-GPL--3.0--only-2F5A91)
![Language](https://img.shields.io/badge/Language-%E4%B8%AD%E6%96%87%20%7C%20English-4C5561)

[简体中文](README.md) · **English** · [Rationale & Evidence (ZH)](docs/DESIGN_AND_EVIDENCE.md)

</div>

---

## Why Untweak?

Many "one-click gaming optimizers" run opaque batch scripts that disable security features, wipe the pagefile, or break Windows services with no clean way back. Untweak takes the opposite approach:

| Principle | How Untweak Works |
| :--- | :--- |
| **Read-only first** | Launches unprivileged and makes zero changes while inspecting 16 hardware, display, power, storage, network, and security items. Admin rights are requested only when you click Apply. |
| **100% reversible** | Saves the first-seen original state before touching any setting (never overwrites your baseline). Supports per-item restore, Restore All, and one-click Windows System Restore Points. |
| **Evidence-based** | Every recommendation links back to official Microsoft docs, driver specs, or hardware benchmarks (see [DESIGN_AND_EVIDENCE.md](docs/DESIGN_AND_EVIDENCE.md)). Never crosses safety red lines. |
| **Built-in verification** | Bundles Intel's open-source [PresentMon v2.6.1](https://github.com/GameTechDev/PresentMon) for a guided `Before → Apply → After` comparison of FPS, 1% Low, and latency. |
| **Single portable EXE** | Pure x64 C# + WPF targeting the inbox `.NET Framework 4.8` runtime. No third-party UI libraries, no kernel drivers, and no temporary `.bat`/`.ps1` scripts. |

---

## Screenshots

| System Check (Light · ZH) | Windows Tweaks (Light · ZH) |
| :---: | :---: |
| ![System Check](docs/screenshots/checkup.png) | ![Windows Tweaks](docs/screenshots/windows_tweaks.png) |
| **GPU Settings (Dark · ZH · NVIDIA)** | **Verification (Light · ZH)** |
| ![GPU Settings](docs/screenshots/gpu_nvidia.png) | ![Verification](docs/screenshots/verify.png) |

> Both **Light / Dark themes** and **English / 简体中文** can be toggled anytime from the sidebar footer. On first launch, Untweak automatically follows your Windows theme and language.

---

## Key Features

### 1. System Check (16 Read-Only Checks)
Completes unprivileged on startup. Actionable findings appear as top priority tiles with step-by-step `?` guidance; core hardware is displayed as a visual grid with shortcuts to create a Windows Restore Point, open System Protection, open the backup folder, and enable SSD TRIM.

<details>
<summary>Show all 16 checks</summary>

- Device form factor (Desktop vs. Laptop)
- Windows install state (Fresh install vs. daily-driver system)
- Primary monitor refresh rate vs. highest supported rate
- Variable Refresh Rate (VRR / G-SYNC / FreeSync)
- Resizable BAR / SAM status (via native 64-bit `cfgmgr32`, no kernel driver)
- Hardware-Accelerated GPU Scheduling (HAGS)
- Memory capacity, channel count (single / dual), and clock speed
- Active power plan & CPU architecture checks (AMD dual-CCD X3D / Intel hybrid P+E)
- CPU model
- Discrete GPU model & official driver API status
- Mouse acceleration (Enhance Pointer Precision)
- SSD TRIM status (checks NTFS only)
- System drive free space
- Pagefile status (detects disabled virtual memory)
- Network connection type (Ethernet / Wi-Fi) & negotiated link speed (flags 100 Mbps wired links)
- Anti-cheat security status (Secure Boot & Memory Integrity / HVCI, read-only)

</details>

### 2. Windows Optimizations (16 Items)
Every toggle follows the same convention ("On" means the Windows feature is enabled). Prefers native Windows APIs and per-user settings, automatically locks unsupported or unsafe items based on OS build and CPU topology, and includes Use Recommended, Discard, per-item Restore, and Restore All.

<details>
<summary>Show all 16 items</summary>

- **General & Power**: Power Plan & Mode (Balanced + Best Performance; hides High / Ultimate on AMD dual-CCD X3D), Game Mode (locked On when active on X3D), Record in the Background (GameDVR — disables only the replay buffer on X3D)
- **Input**: Enhance Pointer Precision (Mouse Accel), classic 11-notch Mouse Pointer Speed slider, Sticky / Filter / Toggle Keys popups
- **Graphics & Audio**: Communications Audio Ducking, Optimizations for Windowed Games (locked below Win11 22H2), Hardware-Accelerated GPU Scheduling (locked below Win10 2004)
- **System**: Windows Update Delivery Optimization (WMI + `HKU\S-1-5-20`, turns off P2P uploads only), Animation & Transparency Effects, System Suggestions & Tips (tailored for Win10 vs. Win11)
- **Advanced**: Windows Search Indexing (`WSearch`), Group Service Hosts (`SvcHost`), Background Power Throttling (`EcoQoS`), Game Bar Shortcut (permanently locked with guidance, as Windows has no native `Win+G` toggle)

</details>

### 3. GPU Settings (Direct Official Driver APIs)
Detects your discrete GPU and reads/writes global driver settings through official public APIs. If no supported discrete GPU driver is found, Untweak displays a safe notice and disables write controls.

- **NVIDIA (`nvapi64.dll` · 14 items)**: Includes a quick **Open / Get NVIDIA App** header shortcut with guidance. Enabling or disabling G-SYNC dynamically updates recommended values for Vertical Sync and Max Frame Rate. Options blocked or not exposed by the driver (such as Low Latency Mode on newer drivers, Scaling Mode, and Scaling Device) are locked with clear instructions.
- **AMD (`amdadlx64.dll` · 10 items · Experimental)**: Covers Anti-Lag, disabling side-effect features, FreeSync (linked with Wait for Vertical Refresh and FRTC), Enhanced Sync, Scaling Mode, Anisotropic Filtering, Morphological Anti-Aliasing, and Tessellation Mode.
  > **Note**: AMD support is currently marked **experimental** due to lack of local AMD hardware for live testing. Real-world feedback and bug reports via Issues are welcome.

<details>
<summary>Show full NVIDIA & AMD setting lists</summary>

**NVIDIA (14 items)**
Low Latency Mode · Power Management Mode · Shader Cache Size · G-SYNC · Vertical Sync (incl. Fast Sync / Adaptive / Adaptive half refresh rate) · Max Frame Rate · Preferred Refresh Rate · Scaling Mode (locked guide) · Scaling Device (locked guide) · Anisotropic Filtering (incl. Off) · Texture Filtering - Quality · Antialiasing - FXAA · Threaded Optimization · Vulkan/OpenGL Present Method

**AMD (10 items, experimental)**
Radeon Anti-Lag · Disable Side-Effect Features · FreeSync · Wait for Vertical Refresh · Frame Rate Target Control (FRTC) · Radeon Enhanced Sync · Scaling Mode · Anisotropic Filtering · Morphological Anti-Aliasing (MLAA) · Tessellation Mode

</details>

### 4. Verification (Built-in PresentMon v2.6.1)
Bundles Intel's open-source [PresentMon v2.6.1](https://github.com/GameTechDev/PresentMon) (MIT license). After elevation, it extracts to the admin-protected `%ProgramData%\Untweak\bin` directory and verifies its SHA-256 hash before launch.

Follow the 3-step workflow — **① Before → ② Apply Changes → ③ After**: press `F11` in-game for a 60-second capture (with a completion sound) to compare **Average FPS, 1% Low, P99 frame time, Display latency, GPU frame time, and CPU frame time**.

---

## Safety Red Lines

| What Untweak Will Never Touch | Why |
| :--- | :--- |
| Secure Boot | Required by modern anti-cheat systems and platform security |
| Memory Integrity (VBS / HVCI) | Core Windows protection often required by anti-cheat |
| Windows Defender Antivirus | Never trade system security for placebo FPS gains |
| Core Windows Update functionality | Only allows disabling background P2P uploads |
| Microsoft Store & installed user apps | No destructive debloating or forced removals |
| Globally disabling Fullscreen Optimizations | Microsoft telemetry shows FSO matches or beats exclusive fullscreen |
| Disabling the Pagefile | Can cause crashes in modern games and applications |
| Disabling `SysMain` | No proven gaming benefit; can hurt everyday launch responsiveness |
| Unverified network / TCP registry tweaks | Avoids superstition-based networking parameters |
| Third-party kernel drivers or temp scripts | Zero kernel drivers, zero dropped `.bat`/`.ps1` scripts |

---

## Backup & Precise Restore

1. **System-level**: One-click Windows System Restore Point creation via native `SRSetRestorePointW`.
2. **Item-level snapshots**: Before modifying any setting for the first time, Untweak atomically saves its original state to `%LocalAppData%\Untweak\backup_snapshot.json` (**never overwrites the initial baseline**).
3. **3-state restore**:

| Original State | Restore Behavior |
| :--- | :--- |
| Did not exist / driver default | Deletes the override cleanly (never writes `0`) |
| Predefined OS or driver value | Restores the predefined default |
| Custom user value | Writes back the exact original value |

---

## Download, Verify & Build

### Download
Grab the latest standalone `Untweak.exe` and `SHA256SUMS.txt` from the **Releases** page. No installer and no sidecar `.config` file required.

Verify the file hash in PowerShell:

```powershell
Get-FileHash .\Untweak.exe -Algorithm SHA256
```

Match the output against `SHA256SUMS.txt` before running.

### Build from Source

Requirements: Windows 10/11 + `.NET SDK` (e.g., .NET 8 SDK). Targets the pre-installed `.NET Framework 4.8` (x64) runtime.

```powershell
dotnet build Untweak.csproj -c Release
```

Output: `bin\Release\net48\Untweak.exe`.

Run the read-only self-check (makes zero system modifications):

```powershell
.\bin\Release\net48\Untweak.exe --self-check
```

---

## FAQ

<details>
<summary><b>Why does Windows SmartScreen warn when I first run Untweak.exe?</b></summary>

As an open-source project without a paid commercial code-signing certificate, Windows SmartScreen may show a warning on newly downloaded binaries. You can verify the SHA-256 hash against `SHA256SUMS.txt` or build directly from source.

</details>

<details>
<summary><b>Is Untweak safe with game anti-cheat?</b></summary>

Untweak does not inject into game processes, load kernel drivers, alter game files, or disable Secure Boot / Memory Integrity. Verification uses Intel's open-source PresentMon (read-only ETW frame-time capture). If a game's anti-cheat blocks the `F11` hotkey, test with another game or built-in benchmark.

</details>

<details>
<summary><b>Why are some settings marked "Locked"?</b></summary>

Settings are intentionally locked with guidance when:
1. Your Windows build does not support the feature (e.g., Windowed Game Optimizations below Win11 22H2, HAGS below Win10 2004).
2. Hardware protection applies (e.g., keeping Game Mode On for AMD dual-CCD X3D CPUs).
3. Microsoft or NVIDIA does not expose the setting via public APIs (e.g., disabling `Win+G` alone, Scaling Mode & Scaling Device, or Low Latency Mode on newer NVIDIA drivers).

</details>

<details>
<summary><b>How do I completely undo all changes and uninstall Untweak?</b></summary>

1. Open **Windows** or **GPU** and click **Restore All**.
2. Restart your PC if you previously changed any item tagged **Restart**.
3. Delete `Untweak.exe` and `%LocalAppData%\Untweak` (and optionally `%ProgramData%\Untweak` as admin if you used Verification).

</details>

---

## Design Evidence & Licenses

- **Design & Evidence (Chinese)**: Rationale, key decisions, VM test records, and 31 official sources & benchmarks are documented in [docs/DESIGN_AND_EVIDENCE.md](docs/DESIGN_AND_EVIDENCE.md).
- **Project License**: [GNU General Public License v3.0 only (`GPL-3.0-only`)](LICENSE).
- **Third-Party Component**: Bundles Intel [PresentMon v2.6.1](https://github.com/GameTechDev/PresentMon) under the MIT License — full text in [Assets/PresentMon-LICENSE.txt](Assets/PresentMon-LICENSE.txt).
