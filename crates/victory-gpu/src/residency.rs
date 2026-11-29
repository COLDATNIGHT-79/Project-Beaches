//! Unified VRAM + DRAM admission, budget tracking, and pressure control.
use std::sync::OnceLock;
use std::sync::atomic::{AtomicBool, AtomicU8, AtomicU64, Ordering};
use windows_sys::Win32::System::ProcessStatus::{K32GetProcessMemoryInfo, PROCESS_MEMORY_COUNTERS};
use windows_sys::Win32::System::SystemInformation::{GlobalMemoryStatusEx, MEMORYSTATUSEX};
use windows_sys::Win32::System::Threading::GetCurrentProcess;

const MIB: u64 = 1 << 20;
const GIB: u64 = 1 << 30;
const SHARED_BASELINE: u64 = 256 * MIB;

static PRESSURED: AtomicBool = AtomicBool::new(false);
static HEADROOM: AtomicU64 = AtomicU64::new(u64::MAX);
static VRAM_TIER: AtomicU8 = AtomicU8::new(0);
static DRAM_TIER: AtomicU8 = AtomicU8::new(0);
static SHARED_SPILL: AtomicU64 = AtomicU64::new(0);
static PROCESS_COMMIT: AtomicU64 = AtomicU64::new(0);
static PROCESS_WORKING_SET: AtomicU64 = AtomicU64::new(0);

#[derive(Clone, Copy, Debug, PartialEq, Eq, PartialOrd, Ord)]
#[repr(u8)]
pub(crate) enum Tier {
    Relaxed = 0,
    Moderate = 1,
    High = 2,
    Critical = 3,
}

impl Tier {
    fn from_u8(v: u8) -> Self {
        match v {
            0 => Self::Relaxed,
            1 => Self::Moderate,
            2 => Self::High,
            _ => Self::Critical,
        }
    }
}

pub(crate) fn unified_enabled() -> bool {
    static ON: OnceLock<bool> = OnceLock::new();
    *ON.get_or_init(|| std::env::var_os("VICTORY_UNIFIED_MEMORY").is_none_or(|v| v != "0"))
}

fn memory_status() -> Option<MEMORYSTATUSEX> {
    // SAFETY: the API initializes the fields of a correctly sized structure.
    let mut status: MEMORYSTATUSEX = unsafe { std::mem::zeroed() };
    status.dwLength = std::mem::size_of::<MEMORYSTATUSEX>() as u32;
    (unsafe { GlobalMemoryStatusEx(&mut status) } != 0).then_some(status)
}

fn process_memory_counters() -> (u64, u64) {
    let mut c = PROCESS_MEMORY_COUNTERS {
        cb: std::mem::size_of::<PROCESS_MEMORY_COUNTERS>() as u32,
        ..Default::default()
    };
    // SAFETY: querying our own process with a sized counter struct.
    if unsafe { K32GetProcessMemoryInfo(GetCurrentProcess(), &raw mut c, c.cb) } != 0 {
        (c.WorkingSetSize as u64, c.PagefileUsage as u64)
    } else {
        (0, 0)
    }
}

// The texture sweep may run for seconds inside a single submitted frame.
static NEXT_COMMIT_SAMPLE: AtomicU64 = AtomicU64::new(0);
static AVAILABLE_COMMIT: AtomicU64 = AtomicU64::new(u64::MAX);
static RETRY_UPLOAD_AT: AtomicU64 = AtomicU64::new(0);

pub(crate) fn allocation_error(error: &windows::core::Error) {
    if error.code() == windows::Win32::Foundation::E_OUTOFMEMORY {
        RETRY_UPLOAD_AT.fetch_max(crate::host::coarse_ms().saturating_add(500), Ordering::Relaxed);
    }
}

thread_local! {
    static STAGING_DEFERRED: std::cell::Cell<bool> = const { std::cell::Cell::new(false) };
}

pub(crate) fn note_staging_deferred() {
    STAGING_DEFERRED.set(true);
}

pub(crate) fn take_staging_deferred() -> bool {
    STAGING_DEFERRED.replace(false)
}

pub(crate) fn upload_refused() -> bool {
    crate::host::coarse_ms() < RETRY_UPLOAD_AT.load(Ordering::Relaxed)
}

