//! Host CPU, system RAM, and GPU hardware capability detection.
//!
//! Tunes memory budgets, descriptor limits, ReBAR (`GPU_UPLOAD`), sparse tile
//! sweeping, and thread pools to the host machine rather than assuming a single
//! 64 GiB + Radeon RX 9070 XT configuration. In particular, this detects
//! NVIDIA GeForce (including Blackwell RTX 5060 Ti 8/16 GiB), AMD Ryzen 7
//! 9700X (8C/16T), and 32 GiB system RAM hosts.

use std::sync::{OnceLock, RwLock};

pub(crate) const VENDOR_AMD: u32 = 0x1002;
pub(crate) const VENDOR_NVIDIA: u32 = 0x10DE;
#[allow(dead_code)]
pub(crate) const VENDOR_INTEL: u32 = 0x8086;

const GIB: u64 = 1024 * 1024 * 1024;
const MIB: u64 = 1024 * 1024;

/// Static host CPU and physical memory profile.
#[derive(Clone, Copy, Debug)]
pub struct HostProfile {
    pub total_phys_bytes: u64,
    pub logical_threads: usize,
}

impl HostProfile {
    pub fn current() -> Self {
        static PROFILE: OnceLock<HostProfile> = OnceLock::new();
        *PROFILE.get_or_init(|| Self {
            total_phys_bytes: query_total_phys_bytes(),
            logical_threads: std::thread::available_parallelism().map_or(8, |n| n.get()),
        })
    }

    /// True on 32 GiB (or smaller) hosts where 64 GiB commit assumptions fail.
    pub fn is_constrained_ram(self) -> bool {
        self.total_phys_bytes > 0 && self.total_phys_bytes <= 40 * GIB
    }

    /// Optimal worker count for parallel command recording and shader compilation.
    /// Leaves headroom for title threads and OS audio/scheduling on 8C/16T CPUs.
    pub fn parallel_workers(self) -> usize {
        if let Some(v) = std::env::var_os("VICTORY_WORKERS")
            .and_then(|s| s.to_str()?.parse::<usize>().ok())
        {
            return v.clamp(1, 32);
        }
        self.logical_threads.saturating_sub(2).clamp(4, 12)
    }
}

/// Runtime GPU adapter profile populated when `Host` initializes D3D12.
#[derive(Clone, Debug, Default)]
pub struct GpuProfile {
    pub vendor_id: u32,
    pub device_id: u32,
    pub dedicated_vram: u64,
    pub shared_system_memory: u64,
    pub wave_lane_min: u32,
    pub wave_lane_max: u32,
    pub resource_binding_tier: u32,
    pub gpu_upload_supported: bool,
    pub enhanced_barriers_supported: bool,
    pub adapter_name: String,
}

impl GpuProfile {
    pub fn is_nvidia(&self) -> bool {
        self.vendor_id == VENDOR_NVIDIA
    }

    pub fn is_amd(&self) -> bool {
        self.vendor_id == VENDOR_AMD
    }

    /// Approximate dedicated VRAM in MiB (falls back to 8 GiB if not yet recorded).
    pub fn vram_mib(&self) -> u64 {
        if self.dedicated_vram == 0 {
            8 * 1024
        } else {
            self.dedicated_vram / MIB
        }
    }
}

static GPU: RwLock<Option<GpuProfile>> = RwLock::new(None);

pub(crate) fn set_gpu_profile(profile: GpuProfile) {
    tracing::info!(
        adapter = %profile.adapter_name,
        vendor = format_args!("{:#06x}", profile.vendor_id),
        device = format_args!("{:#06x}", profile.device_id),
        vram_mib = profile.dedicated_vram / MIB,
        wave = ?(profile.wave_lane_min..=profile.wave_lane_max),
        binding_tier = profile.resource_binding_tier,
        rebar = profile.gpu_upload_supported,
        enhanced_barriers = profile.enhanced_barriers_supported,
        ram_gib = HostProfile::current().total_phys_bytes / GIB,
        threads = HostProfile::current().logical_threads,
        "hardware profile active"
    );
    if let Ok(mut slot) = GPU.write() {
        *slot = Some(profile);
    }
}

pub fn gpu_profile() -> Option<GpuProfile> {
    GPU.read().ok().and_then(|g| g.clone())
}

