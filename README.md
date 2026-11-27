# Project Beaches

**Project Beaches** is an NVIDIA Blackwell + Dual-Memory (`32 GB DDR5` / `16 GB GDDR7`) Xbox Series translation runtime fork ([COLDATNIGHT-79/Project-Beaches](https://github.com/COLDATNIGHT-79/Project-Beaches)) built on [DexNom/VIctory](https://github.com/DexNom/VIctory) with ambient lighting, reflection clamping, depth AO, and sky tracking from [Belobug/VIctory-Belobug-AMD](https://github.com/Belobug/VIctory-Belobug-AMD), targeting playable **1080p** with optional DLSS & Frame Generation.

*(Scroll to [Project Beaches Architecture & Results](#project-beaches-architecture--results-2026-11-26) for hardware specs, methodology, launcher usage, and results.)*

---

# DexNom Runtime (Base)

DexNom Runtime is a community fork of Marvisak's VIctory for Windows x64. It runs an Xbox Series executable from your own game installation and translates its GPU work for Direct3D 12. It builds on the Radeon runtime tested at `e061c69032b84ec6e2ec17340469cd689500dafd` and adds fixes for static sampler selection, wave64 lane masks and integer render targets. Game files, executables, saves and generated shader caches stay on your own computer.

## Run it on your PC

1. Use 64-bit Windows and a current Direct3D 12 driver. The game uses mesh shaders and Shader Model 6.6. The Radeon gameplay results and known issues are listed below.
2. Install Rust for Windows and Visual Studio Build Tools. In the Visual Studio installer, select **Desktop development with C++**, including the x64 MSVC toolset and a Windows 10 or 11 SDK. [Rust installer](https://rustup.rs/) · [Microsoft C++ Build Tools](https://visualstudio.microsoft.com/visual-cpp-build-tools/)
3. Download this repository using **Code → Download ZIP**, extract the ZIP to a writable folder, and double-click **Setup.cmd**. Select the Series X game executable inside your own extracted game installation. Keep its accompanying files together. Setup downloads the pinned build dependencies, verifies the BCPack format tables, and compiles the three Windows programs locally. [Download source ZIP](https://github.com/DexNom/VIctory/archive/refs/heads/main.zip)
4. Open **DexNom Runtime** from the Windows Start menu. Use a controller for the game's first-time setup. The launcher and your local data are in `%LOCALAPPDATA%\DexNom Runtime`. Saves are in `state`, shader caches in `cache`, and per-run diagnostics in `logs`. The file `logs\latest.txt` points to the latest game log.

To update, close the runtime, extract the new source ZIP, and run **Setup.cmd** again. It reuses the saved game path and the same save directory. To select a different installation, pass its executable path to Setup from PowerShell:

```powershell
.\Setup.cmd -GamePath "D:\My Games\Series X\game_scarlett_master.exe"
```

To warm the shader cache, open `victory-warm.exe` in the installed runtime directory. The log lists translated and refused shaders. Graphics pipelines also depend on draw state encountered during play. If you see a missing `VCRUNTIME140.dll` error, install Microsoft's x64 redistributable. [Microsoft Visual C++ Redistributable](https://learn.microsoft.com/en-us/cpp/windows/latest-supported-vc-redist)

For a manual build, run `.\Initialize-FormatTables.ps1`, then `cargo build --locked --release -p victory --features diagnostics --bins`. The release binaries are in `target\release`. Place all three together outside the checkout and pass the game executable path to `victory-play.exe`. Custom data and cache directories are documented in the configuration example. [Configuration example](victory.example.toml)

## Try experimental ray tracing on Radeon

After running **Setup.cmd**, open **DexNom Runtime (Experimental RT)** from the Windows Start menu. This starts the game with the acceleration-structure builder, ray traversal and lighting resolve enabled. The shortcut uses your existing saves. Open **DexNom Runtime** for the usual renderer.

To start the same RT configuration from PowerShell:

```powershell
& "$env:LOCALAPPDATA\DexNom Runtime\victory-play.exe" --rt
```

Chapter 1 City produced in-range ray and triangle intersections on an RX 7900 XTX. The game builds and traverses its acceleration structures through translated Direct3D 12 compute shaders. Frame times can still reach several seconds. Interior lighting, shadows and performance vary by scene. [Ray-tracing implementation](docs/fork-ray-tracing.md) · [City testing](BENCHMARK.md)

## Changes in this snapshot

- Pixel shaders that read neighboring pixels in a 2×2 group now preserve the values at triangle edges. On an RX 7900 XTX, this reduced incorrect edge pixels from 32 to zero in each of two adjoining-triangle tests. Cube-map sampling also selects the correct mip level for explicit gradients and honors the shader's minimum mip level.
- The ray-tracing memory directory can grow beyond 1,023 backing buffers. Each recorded draw or dispatch uses only the views available when it was recorded. Older command lists keep their original views.
- Streamed textures can upload when only their middle pages are resident. The runtime merges overlapping memory notifications and rescans tracked textures if the notification queue fills. Previously used depth-only pipelines now warm ahead of speculative material pipelines to reduce missing shadows during loading.
- Some dock objects still appear black in the City save. The same distant dock fixtures appeared dark with the ray-structure builder disabled. The effect of these changes on those objects and on gameplay FPS is still being tested.
- GPU readback identifies changed pages and combines adjacent copy ranges. This targets CPU/GPU synchronization and transfer overhead.
- Ray-structure builder dispatches now honor the game's thread counts and mask excess lanes in the final group. Read-only traversal no longer declares the entire guest memory directory writable when the shader sends its output to another buffer or texture.
- Texture handling searches for contiguous descriptor slots and admits already-resident textures under memory pressure. Earlier changes address publication order, placed-texture ownership and supported render-XOR layouts.
- Shaders can choose between two static samplers across a uniform branch. This recovered 40 shader variants from the tested archive. Another fix recovered one voxel visibility shader by recognizing a saved and restored wave64 lane mask. Mixed render targets retain their individual write masks when an integer target bypasses blending.
- The runtime preserves the game's vertex output interpolation and fixes output signature ordering. All 2,191 archive vertex shaders passed the Microsoft DXIL validator, including 18 water shaders. New textures and retries share the upload budget, and a previously refused buffer view is checked again when its backing allocation changes.
- The runtime resolves guest addresses from ray-tracing descriptors, preserves raw buffer offsets and prepares the memory each command list reads. Texture uploads can proceed while Windows remaps unrelated memory. In-game ray-traced lighting is still experimental.
- Five additional shadow compute shaders compile and create pipelines on the RX 7900 XTX. The translated ray-node regression also exercises three reflections through the guest-page directory. Changes confined to the standalone execution tests now preserve cached shader translations.
- Shader translation preserves the guest wave width for lane permutations and handles heap-indexed texture-size queries. Save handling flushes copied blobs before publication and can recover a complete checkpoint.

The source ZIP builds with the Windows setup script. The test report covers shader validation, a Radeon pipeline check, gameplay frame times and the remaining interior lighting issue. [Test and benchmark report](BENCHMARK.md)

### Testing CPU submission workers

For a local experiment, open PowerShell and run the following after setup. The process uses four CPU workers for eligible upload batches and can record independent transition command lists on the shared worker pool. The final GPU queue, fence signals and resource transitions retain the game's submission order. Compare the same save and camera after the initial streaming period. The default launcher uses the baseline settings.

```powershell
$env:VICTORY_FILL_WORKERS = '4'
$env:VICTORY_PARALLEL_PRELUDES = '1'
& "$env:LOCALAPPDATA\DexNom Runtime\victory-play.exe"
```

## Credits and licensing

- Marvisak and the VIctory contributors created the original runtime. [Marvisak/VIctory](https://github.com/Marvisak/VIctory)
- ZSlayerHQ and the contributors to the victory-world line provided the rendering baseline used here, including the Radeon work from triippywhale and asdaasdsaddf. [victory-world-runtime](https://github.com/ZSlayerHQ/victory-world-runtime) · [Integrated revision](https://github.com/ZSlayerHQ/victory-world-runtime/commit/99f8834aa16b98d7f3943b8de262a8d4857bda7b)
- The XCL contributors published an independent Xbox Series compatibility layer. Their work informed our investigation of shader translation, CPU/GPU memory synchronization and performance. [xcl-dev/xcl](https://github.com/xcl-dev/xcl)

The upstream README preserves the original credits and historical test results. [Upstream README](README.upstream.md)

VIctory source is licensed under GPL-3.0-or-later. The upstream project identifies the required BCPack format tables as separately supplied data outside that license. This source archive omits that file. The setup script verifies a local or upstream copy before use. [License](LICENSE) · [Upstream asset policy and table notice](docs/asset-policy.md)

---

## Project Beaches Architecture & Results (2026-11-26)

Project Beaches adapts the [DexNom/VIctory](https://github.com/DexNom/VIctory) rendering, shader, and write-tracking codebase for discrete PC hardware (**32 GB DDR5** + **16 GB GDDR7** on NVIDIA Blackwell).

### Test PC Specs

| Component | Spec |
|-----------|------|
| GPU | NVIDIA GeForce RTX 5060 Ti 16 GB (GDDR7, Blackwell, Wave32, ReBAR) |
| CPU | AMD Ryzen 7 9700X (8 cores / 16 threads) |
| System RAM | 32 GB DDR5 |
| OS | Windows 11 (x64) |
| Target | 1080p (`1920x1080`), locked 30 FPS (`VICTORY_FPS=30`) |

### Methodology

1. **Rendering & Shader Foundation (`DexNom/VIctory` + `ambient.rs`)**
   - Preserves `DexNom/VIctory` pixel quad 2×2 edge fixes, explicit cube-map gradient LOD, static sampler selection across uniform branches, Wave32/Wave64 translation, integer render-target blending, vertex output signature ordering, precise guest shader write tracking (`view_marks`, `writeback.rs`), ocean compute texture readbacks (`texback.rs`), and pre-warming via `victory-warm.exe` (bundled inside [`ProjectBeaches.exe`](launcher/Program.cs)).
   - Wires ambient indirect diffuse stand-in (`ambient.rs`, `VICTORY_AMBIENT=0.6`) with RT structure builder/resolve disabled by default (`VICTORY_ACTIVATE_RAYS=0`, `VICTORY_RT_RESOLVE=0`; pass `-EnableRays` to opt in).
2. **Dual-Memory Division (`DDR5 L0` vs `GDDR7 L1` + ReBAR) & DLSS Performance**
   - **Auto-detected hardware profile** (`hardware.rs`): Detects NVIDIA GPUs with `>= 12 GiB` VRAM and enables ReBAR (`D3D12_HEAP_TYPE_GPU_UPLOAD`) automatically while VRAM is below 78% budget (`Host::upload_buffer`), falling back to DDR5 `D3D12_HEAP_TYPE_UPLOAD`.
   - **`BlackwellPool` slab sub-allocator** (`pool.rs`): Sub-allocates `DefaultBuffers`, `GpuUploadBuffers` (ReBAR), `UploadBuffers`, `SharedL0Buffers` (`D3D12_MEMORY_POOL_L0` `WRITE_BACK`), and `NonRtDsTextures` across shared `ID3D12Heap` slabs.
   - **Card & VRAM residency tuning** (`shadow.rs`, `host.rs`): Uses `VICTORY_CARD_BUFFERS_MIN_MB=32`, `VICTORY_CARD_BUFFERS_MB=512`, `VICTORY_CARD_WINDOWS_MB=0`, `VICTORY_LATE_WAIT_LISTS=128`, `VICTORY_TEXTURE_ROOM_PERCENT=82`, and longer `vram_idle_ms`/`ram_idle_ms` timeouts (`30 s` / `45 s`) so only giant hot buffers reside on-card without saturating VRAM, starving ReBAR, or causing `"32 lists in the air"` stalls.
   - **PC Memory Budget (`xmem.rs`)**: `VICTORY_PC_MEMORY_GB=24` reports expanded PC working-set headroom (`24 GB` vs console `13.5 GiB`) to `XMemGetWorkingSetStatistics` so the title stops assuming it is over budget on a 32 GB PC.
   - **DLSS Super Resolution & Optional AI Frame Generation** (`dlss.rs`, `host.rs::present`): Probes NVIDIA NGX and runs a Blackwell Wave32 16-tap Catmull-Rom + CAS super-resolution compute pass (`VICTORY_DLSS=performance` default `960x540 -> 1920x1080`), plus opt-in `VICTORY_DLSS_FRAMEGEN=1` (`0` / **off by default**) optical-flow 2x frame interpolation.
3. **Standalone Graphical Launcher ([`ProjectBeaches.exe`](launcher/Program.cs)), Exclusive Per-Game Profiles & Profiler (`memprof.rs`)**
   - Build a standalone single-file release executable into `release\ProjectBeaches.exe` with `.\launcher\Build-Launcher.ps1` (after `cargo build --release --locked -p victory --features diagnostics --bins`), or grab the compiled `ProjectBeaches.exe` from GitHub Releases. `ProjectBeaches.exe` embeds `victory.exe` and `victory-warm.exe`, extracts them into `%LOCALAPPDATA%\victory\bin\`, tracks each game's executable name (renameable inline or in Settings), and isolates all graphics, DLSS, Frame Generation, memory, ambient/RT, worker, pipeline, cache, and log settings per game.
   - `VICTORY_INPLACE=0`, `VICTORY_BVH_BUILDER=0`, `VICTORY_ACTIVATE_RAYS=0`, `VICTORY_RT_RESOLVE=0` (with `device::check_feature_support` returning `E_NOTIMPL` on DXR queries), `VICTORY_FILL_WORKERS=6`, `VICTORY_PARALLEL_PRELUDES=1`, `VICTORY_WIDE_MERGE=1`, `VICTORY_WIDE_REFRESH=1`, `VICTORY_INDIRECT_WINDOW=1`, `VICTORY_BIND_CACHE=1`, `VICTORY_DECLARE_ONCE=1`, `VICTORY_CARD_REHASH_RUNS=1`, `VICTORY_JOIN_COPIES=1`, `VICTORY_TEXTURE_NO_WAIT=1`, `VICTORY_TEXTURE_STAGE_MB=512`, `VICTORY_EARLY_TEXTURES_MS=24`, `VICTORY_SWEEP_TILES=32` (on `lowest`), and default `12 s` pipeline wait budget (`make.rs`).
   - `memprof.rs` logs `[memprof]` per-frame draw/mesh/dispatch/indirect/copy/texture-upload counts alongside per-tier memory pools and writes `%LOCALAPPDATA%\victory\logs\mem-profile.csv` (`VICTORY_MEM_PROFILE=1`).

### Observed Results

| Stage | Visuals | Performance | Notes |
|-------|---------|-------------|-------|
| Initial baseline | Black screen / abstract red-blue mass | 0–1 FPS | Missing `DexNom/VIctory` shader/quad/blending fixes |
| `DexNom/VIctory` + initial Blackwell dual-memory | **On par with the game** | **2–7 FPS** | Open-world boat sequence reached 4–6 FPS (`VICTORY_INPLACE=1` crashed) |
| Restored `DexNom` + `VICTORY_INPLACE=0`, `memprof.rs` | Scene clear, minor artifacts | **5–6 FPS** (`176–222 ms/f`) | Identified `256 KiB` card-buffer flood (`466` copies = `2.3 GB`), `40.8 GB` texture eviction churn, `0%` ReBAR, and `500 ms` pipeline timeout |
| `1280x720` DLSS Quality + `16 MiB` card min + `30 s` residency | Textures stabilized (`7.4 GB` total vs `44.3 GB`), clean visuals | **5.6–6.0 FPS** (`167–177 ms/f`, `52–55%` GPU busy) | Diagnosed remaining stalls: `late_most=32` (`79.2 ms` `"32 lists in the air"`), `152` card copies (`58–74 ms` fetch + `0%` ReBAR), and `13.5 GiB` working-set cap |
| Standalone single-exe launcher (`release\ProjectBeaches.exe`) + Belobug ambient/reflection/AO/sky + `RwLock` views + thin LTO | Built & unit-tested | Released | Download or launch `release\ProjectBeaches.exe` |
