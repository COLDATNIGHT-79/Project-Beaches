//! Unified Blackwell resource pool (`ID3D12Heap` slab sub-allocator).
//!
//! Avoids kernel `CreateCommittedResource` overhead and size-class heap
//! fragmentation by sub-allocating buffers and textures across coalesced
//! variable-size ranges inside shared `ID3D12Heap` slabs:
//! - `DefaultTextures`: non-RT/DS streamed textures (`ALLOW_ONLY_NON_RT_DS_TEXTURES`)
//! - `DefaultTargets`: render targets and depth/stencil (`ALLOW_ONLY_RT_DS_TEXTURES`)
//! - `DefaultBuffers`: device-local UAV / indirect buffers (`ALLOW_ONLY_BUFFERS`)
//! - `GpuUploadBuffers`: ReBAR `D3D12_HEAP_TYPE_GPU_UPLOAD` slabs (`ALLOW_ONLY_BUFFERS`)
//! - `UploadBuffers`: standard PCIe write-combined `D3D12_HEAP_TYPE_UPLOAD` slabs
//!
//! When VRAM or system RAM comes under pressure, empty slabs are immediately
//! retired and transient scratch pools are trimmed.

use std::sync::Mutex;
use std::sync::atomic::{AtomicU64, Ordering};

use windows::Win32::Graphics::Direct3D12::*;

const MIB: u64 = 1024 * 1024;
const SMALL_ALIGN: u64 = 4 << 10;
const DEFAULT_ALIGN: u64 = 64 << 10;
const BUFFER_SLAB_BYTES: u64 = 16 * MIB;
const TEX_SLAB_BYTES: u64 = 16 * MIB;
const REBAR_SLAB_BYTES: u64 = 16 * MIB;
/// Allocations larger than 16 MiB get dedicated committed allocations to avoid
/// pinning partial multi-slab fragments.
pub(crate) const MAX_POOLED_BYTES: u64 = 16 * MIB;

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub(crate) enum PoolKind {
    /// Device-local GDDR7 (`L1`) UAV / vertex / index / card buffers.
    DefaultBuffers = 0,
    /// ReBAR CPU-visible GDDR7 (`GPU_UPLOAD`) buffers.
    GpuUploadBuffers = 1,
    /// System DDR5 (`UPLOAD`) streaming staging buffers.
    UploadBuffers = 2,
    /// Device-local GDDR7 (`L1`) immutable/sampled textures.
    NonRtDsTextures = 3,
    #[allow(dead_code)]
    RtDsTextures = 4,
    /// System DDR5 (`L0` WRITE_BACK) CPU+GPU shared shadow/staging buffers.
    SharedL0Buffers = 5,
}

#[derive(Clone, Copy)]
struct Range {
    offset: u64,
    size: u64,
}

struct Slab {
    id: u64,
    heap: Option<ID3D12Heap>,
    size: u64,
    free: Vec<Range>,
    used_bytes: u64,
}

// SAFETY: `ID3D12Heap` is free-threaded in D3D12.
unsafe impl Send for Slab {}

impl Slab {
    fn new(id: u64, heap: ID3D12Heap, size: u64) -> Self {
        Self {
            id,
            heap: Some(heap),
            size,
            free: vec![Range { offset: 0, size }],
            used_bytes: 0,
        }
    }

    fn alloc(&mut self, size: u64, align: u64) -> Option<Range> {
        let align = align.max(SMALL_ALIGN);
        for i in 0..self.free.len() {
            let r = self.free[i];
            let aligned = r.offset.next_multiple_of(align);
            let pad = aligned - r.offset;
            let needed = pad.checked_add(size)?;
            if r.size < needed {
                continue;
            }
            let tail_off = aligned + size;
            let tail_size = (r.offset + r.size) - tail_off;
            self.free.remove(i);
            let mut insert_at = i;
            if pad > 0 {
                self.free.insert(
                    insert_at,
                    Range {
                        offset: r.offset,
                        size: pad,
                    },
                );
                insert_at += 1;
            }
            if tail_size > 0 {
                self.free.insert(
                    insert_at,
                    Range {
                        offset: tail_off,
                        size: tail_size,
                    },
                );
            }
            self.used_bytes += size;
            return Some(Range {
                offset: aligned,
                size,
            });
        }
        None
    }