pub fn is_nvidia() -> bool {
    gpu_profile().is_some_and(|g| g.is_nvidia())
}

/// Enable ReBAR (`D3D12_HEAP_TYPE_GPU_UPLOAD`) automatically on NVIDIA cards
/// with >= 12 GiB VRAM (e.g. 16 GiB RTX 5060 Ti) when supported; 8 GiB cards
/// keep upload heaps in system RAM so VRAM stays reserved for textures/targets.
pub(crate) fn should_enable_gpu_upload(vendor_id: u32, dedicated_vram: u64, supported: bool) -> bool {
    if !supported {
        return false;
    }
    match std::env::var_os("VICTORY_GPU_UPLOAD").and_then(|v| v.into_string().ok()) {
        Some(v) if v == "0" || v.eq_ignore_ascii_case("off") => false,
        Some(v) if v == "1" || v.eq_ignore_ascii_case("on") => true,
        _ => vendor_id == VENDOR_NVIDIA && dedicated_vram >= 12 * GIB,
    }
}

/// Enable asynchronous CPU/GPU frame submission overlap only when explicitly
/// requested (`VICTORY_ASYNC_SUBMIT=1`) and not disabled (`VICTORY_SYNC_GPU=1`).
/// Synchronous submission guarantees CPU title-memory writes never race live GPU reads.
pub(crate) fn should_enable_async_submit() -> bool {
    if std::env::var_os("VICTORY_SYNC_GPU").is_some_and(|v| v == "1") {
        return false;
    }
    std::env::var_os("VICTORY_ASYNC_SUBMIT").is_some_and(|v| v == "1" || v.eq_ignore_ascii_case("on"))
}

/// Default sparse tile sweep interval (frames) so 32 GiB RAM hosts do not
/// accumulate multiple gigabytes of retired unmapped backing tiles.
pub(crate) fn default_sweep_tiles_interval() -> u32 {
    if HostProfile::current().is_constrained_ram()
        || gpu_profile().is_some_and(|g| g.dedicated_vram > 0 && g.dedicated_vram <= 10 * GIB)
    {
        2
    } else {
        0
    }
}

/// Dynamic physical memory snapshot `(total_phys, avail_phys, total_pagefile, avail_pagefile)`.
#[cfg(windows)]
pub(crate) fn memory_status() -> (u64, u64, u64, u64) {
    use windows_sys::Win32::System::SystemInformation::{GlobalMemoryStatusEx, MEMORYSTATUSEX};

    let mut status = MEMORYSTATUSEX {
        dwLength: size_of::<MEMORYSTATUSEX>() as u32,
        ..Default::default()
    };
    // SAFETY: `dwLength` matches `MEMORYSTATUSEX` and `status` is valid writable memory.
    if unsafe { GlobalMemoryStatusEx(&mut status) } != 0 {
        (
            status.ullTotalPhys,
            status.ullAvailPhys,
            status.ullTotalPageFile,
            status.ullAvailPageFile,
        )
    } else {
        (0, 0, 0, 0)
    }
}

#[cfg(not(windows))]
pub(crate) fn memory_status() -> (u64, u64, u64, u64) {
    (0, 0, 0, 0)
}

#[cfg(windows)]
fn query_total_phys_bytes() -> u64 {
    memory_status().0
}

#[cfg(not(windows))]
fn query_total_phys_bytes() -> u64 {
    0
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn constrained_ram_classifies_32gb_and_64gb_properly() {
        let p32 = HostProfile {
            total_phys_bytes: 32 * GIB,
            logical_threads: 16,
        };
        let p64 = HostProfile {
            total_phys_bytes: 64 * GIB,
            logical_threads: 16,
        };
        assert!(p32.is_constrained_ram());
        assert!(!p64.is_constrained_ram());
        assert_eq!(p32.parallel_workers(), 12);
    }

    #[test]
    fn gpu_upload_auto_policy_enables_for_rtx_5060_ti() {
        assert!(!should_enable_gpu_upload(VENDOR_NVIDIA, 8 * GIB, true));
        assert!(should_enable_gpu_upload(VENDOR_NVIDIA, 16 * GIB, true));
        assert!(!should_enable_gpu_upload(VENDOR_NVIDIA, 16 * GIB, false));
        assert!(!should_enable_gpu_upload(VENDOR_AMD, 16 * GIB, true));
    }
}