fn sample_commit(now: u64) -> u64 {
    let next = NEXT_COMMIT_SAMPLE.load(Ordering::Relaxed);
    if now >= next
        && NEXT_COMMIT_SAMPLE
            .compare_exchange(next, now.saturating_add(32), Ordering::Relaxed, Ordering::Relaxed)
            .is_ok()
        && let Some(status) = memory_status()
    {
        AVAILABLE_COMMIT.store(status.ullAvailPageFile, Ordering::Relaxed);
    }
    AVAILABLE_COMMIT.load(Ordering::Relaxed)
}

fn has_upload_reserve(commit: u64, bake: bool) -> bool {
    // Keep a protective floor against Rust/game OOM aborts without starving
    // bindless world textures or one-shot ped decoration bakes when steady-state
    // commit headroom sits in the 1-4 GiB range on 32 GiB hosts.
    commit >= if bake { 256 * MIB } else { 512 * MIB }
}

fn has_growth_reserve(commit: u64, bake: bool) -> bool {
    // Growing a fresh 64 MiB upload block for speculative bindless prefetch
    // requires more headroom than reusing slices already committed inside the
    // staging pool.
    commit >= if bake { 256 * MIB } else { 1024 * MIB }
}

/// Leave commit for game allocations and submissions already in flight while
/// still letting bindless textures and one-shot material bakes upload.
pub(crate) fn admit_texture_pass(bake: bool) -> bool {
    let now = crate::host::coarse_ms();
    if now < RETRY_UPLOAD_AT.load(Ordering::Relaxed) {
        return false;
    }
    has_upload_reserve(sample_commit(now), bake)
}

/// Whether the staging allocator may commit a brand-new OS upload buffer
/// (reusing existing free ranges in already-committed pool blocks stays open
/// whenever `admit_texture_pass` is true).
pub(crate) fn allow_staging_growth(bake: bool) -> bool {
    let now = crate::host::coarse_ms();
    if now < RETRY_UPLOAD_AT.load(Ordering::Relaxed) {
        return false;
    }
    has_growth_reserve(sample_commit(now), bake)
}

pub(crate) fn limited_host_ram() -> bool {
    static LIMITED: OnceLock<bool> = OnceLock::new();
    *LIMITED.get_or_init(|| memory_status().is_some_and(|s| s.ullTotalPhys <= 32 * GIB))
}

fn next_pressure(was: bool, physical: u64, commit: u64) -> bool {
    if was {
        physical < 5 * GIB || commit < 6 * GIB
    } else {
        physical <= 3 * GIB || commit <= 4 * GIB
    }
}

/// Called by the once-per-second submission sweep. A failed sample keeps the last good state.
pub(crate) fn refresh() {
    refresh_unified(None, 0);
}