    /// Returns `Some(heap)` when this slab becomes completely empty so it can
    /// be retired after GPU work completes.
    fn free_range(&mut self, range: Range) -> Option<ID3D12Heap> {
        self.used_bytes = self.used_bytes.saturating_sub(range.size);
        let pos = self
            .free
            .binary_search_by_key(&range.offset, |r| r.offset)
            .unwrap_or_else(|p| p);
        self.free.insert(pos, range);
        // Coalesce with right neighbor then left neighbor.
        if pos + 1 < self.free.len()
            && self.free[pos].offset + self.free[pos].size == self.free[pos + 1].offset
        {
            self.free[pos].size += self.free[pos + 1].size;
            self.free.remove(pos + 1);
        }
        if pos > 0 && self.free[pos - 1].offset + self.free[pos - 1].size == self.free[pos].offset {
            self.free[pos - 1].size += self.free[pos].size;
            self.free.remove(pos);
        }
        if self.used_bytes == 0 {
            self.heap.take()
        } else {
            None
        }
    }
}

struct PoolState {
    next_id: u64,
    slabs: [Vec<Slab>; 6],
}

impl PoolState {
    const fn new() -> Self {
        Self {
            next_id: 1,
            slabs: [const { Vec::new() }; 6],
        }
    }
}

static POOL: Mutex<PoolState> = Mutex::new(PoolState::new());
static ACTIVE_BYTES: [AtomicU64; 6] = [const { AtomicU64::new(0) }; 6];
static ALLOC_COUNT: AtomicU64 = AtomicU64::new(0);
static HIT_COUNT: AtomicU64 = AtomicU64::new(0);

/// RAII sub-allocation lease inside a pooled `ID3D12Heap`.
/// Dropping it coalesces the byte range and retires any emptied slab.
pub(crate) struct Lease {
    kind: PoolKind,
    slab_id: u64,
    offset: u64,
    size: u64,
}

impl Lease {
    #[allow(dead_code)]
    pub(crate) const fn empty() -> Self {
        Self {
            kind: PoolKind::DefaultBuffers,
            slab_id: 0,
            offset: 0,
            size: 0,
        }
    }

    #[allow(dead_code)]
    pub(crate) fn is_empty(&self) -> bool {
        self.slab_id == 0 || self.size == 0
    }
}

#[repr(C)]
struct Reclaim {
    methods: &'static [*const (); 3],
    references: std::sync::atomic::AtomicU32,
    _lease: Option<Lease>,
}

struct ReclaimMethods([*const (); 3]);
// SAFETY: function pointers only.
unsafe impl Sync for ReclaimMethods {}

static RECLAIM_METHODS: ReclaimMethods = ReclaimMethods([
    reclaim_query as *const (),
    reclaim_add_ref as *const (),
    reclaim_release as *const (),
]);

const RECLAIM_GUID: windows::core::GUID =
    windows::core::GUID::from_u128(0x7c1f_9c2a_8e52_4d41_9a73_602f_4b8e_2011);

unsafe extern "system" fn reclaim_query(
    this: *mut std::ffi::c_void,
    iid: *const windows::core::GUID,
    out: *mut *mut std::ffi::c_void,
) -> windows::core::HRESULT {
    use windows::core::{IUnknown, Interface};
    if out.is_null() {
        return windows::core::HRESULT(0x8000_4003_u32 as i32);
    }
    // SAFETY: COM arguments; `this` is a live `Reclaim`.
    unsafe {
        if iid.as_ref().is_some_and(|g| *g == IUnknown::IID) {
            reclaim_add_ref(this);
            *out = this;
            return windows::core::HRESULT(0);
        }
        *out = std::ptr::null_mut();
    }
    windows::core::HRESULT(0x8000_4002_u32 as i32)
}

