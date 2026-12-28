<div align="center">

<img src="Assets/Icon/icon.png" alt="Untweak" width="96">

# Untweak

**Open-source Windows 10/11 gaming checkup and optimizer with backup and restore**

![Platform](https://img.shields.io/badge/Windows-10%20%7C%2011%20x64-0078D4?logo=windows&logoColor=white)
![Runtime](https://img.shields.io/badge/.NET%20Framework-4.8-512BD4?logo=dotnet&logoColor=white)
![License](https://img.shields.io/badge/License-GPL--3.0--only-2F5A91)
![Language](https://img.shields.io/badge/Language-%E4%B8%AD%E6%96%87%20%7C%20English-4C5561)

[简体中文](README.md) · **English** · [Rationale & Evidence (ZH)](docs/DESIGN_AND_EVIDENCE.md)

</div>

---

## Why Untweak?

There is no shortage of "PC tuning guides" and "latest Windows optimization scripts" online. They often drop piles of unverified batch commands, Group Policies, and registry edits into your system—and casually tell you to turn off security features or manually tweak the pagefile along the way. When something breaks later, there is no clean way back to how your PC used to be.

Untweak takes the opposite approach:

- **Read-only checks first, no surprise changes**: Starts with standard user rights, reads your hardware, power, storage, network, and security status, and saves a local copy of your initial settings without changing a single system setting. It requests admin permission as needed to apply or restore system-wide or GPU settings, create restore points, enable SSD TRIM, or capture frame data.
- **Back up before changing settings**: Untweak saves the settings it can read on first launch. **Restore** undoes a single setting. **Restore All** returns recorded settings to their earliest saved values, including settings later changed in other apps. You can also create a Windows System Restore Point in one click.
- **Backed by sources, not guesswork**: Every recommendation explains its rationale, and most reference official Microsoft docs, hardware reviews, or GPU driver documentation (see [Rationale & Evidence (ZH)](docs/DESIGN_AND_EVIDENCE.md)), while never crossing safety red lines.
- **Built-in before/after measurements**: Bundles Intel's open-source [PresentMon v2.6.1](https://github.com/GameTechDev/PresentMon) for a controlled `Before → Apply → After` comparison, so you can see real numbers for average FPS, 1% Low, frame times, and latency.
- **Single portable file, zero extra dependencies**: Written in 64-bit C# + WPF targeting Windows' built-in `.NET Framework 4.8`. No third-party UI libraries, no kernel drivers, and no temporary scripts—just one `.exe`.

---

## Screenshots

| System Check (Light · ZH) | Windows Settings (Light · ZH) |
| :---: | :---: |
| ![System Check](docs/screenshots/checkup.png) | ![Windows Settings](docs/screenshots/windows_tweaks.png) |
| **GPU Settings (Dark · ZH · NVIDIA)** | **Verification (Light · ZH)** |
| ![GPU Settings](docs/screenshots/gpu_nvidia.png) | ![Verification](docs/screenshots/verify.png) |

> You can switch between **Light / Dark themes** and **English / 简体中文** from the bottom-left corner at any time. On first launch, Untweak follows your Windows settings automatically. Click the **About (`ⓘ`)** button in the top-right corner to view the version and license & third-party notices.

---

## What It Does

### 1. System Check (16 Read-Only Checks)
Runs with standard user rights and inspects 16 items relevant to gaming. Anything worth looking at appears at the top; selecting one shows details on the right with a `?` button for step-by-step instructions. Your GPU, CPU, memory, monitor, system drive, and network details sit in the cards below. You can also create a Windows Restore Point, open System Protection, open the backup folder, and more right from the home page.

<details>
<summary>Show all 16 checks</summary>

- Device form factor (Desktop vs. Laptop)
- Windows install state (Fresh install vs. daily-driver system)
- Main display refresh rate vs. highest supported rate. With multiple displays, the card shows your main display and expands to show each display's model, resolution, and refresh rate; you are only warned if the main display isn't running at its highest refresh rate.
- Variable Refresh Rate (VRR / G-SYNC / FreeSync)
- Resizable BAR / SAM status
- Hardware-Accelerated GPU Scheduling (HAGS)
- Memory capacity, module count, and clock speed. Module count alone cannot confirm dual-channel operation.
- Active power plan & CPU architecture detection (prompts Intel hybrid P+E CPUs on Windows 10 to upgrade to Windows 11, and enables automatic protections for AMD dual-CCD X3D CPUs on the Windows page)
- CPU model
- Graphics card & integrated graphics model (also checks in the background whether the official driver interface is available). When your PC has a dedicated graphics card, the home page shows it and expands to show your integrated graphics model (if present) and Resizable BAR status; if you only have integrated graphics, that model is shown directly.
- Mouse acceleration (Enhance Pointer Precision)
- SSD TRIM status
- System drive free space
- Pagefile status (detects disabled virtual memory)
- Network type (Ethernet / Wi-Fi) & link speed
- Anti-cheat security status (Secure Boot & Memory Integrity / HVCI)

On a desktop with a dedicated graphics card, the home page also warns you—even with a single display—if your main display is plugged into the motherboard instead of the graphics card, since routing output through integrated graphics can hurt frame rates and keep Variable Refresh Rate from working.

</details>

### 2. Windows Settings (16 Items)
Untweak sticks to native Windows APIs and per-user settings wherever possible instead of Group Policies or risky system overrides; options that do not apply to your Windows build or CPU are automatically locked.

<details>
<summary>Show all 16 items</summary>

- **General & Power**: Power Plan & Mode, Game Mode, Record in the Background (GameDVR)
- **Input**: Enhance Pointer Precision (Mouse Accel), Mouse Pointer Speed, Sticky / Filter / Toggle Keys popups
- **Graphics & Audio**: Communications Audio Ducking, Optimizations for Windowed Games, Hardware-Accelerated GPU Scheduling (HAGS)
- **System**: Windows Update Delivery Optimization, Animation & Transparency Effects, System Suggestions & Tips
- **Advanced**: Windows Search Indexing (`WSearch`), Group Service Hosts (`SvcHost`), Background Power Throttling (`EcoQoS`), Game Bar Shortcut

</details>

### 3. GPU Settings (Direct Official Driver APIs)
Detects your graphics card and integrated graphics, reading and writing settings through the vendor's official public API for NVIDIA and AMD (including AMD integrated graphics) so you don't have to dig through multiple menus. For Intel (both integrated graphics and Arc graphics cards), Untweak only shows the model and can't change settings; instead, it gives you a button to open Intel's own graphics software, or Intel's website if it isn't installed. If no supported graphics driver is detected, the page shows a notice instead of editable settings.

- **NVIDIA (`nvapi64.dll` · up to 14 items)**: Includes an **Open / Get NVIDIA App** shortcut and brief guide at the top. Changing G-SYNC automatically updates the recommended values for Vertical Sync and Max Frame Rate. Settings that NVIDIA does not expose for third-party changes (Scaling Mode, Scaling Device, and Low Latency Mode on some newer drivers) are locked with instructions on where to change them.
- **AMD (`amdadlx64.dll` · 10 items · Experimental)**: With an AMD discrete GPU present, only that card is changed and integrated graphics are left alone; with AMD integrated graphics only, supported settings work the same way (FreeSync and Scaling Mode are set per display, whichever GPU it uses). If a setting fails to apply, it is automatically rolled back to its previous value; if that fails too, you are asked to restore from backup. Changing FreeSync automatically updates the recommended values for Wait for Vertical Refresh and Frame Rate Target Control (FRTC). If the AMD driver interface is missing or fails to respond, the page prompts you to install or update AMD Software (with an error detail when available); see the FAQ below for when individual settings are locked.
  > **Note**: The developer does not currently have a physical AMD discrete GPU for testing, so AMD support is marked **experimental**. Feedback and Issue reports from AMD users are welcome.
- **Multiple displays**: Works with any number of displays. A frame cap applies to the whole graphics card and takes a single value, so with G-SYNC or FreeSync on, Untweak recommends your main display's highest refresh rate minus 3 (or that of the G-SYNC secondary display if only a secondary display supports G-SYNC); otherwise it recommends Off. It also lists presets for your other displays (up to 4 total). On AMD, FreeSync and Scaling Mode are set per display: Untweak shows when they differ, changes all displays at once, and restores each one to its own original value. If only a secondary display supports G-SYNC, the home page suggests making it your main display.

<details>
<summary>Show full NVIDIA & AMD setting lists</summary>

- **NVIDIA**: Low Latency Mode · Power Management Mode · Shader Cache Size · G-SYNC · Vertical Sync · Max Frame Rate · Preferred Refresh Rate · Scaling Mode · Scaling Device · Anisotropic Filtering · Texture Filtering - Quality · Antialiasing - FXAA · Threaded Optimization · Vulkan/OpenGL Present Method
- **AMD (Experimental)**: Radeon Anti-Lag · Disable Side-Effect Features · FreeSync · Wait for Vertical Refresh · Frame Rate Target Control (FRTC) · Radeon Enhanced Sync · Scaling Mode · Anisotropic Filtering · Morphological Anti-Aliasing (MLAA) · Tessellation Mode

</details>

### 4. Verification (Built-in PresentMon v2.6.1)
Bundles Intel's open-source [PresentMon v2.6.1](https://github.com/GameTechDev/PresentMon) (MIT license). After elevation, it extracts to the admin-protected `%ProgramData%\Untweak\bin` folder and checks its SHA-256 hash before running.

Three simple steps: **① Before → ② Apply Changes → ③ After**. Click **Start Test**, then press `F11` inside your game to record 60 seconds (a chime plays when it finishes), and compare **Average FPS, 1% Low, P99 frame time, Display latency, GPU frame time, and CPU frame time**. If you use multiple displays, run both the Before and After tests on the same display for accurate results—Untweak will remind you.

Keep the game running during the test. If the capture is interrupted, covers less than 59 seconds, or has too few valid frames (fewer than about 100), Untweak doesn't save the result. Please test again.

---

## Safety Red Lines

| Untweak Will Never Touch | Why |
| :--- | :--- |
| Secure Boot | Required by modern anti-cheat and platform boot security |
| Memory Integrity (VBS / HVCI) | Core Windows protection often required by anti-cheat |
| Windows Defender Antivirus | Security shouldn't be traded for questionable FPS gains |
| Core Windows Update | Doesn't pause or block updates; only lets you turn off sharing update files with other PCs |
| Microsoft Store & installed apps | Doesn't strip Windows or uninstall your apps |
| Globally disabling Fullscreen Optimizations | Microsoft telemetry shows FSO performs as well as or better than exclusive fullscreen |
| Disabling the Pagefile | Turning it off can cause games and apps to crash |
| Disabling `SysMain` | Little to no gaming benefit and can slow down everyday app launches |
| Unverified registry tweaks | Skips unverified "responsiveness / feel" tweaks |
| Third-party kernel drivers or temp scripts | No kernel drivers and no dropped `.bat`/`.ps1` scripts |

---

## Backup & Restore

1. **System Restore Point**: Create a restore point directly from the home page using Windows' built-in feature.
2. **Restore All** uses the Windows and graphics settings saved at first launch in `%LocalAppData%\Untweak\backup_snapshot.json`. Upgrades preserve values in existing backups, and new fields (such as the battery power mode) or temporarily unavailable settings are added when they can first be read. Restoring keeps this initial snapshot.
3. **Restore** returns one setting to its value before the first change in the current round. For example, restoring Optimizations for Windowed Games preserves later changes to Variable Refresh Rate. The next edit after a restore starts a new undo record.

If Untweak cannot back up a registry value in full, it skips that setting and reports the reason; if required original values for a setting are missing, Untweak preserves the file and stops changes and restores that depend on it.

| Original State | Restore Behavior |
| :--- | :--- |
| Did not exist / driver default | Deletes the added override |
| Predefined OS or driver value | Restores the predefined default |
| Your own custom value | Writes back the exact original value |

---

## Download, Verify & Build

### Download
Grab the latest `.exe` file from this repository's [**Releases** page](https://github.com/inferior0909/Untweak/releases). It is a single `.exe` file with no installation required.

After downloading the checksum file (`SHA256SUMS.txt`), you can verify the file hash in PowerShell:

```powershell
Get-FileHash .\Untweak.exe -Algorithm SHA256
```

If the output matches the checksum file (ignoring letter case), you are good to go.

### Build from Source

Requires Windows 10/11 and a `.NET SDK` (such as .NET 8 SDK). Targets the inbox `.NET Framework 4.8` (x64) runtime.

```powershell
dotnet build Untweak.csproj -c Release
```

The output file is at `bin\Release\net48\Untweak.exe`.

Run the read-only self-check (makes zero system changes):

```powershell
.\bin\Release\net48\Untweak.exe --self-check
```

---

## FAQ

<details>
<summary><b>Why does Windows SmartScreen warn when I open Untweak.exe for the first time?</b></summary>

Untweak does not currently have a code-signing certificate, so Windows will show a warning on the first launch of an unsigned `.exe`. You can verify the file hash first, or build it yourself from source.

</details>

<details>
<summary><b>Can Untweak trigger anti-cheat bans?</b></summary>

None of Untweak's changes inject into game processes. Untweak itself does not load kernel drivers, modify game files, or disable Secure Boot or Memory Integrity. Verification uses Intel's open-source PresentMon. If a game blocks the `F11` hotkey, try another game with a built-in benchmark.

</details>

<details>
<summary><b>Why are some settings marked "Locked"?</b></summary>

Options are locked with an explanation when changing them wouldn't work or wouldn't be safe:
1. Your Windows build doesn't support it (e.g., Optimizations for Windowed Games below Win11 22H2, Hardware-Accelerated GPU Scheduling below Win10 2004), or a stripped-down system lacks the component (e.g., no Windows Search service).
2. Hardware protection applies (e.g., keeping Game Mode On for AMD dual-CCD X3D CPUs).
3. Microsoft or hardware vendors don't expose a public API (e.g., disabling `Win+G` alone, Scaling Mode & Scaling Device, or Low Latency Mode on some newer NVIDIA drivers).
4. Your AMD graphics hardware or driver doesn't support a setting, Untweak couldn't read it this time (update AMD Software, restart, and try again), or no connected display supports FreeSync (locking FreeSync).

</details>

<details>
<summary><b>How do I undo everything and remove Untweak?</b></summary>

1. Open Untweak and click **Restore All** on either the **Windows** or **GPU** page (this does not undo **Enable TRIM** from the home page, which is enabled by default in Windows).
2. Restart your PC if you previously changed any item tagged **Restart**.
3. Delete `Untweak.exe` and `%LocalAppData%\Untweak` (and optionally `%ProgramData%\Untweak` as admin if you used Verification).

</details>

---

## References & Licenses

- **Rationale & Evidence (Chinese)**: Why each setting is recommended, key trade-offs, and official sources & reviews are in [docs/DESIGN_AND_EVIDENCE.md](docs/DESIGN_AND_EVIDENCE.md).
- **Project License**: [GNU General Public License v3.0 only (`GPL-3.0-only`)](LICENSE).
- **Third-Party Component**: Bundles Intel [PresentMon v2.6.1](https://github.com/GameTechDev/PresentMon) under the MIT License — full text in [Assets/PresentMon-LICENSE.txt](Assets/PresentMon-LICENSE.txt).