/// Refreshes both DRAM (host physical/commit + process commit/working set)
/// and VRAM (local budget/use + DXGI non-local shared spillover).
pub(crate) fn refresh_unified(video_memory: Option<[u64; 4]>, texture_pool_free: u64) {
    let (working, commit_used) = process_memory_counters();
    if working > 0 {
        PROCESS_WORKING_SET.store(working, Ordering::Relaxed);
    }
    if commit_used > 0 {
        PROCESS_COMMIT.store(commit_used, Ordering::Relaxed);
    }
    if let Some([budget, used, _, shared]) = video_memory {
        SHARED_SPILL.store(shared, Ordering::Relaxed);
        let prev_vram = Tier::from_u8(VRAM_TIER.load(Ordering::Relaxed));
        let next_vram = assess_vram_tier(budget, used, shared, texture_pool_free);
        if next_vram != prev_vram {
            VRAM_TIER.store(next_vram as u8, Ordering::Relaxed);
            if next_vram >= Tier::High {
                tracing::warn!(
                    frame = crate::frame::current(),
                    vram_budget_mib = budget >> 20,
                    vram_used_mib = used >> 20,
                    shared_spill_mib = shared >> 20,
                    pool_free_mib = texture_pool_free >> 20,
                    tier = ?next_vram,
                    "unified memory: VRAM/shared pressure elevated; trimming pools and pausing speculative uploads"
                );
            } else if prev_vram >= Tier::High {
                tracing::info!(
                    vram_used_mib = used >> 20,
                    shared_spill_mib = shared >> 20,
                    tier = ?next_vram,
                    "unified memory: VRAM/shared pressure eased"
                );
            }
        }
    }
    let Some(status) = memory_status() else { return };
    let (physical, commit) = (status.ullAvailPhys, status.ullAvailPageFile);
    HEADROOM.store(physical.min(commit), Ordering::Relaxed);
    let oom = crate::host::coarse_ms() < RETRY_UPLOAD_AT.load(Ordering::Relaxed);
    let prev_dram = Tier::from_u8(DRAM_TIER.load(Ordering::Relaxed));
    let next_dram = assess_dram_tier(status.ullTotalPhys, physical, commit, commit_used, oom);
    if next_dram != prev_dram {
        DRAM_TIER.store(next_dram as u8, Ordering::Relaxed);
        if next_dram >= Tier::High {
            tracing::warn!(
                frame = crate::frame::current(),
                physical_free_mib = physical >> 20,
                available_commit_mib = commit >> 20,
                process_commit_mib = commit_used >> 20,
                process_ws_mib = working >> 20,
                tier = ?next_dram,
                "unified memory: DRAM pressure elevated; releasing idle caches and trimming allocators"
            );
        } else if prev_dram >= Tier::High {
            tracing::info!(
                physical_free_mib = physical >> 20,
                process_commit_mib = commit_used >> 20,
                tier = ?next_dram,
                "unified memory: DRAM pressure eased"
            );
        }
    }
    let was = pressured();
    let pressure = next_pressure(was, physical, commit);
    if pressure != was {
        PRESSURED.store(pressure, Ordering::Relaxed);
        if pressure {
            tracing::warn!(
                pid = std::process::id(),
                frame = crate::frame::current(),
                physical_free_mib = physical >> 20,
                available_commit_mib = commit >> 20,
                buffer_mirror_span_mib = crate::shadow::live_span_bytes() >> 20,
                texture_staging_mib = crate::texture::live_staging_bytes() >> 20,
                spare_scratch_mib = crate::host::ALIVE[4].load(Ordering::Relaxed) >> 20,
                game_filled_gpu_texture_mib = crate::resource::KINDS[1].load(Ordering::Relaxed) >> 20,
                "host memory pressure: limiting texture prefetch and idle upload storage"
            );
        } else {
            tracing::info!(physical_free_mib = physical >> 20, available_commit_mib = commit >> 20, "host memory pressure cleared");
        }
    }
}

pub(crate) fn headroom() -> Option<u64> {
    let bytes = HEADROOM.load(Ordering::Relaxed);
    (bytes != u64::MAX).then_some(bytes)
}

pub(crate) fn pressured() -> bool {
    PRESSURED.load(Ordering::Relaxed)
}

pub(crate) fn vram_tier() -> Tier {
    if unified_enabled() {
        Tier::from_u8(VRAM_TIER.load(Ordering::Relaxed))
    } else {
        Tier::Relaxed
    }
}

pub(crate) fn dram_tier() -> Tier {
    if unified_enabled() {
        Tier::from_u8(DRAM_TIER.load(Ordering::Relaxed))
    } else {
        Tier::Relaxed
    }
}

pub(crate) fn combined_tier() -> Tier {
    vram_tier().max(dram_tier())
}

pub(crate) fn shared_spill_bytes() -> u64 {
    SHARED_SPILL.load(Ordering::Relaxed)
}

/// Non-local DXGI memory beyond the baseline OS/swapchain overhead counts directly as
/// VRAM spillover eating PC DRAM over PCIe.
pub(crate) fn shared_overage(shared_used: u64) -> u64 {
    shared_used.saturating_sub(SHARED_BASELINE)
}

/// Non-local DXGI memory counts as VRAM spillover only once local VRAM usage
/// nears saturation (>= 85% of local budget). Below that threshold, non-local
/// usage reflects intentional L0 write-back shadows, staging, and upload buffers
/// on discrete GPUs rather than WDDM VRAM overflow.
pub(crate) fn effective_vram_used(local_budget: u64, local_used: u64, shared_used: u64, texture_pool_free: u64) -> u64 {
    let net_local = local_used.saturating_sub(texture_pool_free);
    let spill = if local_budget > 0 && u128::from(local_used) * 100 >= u128::from(local_budget) * 85 {
        shared_overage(shared_used)
    } else {
        0
    };
    net_local.saturating_add(spill)
}