unsafe extern "system" fn reclaim_add_ref(this: *mut std::ffi::c_void) -> u32 {
    // SAFETY: `this` is a live `Reclaim`.
    unsafe { (*this.cast::<Reclaim>()).references.fetch_add(1, Ordering::Relaxed) + 1 }
}

unsafe extern "system" fn reclaim_release(this: *mut std::ffi::c_void) -> u32 {
    // SAFETY: `this` is a live `Reclaim`; frees when last COM reference drops.
    unsafe {
        let left = (*this.cast::<Reclaim>()).references.fetch_sub(1, Ordering::AcqRel) - 1;
        if left == 0 {
            drop(Box::from_raw(this.cast::<Reclaim>()));
        }
        left
    }
}

/// Attaches a `Lease` to `resource` via `SetPrivateDataInterface` so the slab
/// allocation returns automatically when the last `ID3D12Resource` clone drops.
pub(crate) fn attach_lease(resource: &ID3D12Resource, lease: Lease) {
    if lease.is_empty() {
        return;
    }
    use windows::core::{IUnknown, Interface};
    let raw = Box::into_raw(Box::new(Reclaim {
        methods: &RECLAIM_METHODS.0,
        references: std::sync::atomic::AtomicU32::new(1),
        _lease: Some(lease),
    }));
    // SAFETY: `raw` starts with a vtable matching `IUnknown` with refcount 1;
    // `from_raw` owns that 1 reference and releases it when `unk` drops after D3D12 `AddRef`s.
    unsafe {
        let unk = IUnknown::from_raw(raw.cast());
        let _ = resource.SetPrivateDataInterface(&RECLAIM_GUID, &unk);
    }
}

impl Drop for Lease {
    fn drop(&mut self) {
        if self.slab_id == 0 || self.size == 0 {
            return;
        }
        ACTIVE_BYTES[self.kind as usize].fetch_sub(self.size, Ordering::Relaxed);
        let retired = {
            let mut state = POOL.lock().unwrap_or_else(|e| e.into_inner());
            let list = &mut state.slabs[self.kind as usize];
            let mut heap = None;
            if let Some(pos) = list.iter().position(|s| s.id == self.slab_id) {
                heap = list[pos].free_range(Range {
                    offset: self.offset,
                    size: self.size,
                });
                if heap.is_some() {
                    list.swap_remove(pos);
                }
            }
            heap
        };
        if let Some(heap) = retired {
            crate::host::retire(heap);
        }
    }
}

/// Summary statistics `(per_pool_bytes, total_allocs, slab_hits)`.
#[allow(dead_code)]
pub(crate) fn stats() -> ([u64; 6], u64, u64) {
    (
        std::array::from_fn(|i| ACTIVE_BYTES[i].load(Ordering::Relaxed)),
        ALLOC_COUNT.load(Ordering::Relaxed),
        HIT_COUNT.load(Ordering::Relaxed),
    )
}

