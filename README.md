# Project Beaches

A Windows native Direct3D 12 compatibility layer and standalone launcher (`ProjectBeaches.exe`) for running an Xbox Series title (`v1.0.2.1`) from user-supplied game files, engineered around **measurement-driven performance, clean visuals, and unified VRAM/DRAM residency**.

> **This repository contains no game files, code, or assets.** You need your own legally obtained copy of the title (`game_scarlett_master.exe`). Not affiliated with or endorsed by the title's developer/publisher or NVIDIA. See [docs/asset-policy.md](docs/asset-policy.md).

---

## Ideology & Engineering Process

Project Beaches is built on one rule: **profile real frame-time logs, chase the exact root cause in Rust/D3D12, and verify every change against tests and live gameplay telemetry.**

Instead of guessing with blind tweaks, every optimization in this repository came from instrumenting and reading the live submission pipeline (`victory_gpu::host`, `card_steps`, `land`, `shadow`, `residency`, `streamline`):

1. **Unblock the GPU queue** — Eliminate synchronous GPU drains, flight-wait stalls, and lock contention on the submitting and relay threads.
2. **Respect memory budgets on unified & discrete GPUs** — Track DXGI VRAM budgets and system DRAM tiers together so textures stream reliably without spilling into shared memory or stalling on `MakeResident`.
3. **Fix rendering bugs at the source** — Repair upscaler mode selection, probe lighting feedback loops, and shader/reflection artifacts directly in the translation and compute layers.
4. **Expose everything cleanly** — Give the player a single-executable launcher (`ProjectBeaches.exe`) and a live **F1** overlay with clear, segregated controls.

---

## Progress So Far

| Area | Current Status |
| --- | --- |
| **Startup & Loading** | **Instant game launch and world loading** with Streamline/DLSS initialized cleanly |
| **Visuals & Asset Streaming** | **No black-world upscaler failures, no asset/nearby-texture loading stalls, no light explosions, and purple probe glare filtered** |
| **Performance** | **15–20 base FPS** at **1080p → 1440p DLSS Quality** (**40–50+ FPS displayed** with Blackwell 3X Multi Frame Generation on RTX 50-series) |

### Key Milestones Implemented

- **Fixed DLSS Black-World Upscaling (`0xbad00005`)**: Added `Bounds` and `pick_mode_ranged()` in `streamline/plan.rs` to query `slDLSSGetOptimalSettings` min/max bounds per mode and exclude `DLAA` when render resolution differs from output (`1920x1080 -> 2560x1440`), fixing 90/90 NGX evaluation failures.
- **Background List & COM Object Reclamation**: Offloaded `land()` command-list recycling (`victory-land-recycle`) and `bury()` retired D3D12 COM drops (`victory-bury-drop`, previously ~75 ms/frame on the relay thread) to dedicated background threads, and expanded the idle command-list pool (`IDLE_MOST = 1024`).
- **Async Submission & Dependency Planning**:
  - Unlocked `behind.rs` `unfold_parts` outside the queue mutex.
  - Raised `card_steps` dependent-step limit (`VICTORY_CARD_STEPS_MOST=65536`), enabled `VICTORY_PLACED_ORDER=1` and `VICTORY_PLACED_READS=1`, and removed 15,000+ per-frame `Box<dyn Iterator>` allocations in `card_steps::plan()`.
  - Set `VICTORY_SUBMIT_FRAMES=2`, `VICTORY_LATE_WAIT_LISTS=1536`, and `VICTORY_CARD_BUFFERS_MIN_KB=256`.
- **Write-Watch & Refresh Filtering**: Raised `VICTORY_NOTHING_FEW=65536`, added lock-free `has_pending` / `has_ranged` atomic guards in `shadow.rs`, and added an early-out before locking `watch::journal()` in `watch::nothing_new()`.
- **Clean Lighting & Reflections**:
  - Disabled SSR by default (`VICTORY_SSR=0`, toggleable in Launcher & F1 overlay).
  - Enabled single-bounce ambient estimation (`VICTORY_AMBIENT_ONCE=1`) to prevent scene-transition light explosions.
  - Tightened magenta/violet probe garbage filtering in `ambient.rs` (`found` + `was`) to eliminate purple glare on objects and vegetation.
- **VRAM/DRAM Residency & HUD**:
  - Split non-blocking `sweep_residency()` (every 500 ms) from full GPU-drain sweeps (every 10 s), tuned `70%` texture room headroom (`10 / 9 / 8 / 7 GiB` tier caps) and `1536 MiB` card buffers so nearby textures upload without room starvation.
  - Added **F9** (alongside **F3**) to toggle the stats HUD and fixed HUD scaling (`height / 1080`) for 1080p/1440p/4K displays.

---

## Controls & Launcher

- **`ProjectBeaches.exe`** — Standalone WPF launcher with **Display & DLSS**, **Lighting & SSR**, **Memory & VRAM Pool**, **Pipeline & Sync**, and **Diagnostics** tabs.
- **In-Game `F1`** — Opens the Project Beaches overlay (segregated into 4 tabs: *Display & DLSS*, *Lighting & SSR*, *Memory & VRAM Pool*, *Pipeline & Sync*).
- **In-Game `F9` / `F3`** — Shows or hides the resolution-scaled on-screen stats HUD.

Settings, caches, saves, and logs are stored under `%LOCALAPPDATA%\victory` (nothing is written into your game dump folder).

---

## Building from Source

Requirements: Windows 10/11 (x64), AVX2 CPU, 32 GB+ RAM recommended, SSD, NVIDIA GeForce RTX GPU (RTX 40+ for 2x Frame Gen, RTX 50-series Blackwell for 3x+ Multi Frame Gen), [Rust](https://rustup.rs), and Visual Studio Build Tools (C++ & .NET Framework 4.x).

```powershell
git clone https://github.com/COLDATNIGHT-79/Project-Beaches
cd Project-Beaches
.\Get-NVIDIA-DLSS.cmd
cargo test -p victory-gpu --offline
cargo test -p victory --offline
cargo build --release --locked -p victory --bin victory
.\launcher\Build-Launcher.ps1
```

This builds `target\release\victory.exe` and packages the standalone `release\ProjectBeaches.exe`.

---

## Credits & License

Built on top of the open-source VIctory ecosystem:
- **[VIctory](https://github.com/Marvisak/VIctory)** by Marvisak and contributors
- **[foxhound](https://github.com/readmet3xt-lab/foxhound)** by readmet3xt-lab
- **[Belobug/VIctory-Belobug-AMD](https://github.com/Belobug/VIctory-Belobug-AMD)**, **[fxceless/victory-fork](https://github.com/fxceless/victory-fork)**, **[avatarmanz/VIctory-7900XTX](https://github.com/avatarmanz/VIctory-7900XTX)**, **[codec-d/cool_fox](https://github.com/codec-d/cool_fox)**, and **[DexNom/VIctory](https://github.com/DexNom/VIctory)**
- NVIDIA Streamline / DLSS SDK (downloaded separately via `Get-NVIDIA-DLSS.cmd` under NVIDIA's license)

Licensed under **GPL-3.0-or-later**. See [LICENSE](LICENSE) and [docs/asset-policy.md](docs/asset-policy.md).