pub(crate) fn assess_vram_tier(local_budget: u64, local_used: u64, shared_used: u64, texture_pool_free: u64) -> Tier {
    if local_budget == 0 {
        return Tier::Relaxed;
    }
    let effective = effective_vram_used(local_budget, local_used, shared_used, texture_pool_free);
    let pct = (u128::from(effective) * 100 / u128::from(local_budget)) as u64;
    let local_pct = (u128::from(local_used) * 100 / u128::from(local_budget)) as u64;
    let spilling = local_pct >= 85 && shared_overage(shared_used) >= 512 * MIB;
    if local_pct >= 96 || pct >= 95 || (spilling && shared_used >= 2 * GIB) {
        Tier::Critical
    } else if local_pct >= 90 || pct >= 88 || spilling {
        Tier::High
    } else if local_pct >= 82 || pct >= 82 {
        Tier::Moderate
    } else {
        Tier::Relaxed
    }
}

pub(crate) fn assess_dram_tier(total_phys: u64, avail_phys: u64, avail_commit: u64, process_commit: u64, oom: bool) -> Tier {
    let commit_pct = if total_phys > 0 {
        (u128::from(process_commit) * 100 / u128::from(total_phys)) as u64
    } else {
        0
    };
    if oom || avail_phys < 1536 * MIB || avail_commit < 2048 * MIB {
        Tier::Critical
    } else if avail_phys < 3072 * MIB || avail_commit < 4096 * MIB || (commit_pct >= 88 && avail_phys < 5120 * MIB) {
        Tier::High
    } else if avail_phys < 5120 * MIB || avail_commit < 6144 * MIB || commit_pct >= 72 {
        Tier::Moderate
    } else {
        Tier::Relaxed
    }
}

// Reduce spare VRAM blocks to prevent hoarding during transitions
pub(crate) fn spare_vram_blocks(vram: Tier) -> usize {
    match vram {
        Tier::Relaxed => 6,   // Was 16. 6 blocks * 64MB = 384MB spare.
        Tier::Moderate => 4,  // Was 10
        Tier::High => 2,      // Was 6
        Tier::Critical => 1,  // Was 2
    }
}

pub(crate) fn spare_staging_blocks(dram: Tier, vram: Tier) -> usize {
    let effective = dram.max(if vram >= Tier::High { Tier::Moderate } else { Tier::Relaxed });
    match effective {
        Tier::Relaxed => 2,    // REDUCED from 4. Saves ~1GB of System RAM.
        Tier::Moderate => 1,
        Tier::High | Tier::Critical => 0, // Free staging buffers immediately under pressure
    }
}

pub(crate) fn scratch_limit_bytes(dram: Tier) -> u64 {
    match dram {
        Tier::Relaxed => 160 * MIB,
        Tier::Moderate => 96 * MIB,
        Tier::High => 48 * MIB,
        Tier::Critical => 24 * MIB,
    }
}

pub(crate) fn idle_list_limits(dram: Tier) -> (usize, u64, u64) {
    match dram {
        Tier::Relaxed => (768, 320 * MIB, 20_000),
        Tier::Moderate => (512, 224 * MIB, 15_000),
        Tier::High => (384, 160 * MIB, 8_000),
        Tier::Critical => (192, 64 * MIB, 3_000),
    }
}

pub(crate) fn snapshot_limits(dram: Tier) -> (usize, usize) {
    match dram {
        Tier::Relaxed => (4, (192 * MIB) as usize),
        Tier::Moderate => (3, (128 * MIB) as usize),
        Tier::High => (2, (64 * MIB) as usize),
        Tier::Critical => (1, (32 * MIB) as usize),
    }
}

pub(crate) fn ahead_limits(dram: Tier, vram: Tier) -> (usize, usize) {
    let shared = match dram {
        Tier::Relaxed => 512,
        Tier::Moderate => 256,
        Tier::High => 128,
        Tier::Critical => 32,
    };
    let card = match vram {
        Tier::Relaxed => 512,
        Tier::Moderate => 256,
        Tier::High => 128,
        Tier::Critical => 32,
    };
    (shared, card)
}