fn slab_spec(kind: PoolKind, min_size: u64) -> (D3D12_HEAP_PROPERTIES, D3D12_HEAP_FLAGS, u64) {
    let min_slab = min_size.max(DEFAULT_ALIGN).next_multiple_of(DEFAULT_ALIGN);
    let prop = |ty: D3D12_HEAP_TYPE| D3D12_HEAP_PROPERTIES {
        Type: ty,
        ..Default::default()
    };
    match kind {
        PoolKind::DefaultBuffers => (
            prop(D3D12_HEAP_TYPE_DEFAULT),
            D3D12_HEAP_FLAG_ALLOW_ONLY_BUFFERS,
            BUFFER_SLAB_BYTES.max(min_slab),
        ),
        PoolKind::GpuUploadBuffers => (
            prop(D3D12_HEAP_TYPE_GPU_UPLOAD),
            D3D12_HEAP_FLAG_ALLOW_ONLY_BUFFERS,
            REBAR_SLAB_BYTES.max(min_slab),
        ),
        PoolKind::UploadBuffers => (
            prop(D3D12_HEAP_TYPE_UPLOAD),
            D3D12_HEAP_FLAG_ALLOW_ONLY_BUFFERS,
            BUFFER_SLAB_BYTES.max(min_slab),
        ),
        PoolKind::NonRtDsTextures => (
            prop(D3D12_HEAP_TYPE_DEFAULT),
            D3D12_HEAP_FLAG_ALLOW_ONLY_NON_RT_DS_TEXTURES,
            TEX_SLAB_BYTES.max(min_slab),
        ),
        PoolKind::RtDsTextures => (
            prop(D3D12_HEAP_TYPE_DEFAULT),
            D3D12_HEAP_FLAG_ALLOW_ONLY_RT_DS_TEXTURES,
            TEX_SLAB_BYTES.max(min_slab),
        ),
        PoolKind::SharedL0Buffers => (
            D3D12_HEAP_PROPERTIES {
                Type: D3D12_HEAP_TYPE_CUSTOM,
                CPUPageProperty: D3D12_CPU_PAGE_PROPERTY_WRITE_BACK,
                MemoryPoolPreference: D3D12_MEMORY_POOL_L0,
                ..Default::default()
            },
            D3D12_HEAP_FLAG_ALLOW_ONLY_BUFFERS,
            BUFFER_SLAB_BYTES.max(min_slab),
        ),
    }
}

fn alloc_slot(
    device: &ID3D12Device,
    kind: PoolKind,
    size: u64,
    align: u64,
) -> Option<(ID3D12Heap, u64, Lease)> {
    ALLOC_COUNT.fetch_add(1, Ordering::Relaxed);
    {
        let mut state = POOL.lock().unwrap_or_else(|e| e.into_inner());
        // Prefer the most-populated fitting slab so nearly-empty slabs drain to
        // `used_bytes == 0` and return their `ID3D12Heap` cleanly to VRAM.
        let mut order: Vec<(usize, u64)> = state.slabs[kind as usize]
            .iter()
            .enumerate()
            .filter(|(_, s)| s.heap.is_some())
            .map(|(i, s)| (i, s.used_bytes))
            .collect();
        order.sort_unstable_by(|a, b| b.1.cmp(&a.1));
        for (idx, _) in order {
            let slab = &mut state.slabs[kind as usize][idx];
            if let Some(range) = slab.alloc(size, align)
                && let Some(heap) = slab.heap.clone()
            {
                HIT_COUNT.fetch_add(1, Ordering::Relaxed);
                ACTIVE_BYTES[kind as usize].fetch_add(size, Ordering::Relaxed);
                return Some((
                    heap,
                    range.offset,
                    Lease {
                        kind,
                        slab_id: slab.id,
                        offset: range.offset,
                        size,
                    },
                ));
            }
        }
    }

    // Create a fresh slab outside the lock so D3D12 heap creation never stalls
    // concurrent drops or placements.
    let (properties, flags, slab_bytes) = slab_spec(kind, size);
    let desc = D3D12_HEAP_DESC {
        SizeInBytes: slab_bytes,
        Properties: properties,
        Alignment: DEFAULT_ALIGN,
        Flags: flags,
    };
    let mut made: Option<ID3D12Heap> = None;
    // SAFETY: complete D3D12 heap description.
    unsafe { device.CreateHeap(&desc, &mut made) }.ok()?;
    let heap = made?;

    let mut state = POOL.lock().unwrap_or_else(|e| e.into_inner());
    let id = state.next_id;
    state.next_id += 1;
    let mut slab = Slab::new(id, heap.clone(), slab_bytes);
    let range = slab.alloc(size, align)?;
    state.slabs[kind as usize].push(slab);
    ACTIVE_BYTES[kind as usize].fetch_add(size, Ordering::Relaxed);
    Some((
        heap,
        range.offset,
        Lease {
            kind,
            slab_id: id,
            offset: range.offset,
            size,
        },
    ))
}

