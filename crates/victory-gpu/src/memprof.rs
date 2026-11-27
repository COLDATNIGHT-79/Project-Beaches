//! Per-frame-call memory and allocation profiler across DDR5 (L0), ReBAR (`GPU_UPLOAD`),
//! and GDDR7 (L1).
//!
//! Collects lock-free per-frame call counts (draws, mesh dispatches, compute dispatches,
//! indirect calls, buffer copies, texture uploads) and correlates them with per-tier
//! host allocations, slab-pool hit rates, and DXGI video/shared memory budgets.
//!
//! Enabled in all builds: emits a concise `[memprof]` summary on the periodic frame line
//! and, when `VICTORY_MEM_PROFILE=1` is set, appends structured rows to
//! `VICTORY_MEM_PROFILE_CSV` (default `%LOCALAPPDATA%\victory\logs\mem-profile.csv`).

use std::fs::{File, OpenOptions};
use std::io::Write;
use std::path::PathBuf;
use std::sync::atomic::{AtomicU64, Ordering};
use std::sync::{Mutex, OnceLock};

const MIB: f64 = 1024.0 * 1024.0;

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub(crate) enum AllocTier {
    Rebar = 0,
    Ddr5Upload = 1,
    Ddr5L0Shared = 2,
    Gddr7Buffer = 3,
    Gddr7Texture = 4,
}

static CALLS: [AtomicU64; 6] = [const { AtomicU64::new(0) }; 6];
static ALLOC_COUNTS: [AtomicU64; 5] = [const { AtomicU64::new(0) }; 5];
static ALLOC_BYTES: [AtomicU64; 5] = [const { AtomicU64::new(0) }; 5];

pub(crate) fn record_draw(mesh: bool) {
    CALLS[if mesh { 1 } else { 0 }].fetch_add(1, Ordering::Relaxed);
}

pub(crate) fn record_dispatch() {
    CALLS[2].fetch_add(1, Ordering::Relaxed);
}

pub(crate) fn record_indirect() {
    CALLS[3].fetch_add(1, Ordering::Relaxed);
}

pub(crate) fn record_copy() {
    CALLS[4].fetch_add(1, Ordering::Relaxed);
}

pub(crate) fn record_texture_upload() {
    CALLS[5].fetch_add(1, Ordering::Relaxed);
}

pub(crate) fn record_alloc(tier: AllocTier, bytes: u64) {
    let i = tier as usize;
    ALLOC_COUNTS[i].fetch_add(1, Ordering::Relaxed);
    ALLOC_BYTES[i].fetch_add(bytes, Ordering::Relaxed);
}

fn csv_enabled() -> bool {
    static ON: OnceLock<bool> = OnceLock::new();
    *ON.get_or_init(|| std::env::var_os("VICTORY_MEM_PROFILE").is_some_and(|v| v == "1"))
}

fn csv_writer() -> Option<&'static Mutex<File>> {
    static WRITER: OnceLock<Option<Mutex<File>>> = OnceLock::new();
    WRITER
        .get_or_init(|| {
            if !csv_enabled() {
                return None;
            }
            let path = std::env::var_os("VICTORY_MEM_PROFILE_CSV")
                .filter(|v| !v.is_empty())
                .map(PathBuf::from)
                .unwrap_or_else(|| {
                    let base = std::env::var_os("LOCALAPPDATA")
                        .map(PathBuf::from)
                        .unwrap_or_else(std::env::temp_dir);
                    base.join("victory").join("logs").join("mem-profile.csv")
                });
            if let Some(parent) = path.parent() {
                let _ = std::fs::create_dir_all(parent);
            }
            let needs_header = !path.exists()
                || std::fs::metadata(&path).map_or(true, |m| m.len() == 0);
            let mut file = OpenOptions::new()
                .create(true)
                .append(true)
                .open(&path)
                .ok()?;
            if needs_header {
                let _ = writeln!(
                    file,
                    "uptime_ms,frame,fps,ms_per_frame,draws_pf,mesh_pf,dispatch_pf,indirect_pf,copies_pf,tex_up_pf,vram_used_mb,vram_budget_mb,shared_used_mb,ram_ws_mb,rebar_pool_mb,ddr5_up_pool_mb,ddr5_l0_pool_mb,gddr7_buf_pool_mb,gddr7_tex_pool_mb,card_mb,card_hash_mb,pool_hit_pct,rebar_share_pct,alloc_mb_pf,copy_up_mb_pf,copy_back_mb_pf,tex_stage_mb_pf,kb_copied_per_call"
                );
            }
            tracing::info!(path = %path.display(), "frame-call memory profiler CSV active");
            Some(Mutex::new(file))
        })
        .as_ref()
}

pub(crate) struct FrameSnapshot {
    pub(crate) uptime_ms: u64,
    pub(crate) frame: u64,
    pub(crate) frames_in_window: f64,
    pub(crate) fps: f64,
    pub(crate) ms_per_frame: f64,
    pub(crate) video_memory: Option<[u64; 4]>,
    pub(crate) ram_ws_mb: f64,
    pub(crate) card_mb: u64,
    pub(crate) card_hash_mb: u64,
    pub(crate) copy_up_mb_pf: f64,
    pub(crate) copy_back_mb_pf: f64,
    pub(crate) tex_stage_mb_pf: f64,
}