pub(crate) fn staging_idle_ms(dram: Tier, vram: Tier) -> u64 {
    let effective = dram.max(if vram == Tier::Critical { Tier::High } else { Tier::Relaxed });
    match effective {
        Tier::Relaxed => 2000, // Was 15,000
        Tier::Moderate => 1000, // Was 8,000
        Tier::High => 500,     // Was 4,000
        Tier::Critical => 0,   // Was 2,000
    }
}



pub(crate) fn shadow_idle_ms(dram: Tier) -> u64 {
    match dram {
        Tier::Relaxed => 15_000,
        Tier::Moderate => 8_000,
        Tier::High => 4_000,
        Tier::Critical => 2_000,
    }
}

pub(crate) fn allocator_trim_secs(dram: Tier) -> u64 {
    match dram {
        Tier::Relaxed => 60,
        Tier::Moderate => 45,
        Tier::High => 25,
        Tier::Critical => 10,
    }
}

/// Adjusts the target texture ceiling dynamically when VRAM is spilling into
/// shared DRAM or host DRAM headroom is tight, while preserving `base_line` in relaxed state.
pub(crate) fn effective_texture_room_line(budget: u64, base_line: u64, vram: Tier, dram: Tier) -> u64 {
    if budget == 0 {
        return base_line;
    }
    let effective = vram.max(if dram >= Tier::High { Tier::Moderate } else { Tier::Relaxed });
    // Keep headroom below DXGI budget without starving nearby texture uploads.
    let (cap_pct, vram_cap) = match effective {
        Tier::Relaxed => (82, 10 * GIB),
        Tier::Moderate => (76, 9 * GIB),
        Tier::High => (70, 8 * GIB),
        Tier::Critical => (64, 7 * GIB),
    };
    let cap = budget / 100 * cap_pct;
    let floor = (budget / 100 * 35).min(vram_cap);
    base_line.min(cap).min(vram_cap).max(floor)
}
pub(crate) fn coordinated_prefetch_limit(base_bytes: u64, vram: Tier, dram: Tier, _staging: u64) -> u64 {
    match vram.max(dram) {
        Tier::Critical => base_bytes.min(16 * MIB),
        Tier::High => base_bytes.min(64 * MIB),
        Tier::Moderate | Tier::Relaxed => base_bytes,
    }
}

/// True when OS commit headroom is critically low (< 1.5 GiB) or an allocation
/// just failed with `E_OUTOFMEMORY`, requiring emergency throttling.
pub(crate) fn critical_commit() -> bool {
    let now = crate::host::coarse_ms();
    now < RETRY_UPLOAD_AT.load(Ordering::Relaxed)
        || sample_commit(now) < 1536 * MIB
        || dram_tier() == Tier::Critical
}