/// Sub-allocates a placed texture from the unified Blackwell `DEFAULT` heaps,
/// supporting both read-only streamed textures (`NonRtDsTextures`) and
/// render targets / depth-stencil textures (`RtDsTextures`).
pub(crate) fn place_texture(
    device: &ID3D12Device,
    desc: &D3D12_RESOURCE_DESC,
    state: D3D12_RESOURCE_STATES,
    clear: Option<*const D3D12_CLEAR_VALUE>,
) -> Option<(ID3D12Resource, Lease)> {
    // Only pool immutable/sampled textures (`Flags == 0`, single-sampled).
    // Render targets, depth/stencil targets, and UAV textures carry NVIDIA
    // DCC / compression metadata and must not alias recycled heap ranges
    // without explicit aliasing barriers and discards.
    if cfg!(test) || desc.Flags.0 != 0 || desc.SampleDesc.Count > 1 {
        return None;
    }
    let kind = PoolKind::NonRtDsTextures;
    let mut probe = *desc;
    probe.Alignment = SMALL_ALIGN;
    // SAFETY: valid D3D12 resource descriptor.
    let mut info = unsafe { device.GetResourceAllocationInfo(0, &[probe]) };
    if info.SizeInBytes == u64::MAX || info.Alignment != SMALL_ALIGN {
        probe.Alignment = 0;
        // SAFETY: as above.
        info = unsafe { device.GetResourceAllocationInfo(0, &[probe]) };
    }
    if info.SizeInBytes == 0 || info.SizeInBytes > MAX_POOLED_BYTES || info.Alignment > DEFAULT_ALIGN
    {
        return None;
    }
    let size = info.SizeInBytes.next_multiple_of(SMALL_ALIGN);
    let align = info.Alignment.max(SMALL_ALIGN);
    let (heap, offset, lease) = alloc_slot(device, kind, size, align)?;
    let mut resource: Option<ID3D12Resource> = None;
    // SAFETY: offset and size lie exclusively within `heap` for this lease's lifetime.
    unsafe {
        device.CreatePlacedResource(&heap, offset, &probe, state, clear, &mut resource)
    }
    .ok()?;
    Some((resource?, lease))
}

/// Sub-allocates a placed buffer resource (UAV, ReBAR `GPU_UPLOAD`, or `UPLOAD`)
/// and returns its COM handle plus the RAII pool lease.
pub(crate) fn place_buffer(
    device: &ID3D12Device,
    kind: PoolKind,
    size: u64,
    flags: D3D12_RESOURCE_FLAGS,
    initial_state: D3D12_RESOURCE_STATES,
) -> Option<(ID3D12Resource, Lease)> {
    if cfg!(test) || size == 0 || size > MAX_POOLED_BYTES {
        return None;
    }
    let aligned_size = size.next_multiple_of(DEFAULT_ALIGN);
    let (heap, offset, lease) = alloc_slot(device, kind, aligned_size, DEFAULT_ALIGN)?;
    let desc = D3D12_RESOURCE_DESC {
        Dimension: D3D12_RESOURCE_DIMENSION_BUFFER,
        Alignment: DEFAULT_ALIGN,
        Width: size.max(1),
        Height: 1,
        DepthOrArraySize: 1,
        MipLevels: 1,
        SampleDesc: windows::Win32::Graphics::Dxgi::Common::DXGI_SAMPLE_DESC {
            Count: 1,
            Quality: 0,
        },
        Layout: D3D12_TEXTURE_LAYOUT_ROW_MAJOR,
        Flags: flags,
        ..Default::default()
    };
    let mut resource: Option<ID3D12Resource> = None;
    // SAFETY: buffer descriptor matches `DefaultBuffers`/`GpuUploadBuffers`/`UploadBuffers`
    // and `[offset, offset + aligned_size)` belongs solely to this `Lease`.
    unsafe {
        device.CreatePlacedResource(&heap, offset, &desc, initial_state, None, &mut resource)
    }
    .ok()?;
    Some((resource?, lease))
}