/// Flushes window counters, emits a `[memprof]` info line, and writes a CSV row
/// when `VICTORY_MEM_PROFILE=1` is set.
pub(crate) fn report(snap: &FrameSnapshot) {
    let f = snap.frames_in_window.max(1.0);
    let calls: [f64; 6] = std::array::from_fn(|i| CALLS[i].swap(0, Ordering::Relaxed) as f64 / f);
    let alloc_counts: [u64; 5] = std::array::from_fn(|i| ALLOC_COUNTS[i].swap(0, Ordering::Relaxed));
    let alloc_bytes: [u64; 5] = std::array::from_fn(|i| ALLOC_BYTES[i].swap(0, Ordering::Relaxed));

    let (pool_active, pool_allocs, pool_hits) = crate::pool::stats();
    let pool_hit_pct = if pool_allocs > 0 {
        pool_hits as f64 * 100.0 / pool_allocs as f64
    } else {
        0.0
    };

    let rebar_bytes = alloc_bytes[AllocTier::Rebar as usize];
    let ddr5_up_bytes = alloc_bytes[AllocTier::Ddr5Upload as usize];
    let upload_total = rebar_bytes + ddr5_up_bytes;
    let rebar_share_pct = if upload_total > 0 {
        rebar_bytes as f64 * 100.0 / upload_total as f64
    } else {
        0.0
    };

    let total_alloc_mb_pf = alloc_bytes.iter().sum::<u64>() as f64 / MIB / f;
    let total_allocs_pf = alloc_counts.iter().sum::<u64>() as f64 / f;

    let [vram_budget_mb, vram_used_mb, _shared_budget_mb, shared_used_mb] = snap
        .video_memory
        .unwrap_or_default()
        .map(|b| b as f64 / MIB);

    let gddr7_buf_pool_mb = pool_active[crate::pool::PoolKind::DefaultBuffers as usize] as f64 / MIB;
    let rebar_pool_mb = pool_active[crate::pool::PoolKind::GpuUploadBuffers as usize] as f64 / MIB;
    let ddr5_up_pool_mb = pool_active[crate::pool::PoolKind::UploadBuffers as usize] as f64 / MIB;
    let gddr7_tex_pool_mb = pool_active[crate::pool::PoolKind::NonRtDsTextures as usize] as f64 / MIB;
    let ddr5_l0_pool_mb = pool_active[crate::pool::PoolKind::SharedL0Buffers as usize] as f64 / MIB;

    let total_draw_calls = (calls[0] + calls[1] + calls[2]).max(1.0);
    let kb_copied_per_call =
        (snap.copy_up_mb_pf + snap.copy_back_mb_pf) * 1024.0 / total_draw_calls;

    tracing::info!(
        "[memprof] calls/f: draw={:.0} mesh={:.0} disp={:.0} ind={:.0} copy={:.0} tex_up={:.0} alloc={:.0} ({:.2} MB/f, {:.2} KB/call) | \
         VRAM {vram_used_mb:.0}/{vram_budget_mb:.0} MB (card {}+{} MB, slab buf {gddr7_buf_pool_mb:.0} MB, tex {gddr7_tex_pool_mb:.0} MB) | \
         ReBAR {rebar_pool_mb:.0} MB ({rebar_share_pct:.0}% of upload) | \
         DDR5 shared {shared_used_mb:.0} MB (L0 {ddr5_l0_pool_mb:.0} MB, up {ddr5_up_pool_mb:.0} MB) | pool hit {pool_hit_pct:.1}%",
        calls[0],
        calls[1],
        calls[2],
        calls[3],
        calls[4],
        calls[5],
        total_allocs_pf,
        total_alloc_mb_pf,
        kb_copied_per_call,
        snap.card_mb,
        snap.card_hash_mb,
    );

    if let Some(writer) = csv_writer()
        && let Ok(mut f) = writer.lock()
    {
        let _ = writeln!(
            f,
            "{},{},{:.2},{:.2},{:.1},{:.1},{:.1},{:.1},{:.1},{:.1},{:.1},{:.1},{:.1},{:.1},{:.2},{:.2},{:.2},{:.2},{:.2},{},{},{:.1},{:.1},{:.3},{:.3},{:.3},{:.3},{:.3}",
            snap.uptime_ms,
            snap.frame,
            snap.fps,
            snap.ms_per_frame,
            calls[0],
            calls[1],
            calls[2],
            calls[3],
            calls[4],
            calls[5],
            vram_used_mb,
            vram_budget_mb,
            shared_used_mb,
            snap.ram_ws_mb,
            rebar_pool_mb,
            ddr5_up_pool_mb,
            ddr5_l0_pool_mb,
            gddr7_buf_pool_mb,
            gddr7_tex_pool_mb,
            snap.card_mb,
            snap.card_hash_mb,
            pool_hit_pct,
            rebar_share_pct,
            total_alloc_mb_pf,
            snap.copy_up_mb_pf,
            snap.copy_back_mb_pf,
            snap.tex_stage_mb_pf,
            kb_copied_per_call,
        );
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn alloc_tier_records_bytes_and_resets_per_window() {
        record_alloc(AllocTier::Rebar, 4096);
        record_alloc(AllocTier::Ddr5L0Shared, 8192);
        let rebar = ALLOC_BYTES[AllocTier::Rebar as usize].swap(0, Ordering::Relaxed);
        let l0 = ALLOC_BYTES[AllocTier::Ddr5L0Shared as usize].swap(0, Ordering::Relaxed);
        assert!(rebar >= 4096);
        assert!(l0 >= 8192);
    }
}