/// A soft per-frame admission limit. A single texture can cross it. The
/// queue retains unserved slots so they can be retried on later frames.
pub(crate) fn prefetch_limit(bytes: u64, pressure: bool, critical: bool, limited: bool, staging: u64) -> u64 {
    let limit = if critical {
        bytes.min(16 << 20)
    } else if pressure || (limited && staging >= GIB) {
        bytes.min(64 << 20)
    } else {
        bytes
    };
    if unified_enabled() {
        coordinated_prefetch_limit(limit, vram_tier(), dram_tier(), staging)
    } else {
        limit
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn bake_and_lookahead_leave_room_for_live_game_allocations() {
        for (commit, bake, lookahead, growth) in [
            (128 * MIB, false, false, false),
            (256 * MIB, true, false, false),
            (512 * MIB, true, true, false),
            (768 * MIB, true, true, false),
            (1024 * MIB, true, true, true),
        ] {
            assert_eq!(has_upload_reserve(commit, true), bake);
            assert_eq!(has_upload_reserve(commit, false), lookahead);
            assert_eq!(has_growth_reserve(commit, false), growth);
        }
    }

    #[test]
    fn either_constraint_enters_pressure_and_both_must_recover() {
        assert!(next_pressure(false, 12 * GIB, 4 * GIB));
        assert!(next_pressure(false, 3 * GIB, 16 * GIB));
        assert!(next_pressure(true, 4 * GIB, 7 * GIB));
        assert!(next_pressure(true, 6 * GIB, 5 * GIB));
        assert!(!next_pressure(true, 5 * GIB, 6 * GIB));
        assert!(!next_pressure(false, 4 * GIB, 5 * GIB));
    }

    #[test]
    fn prefetch_respects_existing_budgets_and_resumes_after_recovery() {
        assert_eq!(prefetch_limit(512 << 20, false, false, true, GIB), 64 << 20);
        assert_eq!(prefetch_limit(512 << 20, false, false, true, GIB - 1), 512 << 20);
        assert_eq!(prefetch_limit(512 << 20, false, false, false, 2 * GIB), 512 << 20);
        assert_eq!(prefetch_limit(0, true, true, false, 0), 0);
        assert_eq!(prefetch_limit(8 << 20, true, true, false, 0), 8 << 20);
        assert_eq!(prefetch_limit(512 << 20, true, false, false, 0), 64 << 20);
        assert_eq!(prefetch_limit(512 << 20, true, true, false, 0), 16 << 20);
        assert_eq!(prefetch_limit(192 << 20, false, false, false, 0), 192 << 20);
    }

    #[test]
    fn unified_vram_tier_accounts_for_shared_spillover_and_reclaimable_pool() {
        let budget = 14 * GIB;
        // 7.3 GiB used locally with 4.2 GiB L0 shared buffers (NOT spilling yet) -> Relaxed
        assert_eq!(assess_vram_tier(budget, 7300 * MIB, 4290 * MIB, 600 * MIB), Tier::Relaxed);
        // 12.2 GiB local (85.1%) + 5.0 GiB DXGI shared spillover -> Critical
        assert_eq!(assess_vram_tier(budget, 12200 * MIB, 5 * GIB, 0), Tier::Critical);
        // 12.2 GiB local (85.1%) + 1.0 GiB shared spillover -> High
        assert_eq!(assess_vram_tier(budget, 12200 * MIB, 1024 * MIB, 0), Tier::High);
        // 11.9 GiB local (83%) -> Moderate
        assert_eq!(assess_vram_tier(budget, 11900 * MIB, 256 * MIB, 0), Tier::Moderate);
    }

    #[test]
    fn unified_dram_tier_tracks_process_commit_and_physical_headroom() {
        let total = 32 * GIB;
        assert_eq!(assess_dram_tier(total, 16 * GIB, 20 * GIB, 8 * GIB, false), Tier::Relaxed);
        // 23 GiB process commit with 24 GiB commit headroom stays Moderate (does NOT thrash into Critical)
        assert_eq!(assess_dram_tier(total, 4 * GIB, 24 * GIB, 23 * GIB, false), Tier::Moderate);
        // Low physical RAM (< 3 GiB) enters High
        assert_eq!(assess_dram_tier(total, 2600 * MIB, 12 * GIB, 23 * GIB, false), Tier::High);
        // OOM or < 1.5 GiB physical / < 2 GiB commit enters Critical
        assert_eq!(assess_dram_tier(total, 1024 * MIB, 10 * GIB, 8 * GIB, false), Tier::Critical);
        assert_eq!(assess_dram_tier(total, 16 * GIB, 20 * GIB, 8 * GIB, true), Tier::Critical);
    }

    #[test]
    fn unified_room_line_and_budgets_tighten_smoothly() {
        let budget = 14 * GIB;
        let base = budget / 100 * 90;
        let relaxed = effective_texture_room_line(budget, base, Tier::Relaxed, Tier::Relaxed);
        let high = effective_texture_room_line(budget, base, Tier::High, Tier::Relaxed);
        let crit = effective_texture_room_line(budget, base, Tier::Critical, Tier::Critical);
        assert!(relaxed <= budget / 100 * 82);
        assert!(high < relaxed);
        assert!(crit < high && crit >= budget / 100 * 35);
        assert!(spare_vram_blocks(Tier::Relaxed) > spare_vram_blocks(Tier::High));
        assert!(spare_staging_blocks(Tier::Relaxed, Tier::Relaxed) > spare_staging_blocks(Tier::High, Tier::High));
        assert!(staging_idle_ms(Tier::Relaxed, Tier::Relaxed) > staging_idle_ms(Tier::High, Tier::High));
    }
}