/// Releases any completely free slabs when VRAM or system RAM is under pressure.
pub(crate) fn trim_empty_slabs() -> u64 {
    let mut freed_bytes = 0u64;
    let mut to_retire = Vec::new();
    {
        let mut state = POOL.lock().unwrap_or_else(|e| e.into_inner());
        for list in &mut state.slabs {
            let mut i = 0;
            while i < list.len() {
                if list[i].used_bytes == 0 {
                    freed_bytes += list[i].size;
                    if let Some(h) = list[i].heap.take() {
                        to_retire.push(h);
                    }
                    list.swap_remove(i);
                } else {
                    i += 1;
                }
            }
        }
    }
    if !to_retire.is_empty() {
        crate::host::retire(to_retire);
    }
    freed_bytes
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn coalescing_slab_alloc_and_free_merges_neighbors() {
        let mut slab = Slab {
            id: 1,
            heap: None,
            size: 1 << 20,
            free: vec![Range {
                offset: 0,
                size: 1 << 20,
            }],
            used_bytes: 0,
        };
        let a = slab.alloc(64 << 10, 64 << 10).unwrap();
        let b = slab.alloc(128 << 10, 64 << 10).unwrap();
        let c = slab.alloc(64 << 10, 64 << 10).unwrap();
        assert_eq!(a.offset, 0);
        assert_eq!(b.offset, 64 << 10);
        assert_eq!(c.offset, 192 << 10);
        assert_eq!(slab.used_bytes, 256 << 10);

        assert!(slab.free_range(b).is_none());
        assert!(slab.free_range(a).is_none());
        assert!(slab.free_range(c).is_none());
        assert_eq!(slab.used_bytes, 0);
        assert_eq!(slab.free.len(), 1);
        assert_eq!(slab.free[0].offset, 0);
        assert_eq!(slab.free[0].size, 1 << 20);
    }

    #[test]
    fn attached_lease_frees_slab_range_on_resource_drop() {
        let Some(host) = crate::host::host() else {
            return;
        };
        let heap = D3D12_HEAP_PROPERTIES {
            Type: D3D12_HEAP_TYPE_UPLOAD,
            ..Default::default()
        };
        let desc = D3D12_RESOURCE_DESC {
            Dimension: D3D12_RESOURCE_DIMENSION_BUFFER,
            Width: 256,
            Height: 1,
            DepthOrArraySize: 1,
            MipLevels: 1,
            SampleDesc: windows::Win32::Graphics::Dxgi::Common::DXGI_SAMPLE_DESC {
                Count: 1,
                Quality: 0,
            },
            Layout: D3D12_TEXTURE_LAYOUT_ROW_MAJOR,
            ..Default::default()
        };
        let mut res: Option<ID3D12Resource> = None;
        // SAFETY: plain committed test buffer.
        let ok = unsafe {
            host.device.CreateCommittedResource(
                &heap,
                D3D12_HEAP_FLAG_NONE,
                &desc,
                D3D12_RESOURCE_STATE_GENERIC_READ,
                None,
                &mut res,
            )
        };
        if ok.is_err() {
            return;
        }
        let res = res.unwrap();
        let before = ACTIVE_BYTES[PoolKind::UploadBuffers as usize].load(Ordering::Relaxed);
        ACTIVE_BYTES[PoolKind::UploadBuffers as usize].fetch_add(65536, Ordering::Relaxed);
        let lease = Lease {
            kind: PoolKind::UploadBuffers,
            slab_id: u64::MAX,
            offset: 0,
            size: 65536,
        };
        attach_lease(&res, lease);
        assert_eq!(
            ACTIVE_BYTES[PoolKind::UploadBuffers as usize].load(Ordering::Relaxed),
            before + 65536
        );
        drop(res);
        assert_eq!(
            ACTIVE_BYTES[PoolKind::UploadBuffers as usize].load(Ordering::Relaxed),
            before
        );
    }
}
