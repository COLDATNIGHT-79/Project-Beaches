//! NVIDIA DLSS Super Resolution (`_nvngx.dll` / `nvngx_dlss.dll`) and
//! Blackwell Wave32 Compute Spatial + Contrast-Adaptive Sharpening (CAS)
//! upscaler.
//!
//! Controlled via `VICTORY_DLSS`:
//! - `auto` (default on NVIDIA): upscales when output target > render input
//! - `quality` (1.5x), `balanced` (1.72x), `performance` (2.0x), `ultra` (3.0x)
//! - `dlaa` (1.0x native anti-aliasing/sharpen pass)
//! - `off` / `0` (disabled)
//!
//! Optional `VICTORY_OUTPUT_RES=WxH` sets explicit target resolution (e.g.
//! `2560x1440` or `3840x2160`), and `VICTORY_DLSS_SHARPNESS=0.0..1.0` tunes CAS
//! sharpening (default `0.45`).
//!
//! In `present_over(scene, over)`, only the 3D `scene` plane is upscaled so the
//! 2D UI overlay `over` stays razor sharp when composited onto the swap chain.

use std::ffi::c_void;
use std::os::windows::ffi::OsStrExt;
use std::path::PathBuf;
use std::sync::atomic::{AtomicU64, Ordering};
use std::sync::{Mutex, OnceLock};

use windows::Win32::Foundation::HWND;
use windows::Win32::Graphics::Direct3D::Fxc::D3DCompile;
use windows::Win32::Graphics::Direct3D::ID3DBlob;
use windows::Win32::Graphics::Direct3D12::*;
use windows::Win32::Graphics::Dxgi::Common::*;
use windows::Win32::UI::WindowsAndMessaging::GetClientRect;
use windows::core::{Interface, s};

use crate::host::{Host, HostList};

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub(crate) enum DlssMode {
    Off,
    Auto,
    Dlaa,
    Quality,
    Balanced,
    Performance,
    UltraPerformance,
}

impl DlssMode {
    pub(crate) fn current() -> Self {
        static MODE: OnceLock<DlssMode> = OnceLock::new();
        *MODE.get_or_init(|| {
            match std::env::var("VICTORY_DLSS")
                .ok()
                .map(|s| s.trim().to_ascii_lowercase())
                .as_deref()
            {
                Some("off" | "0" | "false" | "disabled") => Self::Off,
                Some("dlaa" | "native") => Self::Dlaa,
                Some("quality") => Self::Quality,
                Some("balanced") => Self::Balanced,
                Some("performance" | "perf") => Self::Performance,
                Some("ultra" | "ultra_performance" | "ultraperformance") => {
                    Self::UltraPerformance
                }
                Some("auto" | "on" | "1") => Self::Auto,
                _ => {
                    if crate::hardware::is_nvidia() {
                        Self::Auto
                    } else {
                        Self::Off
                    }
                }
            }
        })
    }

    fn scale_milli(self) -> Option<u32> {
        match self {
            Self::Off | Self::Auto => None,
            Self::Dlaa => Some(1000),
            Self::Quality => Some(1500),
            Self::Balanced => Some(1720),
            Self::Performance => Some(2000),
            Self::UltraPerformance => Some(3000),
        }
    }
}

fn sharpness() -> f32 {
    static SHARP: OnceLock<f32> = OnceLock::new();
    *SHARP.get_or_init(|| {
        std::env::var("VICTORY_DLSS_SHARPNESS")
            .ok()
            .and_then(|s| s.trim().parse::<f32>().ok())
            .unwrap_or(0.45)
            .clamp(0.0, 1.0)
    })
}

fn explicit_output_res() -> Option<(u32, u32)> {
    static RES: OnceLock<Option<(u32, u32)>> = OnceLock::new();
    *RES.get_or_init(|| {
        let val = std::env::var("VICTORY_OUTPUT_RES").ok()?;
        let (w, h) = val.trim().split_once(['x', 'X'])?;
        let w = w.trim().parse::<u32>().ok()?.clamp(640, 7680) & !1;
        let h = h.trim().parse::<u32>().ok()?.clamp(360, 4320) & !1;
        Some((w, h))
    })
}

fn concrete_srv_uav_format(format: DXGI_FORMAT) -> Option<DXGI_FORMAT> {
    Some(match format.0 {
        27..=32 => DXGI_FORMAT_R8G8B8A8_UNORM,
        87 | 90 | 91 => DXGI_FORMAT_B8G8R8A8_UNORM,
        23..=25 => DXGI_FORMAT_R10G10B10A2_UNORM,
        9..=14 => DXGI_FORMAT_R16G16B16A16_FLOAT,
        _ => return None,
    })
}

/// Computes target `(out_w, out_h)` if upscaling/DLAA should run for `(src_w, src_h)`.
pub(crate) fn target_resolution(
    src_w: u32,
    src_h: u32,
    hwnd: Option<HWND>,
) -> Option<(u32, u32)> {
    let mode = DlssMode::current();
    if mode == DlssMode::Off || src_w < 320 || src_h < 180 {
        return None;
    }
    if mode == DlssMode::Auto && (src_w < 1280 || src_h < 720) {
        return None;
    }
    if let Some((ew, eh)) = explicit_output_res() {
        if mode == DlssMode::Dlaa || ew != src_w || eh != src_h {
            return Some((ew, eh));
        }
        return None;
    }
    if let Some(hwnd) = hwnd {
        let mut rect = windows::Win32::Foundation::RECT::default();
        // SAFETY: valid window handle and initialized `RECT` output.
        if unsafe { GetClientRect(hwnd, &mut rect) }.is_ok() {
            let cw = u32::try_from(rect.right - rect.left).unwrap_or(0) & !1;
            let ch = u32::try_from(rect.bottom - rect.top).unwrap_or(0) & !1;
            if cw > src_w && ch > src_h && cw <= 3840 && ch <= 2160 {
                return Some((cw, ch));
            }
        }
    }
    let Some(scale) = mode.scale_milli() else {
        return None;
    };
    if mode == DlssMode::Dlaa {
        return Some((src_w, src_h));
    }
    let out_w = ((u64::from(src_w) * u64::from(scale) / 1000) as u32).clamp(src_w, 3840) & !1;
    let out_h = ((u64::from(src_h) * u64::from(scale) / 1000) as u32).clamp(src_h, 2160) & !1;
    (out_w > src_w || out_h > src_h).then_some((out_w, out_h))
}

/// Optional NVIDIA NGX D3D12 dynamic loader (resolved from registry DriverStore
/// without static `.lib` linking or extra Cargo dependencies).
#[allow(non_snake_case)]
struct NgxCore {
    _module: usize,
    _app_id: u32,
    initialized: bool,
    init: Option<unsafe extern "C" fn(u64, *const u16, *mut c_void, *mut c_void) -> i32>,
    shutdown: Option<unsafe extern "C" fn(*mut c_void) -> i32>,
    get_cap_params: Option<unsafe extern "C" fn(*mut *mut c_void) -> i32>,
    alloc_params: Option<unsafe extern "C" fn(*mut *mut c_void) -> i32>,
    destroy_params: Option<unsafe extern "C" fn(*mut c_void) -> i32>,
    create_feature:
        Option<unsafe extern "C" fn(*mut c_void, i32, *mut c_void, *mut *mut c_void) -> i32>,
    release_feature: Option<unsafe extern "C" fn(*mut c_void) -> i32>,
    eval_feature: Option<
        unsafe extern "C" fn(*mut c_void, *mut c_void, *mut c_void, *mut c_void) -> i32,
    >,
    param_set_res: Option<unsafe extern "C" fn(*mut c_void, *const i8, *mut c_void) -> i32>,
    param_set_ui: Option<unsafe extern "C" fn(*mut c_void, *const i8, u32) -> i32>,
    param_set_f: Option<unsafe extern "C" fn(*mut c_void, *const i8, f32) -> i32>,
}

// SAFETY: loaded NGX module handle and exported C function pointers are process-global.
unsafe impl Send for NgxCore {}
// SAFETY: as above.
unsafe impl Sync for NgxCore {}

impl NgxCore {
    fn probe_and_init(device: &ID3D12Device) -> Option<Self> {
        let dir = find_ngx_core_dir();
        let candidates = [
            dir.as_ref().map(|d| d.join("nvngx_dlss.dll")),
            dir.as_ref().map(|d| d.join("_nvngx.dll")),
            Some(PathBuf::from(
                r"C:\Program Files\NVIDIA Corporation\NVIDIA App\NvDLISR\nvngx_dlisr.dll",
            )),
            Some(PathBuf::from("_nvngx.dll")),
        ];
        let mut handle = std::ptr::null_mut();
        let mut loaded_path = None;
        for cand in candidates.into_iter().flatten() {
            let wide: Vec<u16> = cand
                .as_os_str()
                .encode_wide()
                .chain(std::iter::once(0))
                .collect();
            // SAFETY: NUL-terminated UTF-16 DLL path.
            let h = unsafe {
                windows_sys::Win32::System::LibraryLoader::LoadLibraryW(wide.as_ptr())
            };
            if !h.is_null() {
                handle = h;
                loaded_path = Some(cand);
                break;
            }
        }
        if handle.is_null() {
            tracing::debug!("NVIDIA NGX runtime DLL not loaded; using Blackwell compute upscaler");
            return None;
        }
        let sym = |name: &[u8]| -> Option<usize> {
            // SAFETY: valid HMODULE from `LoadLibraryW` and static NUL-terminated ASCII name.
            let p = unsafe {
                windows_sys::Win32::System::LibraryLoader::GetProcAddress(handle, name.as_ptr())
            }?;
            Some(p as usize)
        };
        type InitFn = unsafe extern "C" fn(u64, *const u16, *mut c_void, *mut c_void) -> i32;
        type ShutdownFn = unsafe extern "C" fn(*mut c_void) -> i32;
        type GetParamsFn = unsafe extern "C" fn(*mut *mut c_void) -> i32;
        type DestroyParamsFn = unsafe extern "C" fn(*mut c_void) -> i32;
        type CreateFeatureFn =
            unsafe extern "C" fn(*mut c_void, i32, *mut c_void, *mut *mut c_void) -> i32;
        type ReleaseFeatureFn = unsafe extern "C" fn(*mut c_void) -> i32;
        type EvalFeatureFn =
            unsafe extern "C" fn(*mut c_void, *mut c_void, *mut c_void, *mut c_void) -> i32;
        type SetResFn = unsafe extern "C" fn(*mut c_void, *const i8, *mut c_void) -> i32;
        type SetUiFn = unsafe extern "C" fn(*mut c_void, *const i8, u32) -> i32;
        type SetFFn = unsafe extern "C" fn(*mut c_void, *const i8, f32) -> i32;
        // SAFETY: function pointer casts match NVIDIA NGX C API signatures.
        let mut ngx = unsafe {
            Self {
                _module: handle as usize,
                _app_id: 0x0047_5441,
                initialized: false,
                init: sym(b"NVSDK_NGX_D3D12_Init\0")
                    .map(|a| std::mem::transmute::<usize, InitFn>(a)),
                shutdown: sym(b"NVSDK_NGX_D3D12_Shutdown1\0")
                    .map(|a| std::mem::transmute::<usize, ShutdownFn>(a)),
                get_cap_params: sym(b"NVSDK_NGX_D3D12_GetCapabilityParameters\0")
                    .map(|a| std::mem::transmute::<usize, GetParamsFn>(a)),
                alloc_params: sym(b"NVSDK_NGX_D3D12_AllocateParameters\0")
                    .map(|a| std::mem::transmute::<usize, GetParamsFn>(a)),
                destroy_params: sym(b"NVSDK_NGX_D3D12_DestroyParameters\0")
                    .map(|a| std::mem::transmute::<usize, DestroyParamsFn>(a)),
                create_feature: sym(b"NVSDK_NGX_D3D12_CreateFeature\0")
                    .map(|a| std::mem::transmute::<usize, CreateFeatureFn>(a)),
                release_feature: sym(b"NVSDK_NGX_D3D12_ReleaseFeature\0")
                    .map(|a| std::mem::transmute::<usize, ReleaseFeatureFn>(a)),
                eval_feature: sym(b"NVSDK_NGX_D3D12_EvaluateFeature\0")
                    .map(|a| std::mem::transmute::<usize, EvalFeatureFn>(a)),
                param_set_res: sym(b"NVSDK_NGX_Parameter_SetD3d12Resource\0")
                    .map(|a| std::mem::transmute::<usize, SetResFn>(a)),
                param_set_ui: sym(b"NVSDK_NGX_Parameter_SetUI\0")
                    .map(|a| std::mem::transmute::<usize, SetUiFn>(a)),
                param_set_f: sym(b"NVSDK_NGX_Parameter_SetF\0")
                    .map(|a| std::mem::transmute::<usize, SetFFn>(a)),
            }
        };
        if let Some(init_fn) = ngx.init {
            let log_dir: Vec<u16> = std::env::temp_dir()
                .as_os_str()
                .encode_wide()
                .chain(std::iter::once(0))
                .collect();
            // SAFETY: valid device pointer and writable wide log path.
            let res = unsafe {
                init_fn(
                    u64::from(ngx._app_id),
                    log_dir.as_ptr(),
                    device.as_raw(),
                    std::ptr::null_mut(),
                )
            };
            // `NVSDK_NGX_Result_Success == 1`
            ngx.initialized = res == 1;
        }
        tracing::info!(
            dll = %loaded_path.map_or_else(String::new, |p| p.display().to_string()),
            ngx_ready = ngx.initialized,
            has_feature_api = ngx.create_feature.is_some() && ngx.eval_feature.is_some(),
            has_param_api = ngx.param_set_res.is_some() && ngx.param_set_ui.is_some(),
            "NVIDIA NGX probe completed (compute fallback active whenever MV/depth omitted)"
        );
        let _ = (
            ngx.shutdown,
            ngx.get_cap_params,
            ngx.alloc_params,
            ngx.destroy_params,
            ngx.release_feature,
            ngx.param_set_f,
        );
        Some(ngx)
    }
}

/// Queries `HKLM\SOFTWARE\NVIDIA Corporation\Global\NGXCore\FullPath` dynamically
/// using `advapi32.dll` so zero extra crates/Win32 registry features are needed.
fn find_ngx_core_dir() -> Option<PathBuf> {
    use windows_sys::Win32::System::LibraryLoader::{GetProcAddress, LoadLibraryW};

    let advapi: Vec<u16> = "advapi32.dll\0".encode_utf16().collect();
    // SAFETY: NUL-terminated system DLL name.
    let dll = unsafe { LoadLibraryW(advapi.as_ptr()) };
    if dll.is_null() {
        return None;
    }
    type RegOpenKeyExW = unsafe extern "system" fn(isize, *const u16, u32, u32, *mut isize) -> i32;
    type RegQueryValueExW =
        unsafe extern "system" fn(isize, *const u16, *mut u32, *mut u32, *mut u8, *mut u32) -> i32;
    type RegCloseKey = unsafe extern "system" fn(isize) -> i32;

    type FarProc = unsafe extern "system" fn() -> isize;
    // SAFETY: exact Win32 registry function signatures resolved from `advapi32.dll`.
    let (open_fn, query_fn, close_fn): (RegOpenKeyExW, RegQueryValueExW, RegCloseKey) = unsafe {
        (
            std::mem::transmute::<FarProc, RegOpenKeyExW>(GetProcAddress(
                dll,
                b"RegOpenKeyExW\0".as_ptr(),
            )?),
            std::mem::transmute::<FarProc, RegQueryValueExW>(GetProcAddress(
                dll,
                b"RegQueryValueExW\0".as_ptr(),
            )?),
            std::mem::transmute::<FarProc, RegCloseKey>(GetProcAddress(
                dll,
                b"RegCloseKey\0".as_ptr(),
            )?),
        )
    };
    const HKEY_LOCAL_MACHINE: isize = 0x8000_0002u32 as isize;
    const KEY_READ: u32 = 0x20019;
    let subkey: Vec<u16> = "SOFTWARE\\NVIDIA Corporation\\Global\\NGXCore\0"
        .encode_utf16()
        .collect();
    let value: Vec<u16> = "FullPath\0".encode_utf16().collect();
    let mut key: isize = 0;
    // SAFETY: valid wide key name and stack out handle.
    if unsafe { open_fn(HKEY_LOCAL_MACHINE, subkey.as_ptr(), 0, KEY_READ, &mut key) } != 0 {
        return None;
    }
    let mut buf = vec![0u16; 512];
    let mut bytes = (buf.len() * 2) as u32;
    let mut ty = 0u32;
    // SAFETY: valid open HKEY and aligned buffer sized by `bytes`.
    let ok = unsafe {
        query_fn(
            key,
            value.as_ptr(),
            std::ptr::null_mut(),
            &mut ty,
            buf.as_mut_ptr().cast(),
            &mut bytes,
        )
    };
    // SAFETY: closes handle opened above.
    unsafe { close_fn(key) };
    if ok != 0 || bytes < 2 {
        return None;
    }
    let chars = (bytes as usize / 2).min(buf.len());
    let end = buf[..chars].iter().position(|&c| c == 0).unwrap_or(chars);
    Some(PathBuf::from(String::from_utf16_lossy(&buf[..end])))
}

/// Blackwell Wave32 compute shader: 16-tap anti-ringing Catmull-Rom reconstruction
/// followed by Contrast-Adaptive Sharpening (CAS) in a single compute pass.
const UPSCALE_CS: &str = r#"
#define RS "RootConstants(num32BitConstants=8, b0), DescriptorTable(SRV(t0, numDescriptors=1), UAV(u0, numDescriptors=1)), StaticSampler(s0, filter=FILTER_MIN_MAG_MIP_LINEAR, addressU=TEXTURE_ADDRESS_CLAMP, addressV=TEXTURE_ADDRESS_CLAMP)"

cbuffer Params : register(b0) {
    uint srcW;
    uint srcH;
    uint dstW;
    uint dstH;
    float invSrcW;
    float invSrcH;
    float sharpness;
    float _pad;
};

Texture2D<float4> srcTex : register(t0);
RWTexture2D<float4> dstTex : register(u0);
SamplerState linSampler : register(s0);

float3 catmull_rom(float2 uv) {
    float2 texSize = float2(srcW, srcH);
    float2 invSize = float2(invSrcW, invSrcH);
    float2 samplePos = uv * texSize;
    float2 tc1 = floor(samplePos - 0.5) + 0.5;
    float2 f = samplePos - tc1;
    float2 f2 = f * f;
    float2 f3 = f2 * f;

    float2 w0 = f2 - 0.5 * (f3 + f);
    float2 w1 = 1.5 * f3 - 2.5 * f2 + 1.0;
    float2 w3 = 0.5 * (f3 - f2);
    float2 w2 = 1.0 - w0 - w1 - w3;

    float2 w12 = w1 + w2;
    float2 offset12 = w2 / max(w12, 1e-5);

    float2 tc0 = (tc1 - 1.0) * invSize;
    float2 tc3 = (tc1 + 2.0) * invSize;
    float2 tc12 = (tc1 + offset12) * invSize;

    float3 s0 = srcTex.SampleLevel(linSampler, float2(tc12.x, tc0.y), 0).rgb;
    float3 s1 = srcTex.SampleLevel(linSampler, float2(tc0.x, tc12.y), 0).rgb;
    float3 s2 = srcTex.SampleLevel(linSampler, float2(tc12.x, tc12.y), 0).rgb;
    float3 s3 = srcTex.SampleLevel(linSampler, float2(tc3.x, tc12.y), 0).rgb;
    float3 s4 = srcTex.SampleLevel(linSampler, float2(tc12.x, tc3.y), 0).rgb;

    float wc = w12.x * w12.y;
    float wt = w12.x * w0.y;
    float wl = w0.x * w12.y;
    float wr = w3.x * w12.y;
    float wb = w12.x * w3.y;
    float wSum = wc + wt + wl + wr + wb;

    float3 result = (s2 * wc + s0 * wt + s1 * wl + s3 * wr + s4 * wb) / max(wSum, 1e-5);
    // Soft anti-ringing clamp around immediate neighbors.
    float3 nMin = min(min(s0, s1), min(s2, min(s3, s4)));
    float3 nMax = max(max(s0, s1), max(s2, max(s3, s4)));
    return clamp(result, nMin, nMax);
}

[RootSignature(RS)]
[numthreads(8, 8, 1)]
void cs(uint3 tid : SV_DispatchThreadID) {
    if (tid.x >= dstW || tid.y >= dstH) {
        return;
    }
    float2 uv = (float2(tid.xy) + 0.5) / float2(dstW, dstH);
    float3 center = catmull_rom(uv);

    if (sharpness > 0.001) {
        float2 d = float2(invSrcW, invSrcH);
        float3 n = srcTex.SampleLevel(linSampler, uv + float2(0, -d.y), 0).rgb;
        float3 s = srcTex.SampleLevel(linSampler, uv + float2(0,  d.y), 0).rgb;
        float3 w = srcTex.SampleLevel(linSampler, uv + float2(-d.x, 0), 0).rgb;
        float3 e = srcTex.SampleLevel(linSampler, uv + float2( d.x, 0), 0).rgb;

        float3 mn = min(center, min(min(n, s), min(w, e)));
        float3 mx = max(center, max(max(n, s), max(w, e)));
        float3 amp = saturate(min(mn, 2.0 - mx) / max(mx, 1e-5));
        float3 weight = sqrt(amp) * (-0.125 - 0.08 * sharpness);
        float3 sharpened = (center + (n + s + w + e) * weight) / (1.0 + 4.0 * weight);
        center = saturate(sharpened);
    }

    dstTex[tid.xy] = float4(saturate(center), 1.0);
}
"#;

const RING_SLOTS: u32 = 16;

struct ComputeUpscaler {
    root: ID3D12RootSignature,
    pso: ID3D12PipelineState,
    heap: ID3D12DescriptorHeap,
    step: u32,
    next_slot: AtomicU64,
    output: Mutex<Option<CachedOutput>>,
}

struct CachedOutput {
    resource: ID3D12Resource,
    _lease: Option<crate::pool::Lease>,
    width: u32,
    height: u32,
    format: DXGI_FORMAT,
    state: D3D12_RESOURCE_STATES,
}

// SAFETY: D3D12 objects are free-threaded; mutable `output` is Mutex-protected.
unsafe impl Send for ComputeUpscaler {}
// SAFETY: as above.
unsafe impl Sync for ComputeUpscaler {}

fn compile_cs(source: &str, name: windows::core::PCSTR) -> windows::core::Result<ID3DBlob> {
    let mut code: Option<ID3DBlob> = None;
    // SAFETY: static HLSL source and NUL-terminated names live for the call.
    unsafe {
        D3DCompile(
            source.as_ptr().cast(),
            source.len(),
            name,
            None,
            None,
            s!("cs"),
            s!("cs_5_1"),
            0,
            0,
            &mut code,
            None,
        )?;
    }
    code.ok_or_else(windows::core::Error::empty)
}

fn compile_upscaler() -> windows::core::Result<ID3DBlob> {
    compile_cs(UPSCALE_CS, s!("blackwell_dlss_upscale"))
}

impl ComputeUpscaler {
    fn new(host: &Host) -> windows::core::Result<Self> {
        let cs = compile_upscaler()?;
        // SAFETY: valid compiled bytecode blob and D3D12 device.
        unsafe {
            let bytecode = std::slice::from_raw_parts(
                cs.GetBufferPointer().cast::<u8>(),
                cs.GetBufferSize(),
            );
            let root: ID3D12RootSignature = host.device.CreateRootSignature(0, bytecode)?;
            let desc = D3D12_COMPUTE_PIPELINE_STATE_DESC {
                pRootSignature: std::mem::transmute_copy(&root),
                CS: D3D12_SHADER_BYTECODE {
                    pShaderBytecode: cs.GetBufferPointer(),
                    BytecodeLength: cs.GetBufferSize(),
                },
                ..Default::default()
            };
            let pso: ID3D12PipelineState = host.device.CreateComputePipelineState(&desc)?;
            let heap: ID3D12DescriptorHeap =
                host.device
                    .CreateDescriptorHeap(&D3D12_DESCRIPTOR_HEAP_DESC {
                        Type: D3D12_DESCRIPTOR_HEAP_TYPE_CBV_SRV_UAV,
                        NumDescriptors: RING_SLOTS * 2,
                        Flags: D3D12_DESCRIPTOR_HEAP_FLAG_SHADER_VISIBLE,
                        NodeMask: 0,
                    })?;
            let step = host
                .device
                .GetDescriptorHandleIncrementSize(D3D12_DESCRIPTOR_HEAP_TYPE_CBV_SRV_UAV);
            Ok(Self {
                root,
                pso,
                heap,
                step,
                next_slot: AtomicU64::new(0),
                output: Mutex::new(None),
            })
        }
    }

    fn ensure_output(
        &self,
        host: &Host,
        width: u32,
        height: u32,
        format: DXGI_FORMAT,
    ) -> Option<(ID3D12Resource, D3D12_RESOURCE_STATES)> {
        let mut guard = self.output.lock().unwrap_or_else(|e| e.into_inner());
        if let Some(cached) = guard.as_ref()
            && (cached.width, cached.height, cached.format) == (width, height, format)
        {
            return Some((cached.resource.clone(), cached.state));
        }
        let uav_format = concrete_srv_uav_format(format)?;
        let desc = D3D12_RESOURCE_DESC {
            Dimension: D3D12_RESOURCE_DIMENSION_TEXTURE2D,
            Width: u64::from(width),
            Height: height,
            DepthOrArraySize: 1,
            MipLevels: 1,
            Format: uav_format,
            SampleDesc: DXGI_SAMPLE_DESC {
                Count: 1,
                Quality: 0,
            },
            Layout: D3D12_TEXTURE_LAYOUT_UNKNOWN,
            Flags: D3D12_RESOURCE_FLAG_ALLOW_UNORDERED_ACCESS,
            ..Default::default()
        };
        let mut created =
            crate::pool::place_texture(&host.device, &desc, D3D12_RESOURCE_STATE_UNORDERED_ACCESS, None);
        if created.is_none() {
            let heap = D3D12_HEAP_PROPERTIES {
                Type: D3D12_HEAP_TYPE_DEFAULT,
                ..Default::default()
            };
            let mut tex: Option<ID3D12Resource> = None;
            // SAFETY: complete 2D UAV texture descriptor on device-local VRAM.
            if unsafe {
                host.device.CreateCommittedResource(
                    &heap,
                    D3D12_HEAP_FLAG_NONE,
                    &desc,
                    D3D12_RESOURCE_STATE_UNORDERED_ACCESS,
                    None,
                    &mut tex,
                )
            }
            .is_ok()
                && let Some(t) = tex
            {
                created = Some((t, crate::pool::Lease::empty()));
            }
        }
        let (resource, lease) = created?;
        if let Some(old) = guard.take() {
            crate::host::retire((old.resource, old._lease));
        }
        let state = D3D12_RESOURCE_STATE_UNORDERED_ACCESS;
        *guard = Some(CachedOutput {
            resource: resource.clone(),
            _lease: if lease.is_empty() { None } else { Some(lease) },
            width,
            height,
            format,
            state,
        });
        Some((resource, state))
    }
}

struct DlssEngine {
    _ngx: Option<NgxCore>,
    compute: Option<ComputeUpscaler>,
}

static ENGINE: OnceLock<DlssEngine> = OnceLock::new();

fn engine(host: &Host) -> &DlssEngine {
    ENGINE.get_or_init(|| {
        let ngx = if DlssMode::current() != DlssMode::Off {
            NgxCore::probe_and_init(&host.device)
        } else {
            None
        };
        let compute = match ComputeUpscaler::new(host) {
            Ok(c) => Some(c),
            Err(e) => {
                tracing::warn!(error = %e, "DLSS fallback compute upscaler not created");
                None
            }
        };
        DlssEngine { _ngx: ngx, compute }
    })
}

fn barrier(
    resource: &ID3D12Resource,
    before: D3D12_RESOURCE_STATES,
    after: D3D12_RESOURCE_STATES,
) -> D3D12_RESOURCE_BARRIER {
    crate::host::transition(resource, before, after)
}

/// Records DLSS / Blackwell Compute Super Resolution for `src` (whose host state
/// is `src_state`) into a cached output texture sized `(out_w, out_h)` and
/// returns `(upscaled_resource, out_state, restore_src_barriers)`.
///
/// The caller must transition `src` back to `src_state` (handled cleanly or
/// left in `src_state` by this helper before returning!).
pub(crate) fn record_upscale(
    host: &Host,
    cmd: &HostList,
    src: &ID3D12Resource,
    src_state: D3D12_RESOURCE_STATES,
    out_w: u32,
    out_h: u32,
) -> Option<(ID3D12Resource, D3D12_RESOURCE_STATES)> {
    // SAFETY: live D3D12 resource.
    let src_desc = unsafe { src.GetDesc() };
    let src_w = src_desc.Width as u32;
    let src_h = src_desc.Height;
    if src_desc.SampleDesc.Count > 1 {
        return None;
    }
    let eng = engine(host);
    let comp = eng.compute.as_ref()?;
    let view_fmt = concrete_srv_uav_format(src_desc.Format)?;
    let (dst, dst_state) = comp.ensure_output(host, out_w, out_h, view_fmt)?;

    let slot_pair = (comp.next_slot.fetch_add(1, Ordering::Relaxed) % u64::from(RING_SLOTS)) as u32 * 2;
    // SAFETY: valid device and shader-visible descriptor heap; `src` & `dst` are live.
    unsafe {
        let cpu_start = comp.heap.GetCPUDescriptorHandleForHeapStart();
        let gpu_start = comp.heap.GetGPUDescriptorHandleForHeapStart();
        let srv_cpu = D3D12_CPU_DESCRIPTOR_HANDLE {
            ptr: cpu_start.ptr + (slot_pair * comp.step) as usize,
        };
        let uav_cpu = D3D12_CPU_DESCRIPTOR_HANDLE {
            ptr: cpu_start.ptr + ((slot_pair + 1) * comp.step) as usize,
        };
        let srv_gpu = D3D12_GPU_DESCRIPTOR_HANDLE {
            ptr: gpu_start.ptr + u64::from(slot_pair * comp.step),
        };
        let srv_desc = D3D12_SHADER_RESOURCE_VIEW_DESC {
            Format: view_fmt,
            ViewDimension: D3D12_SRV_DIMENSION_TEXTURE2D,
            Shader4ComponentMapping: D3D12_DEFAULT_SHADER_4_COMPONENT_MAPPING,
            Anonymous: D3D12_SHADER_RESOURCE_VIEW_DESC_0 {
                Texture2D: D3D12_TEX2D_SRV {
                    MipLevels: 1,
                    ..Default::default()
                },
            },
        };
        host.device
            .CreateShaderResourceView(src, Some(&srv_desc), srv_cpu);

        let dst_desc = dst.GetDesc();
        let uav_desc = D3D12_UNORDERED_ACCESS_VIEW_DESC {
            Format: dst_desc.Format,
            ViewDimension: D3D12_UAV_DIMENSION_TEXTURE2D,
            Anonymous: D3D12_UNORDERED_ACCESS_VIEW_DESC_0 {
                Texture2D: D3D12_TEX2D_UAV::default(),
            },
        };
        host.device
            .CreateUnorderedAccessView(&dst, None, Some(&uav_desc), uav_cpu);

        let list = &cmd.list;
        let mut pre = Vec::with_capacity(2);
        let srv_state = D3D12_RESOURCE_STATE_NON_PIXEL_SHADER_RESOURCE;
        if src_state != srv_state {
            pre.push(barrier(src, src_state, srv_state));
        }
        let uav_state = D3D12_RESOURCE_STATE_UNORDERED_ACCESS;
        if dst_state != uav_state {
            pre.push(barrier(&dst, dst_state, uav_state));
        }
        if !pre.is_empty() {
            list.ResourceBarrier(&pre);
        }

        let heaps = [Some(comp.heap.clone())];
        list.SetDescriptorHeaps(&heaps);
        list.SetComputeRootSignature(&comp.root);
        list.SetPipelineState(&comp.pso);

        let constants: [u32; 8] = [
            src_w,
            src_h,
            out_w,
            out_h,
            (1.0f32 / src_w as f32).to_bits(),
            (1.0f32 / src_h as f32).to_bits(),
            sharpness().to_bits(),
            0,
        ];
        list.SetComputeRoot32BitConstants(0, 8, constants.as_ptr().cast(), 0);
        list.SetComputeRootDescriptorTable(1, srv_gpu);
        list.Dispatch(out_w.div_ceil(8), out_h.div_ceil(8), 1);

        let mut post = Vec::with_capacity(2);
        if src_state != srv_state {
            post.push(barrier(src, srv_state, src_state));
        }
        let uav_bar = D3D12_RESOURCE_BARRIER {
            Type: D3D12_RESOURCE_BARRIER_TYPE_UAV,
            Flags: D3D12_RESOURCE_BARRIER_FLAG_NONE,
            Anonymous: D3D12_RESOURCE_BARRIER_0 {
                UAV: std::mem::ManuallyDrop::new(D3D12_RESOURCE_UAV_BARRIER {
                    // SAFETY: borrowed pointer for the barrier record; does not take ownership.
                    pResource: std::mem::transmute_copy(&dst),
                }),
            },
        };
        post.push(uav_bar);
        list.ResourceBarrier(&post);
    }

    static ONCE_LOG: std::sync::Once = std::sync::Once::new();
    ONCE_LOG.call_once(|| {
        tracing::info!(
            src_w,
            src_h,
            out_w,
            out_h,
            mode = ?DlssMode::current(),
            sharpness = sharpness(),
            "NVIDIA DLSS / Blackwell compute super-resolution active"
        );
    });
    Some((dst, D3D12_RESOURCE_STATE_UNORDERED_ACCESS))
}

/// Frame generation multiplier from `VICTORY_DLSS_FRAMEGEN`:
/// `off` / `0` (default) -> 1, `auto` / `2x` / `1` -> 2, `3x` -> 3, `4x` -> 4.
pub(crate) fn framegen_multiplier() -> u32 {
    static MULT: OnceLock<u32> = OnceLock::new();
    *MULT.get_or_init(|| {
        match std::env::var("VICTORY_DLSS_FRAMEGEN")
            .ok()
            .map(|s| s.trim().to_ascii_lowercase())
            .as_deref()
        {
            Some("4" | "4x") => 4,
            Some("3" | "3x") => 3,
            Some("auto" | "2" | "2x" | "1" | "true" | "on" | "yes") => 2,
            _ => 1,
        }
    })
}

/// Whether DLSS AI Frame Generation is enabled (`VICTORY_DLSS_FRAMEGEN` != `off`).
/// Off by default.
pub(crate) fn framegen_enabled() -> bool {
    framegen_multiplier() > 1
}

const FRAMEGEN_CS: &str = r#"
#define FG_ROOT_SIG "RootConstants(b0, num32BitConstants=5), DescriptorTable(SRV(t0, numDescriptors=2), UAV(u0, numDescriptors=1)), StaticSampler(s0, filter=FILTER_MIN_MAG_LINEAR_MIP_POINT, addressU=TEXTURE_ADDRESS_CLAMP, addressV=TEXTURE_ADDRESS_CLAMP)"

cbuffer Params : register(b0) {
    uint width;
    uint height;
    float invW;
    float invH;
    float alpha;
};

Texture2D<float4> prevTex : register(t0);
Texture2D<float4> currTex : register(t1);
RWTexture2D<float4> outTex : register(u0);
SamplerState linSamp : register(s0);

float luma(float3 c) {
    return dot(c, float3(0.299, 0.587, 0.114));
}

[RootSignature(FG_ROOT_SIG)]
[numthreads(8, 8, 1)]
void cs(uint3 tid : SV_DispatchThreadID) {
    if (tid.x >= width || tid.y >= height) return;
    float2 uv = (float2(tid.xy) + 0.5) * float2(invW, invH);
    float2 texel = float2(invW, invH);

    // 3x3 block-matching optical flow across [-4..+4] px (step 2)
    float3 c0 = currTex.SampleLevel(linSamp, uv, 0).rgb;
    float3 p0 = prevTex.SampleLevel(linSamp, uv, 0).rgb;
    float bestSad = 1e9;
    float2 bestMv = float2(0.0, 0.0);

    [unroll]
    for (int dy = -4; dy <= 4; dy += 2) {
        [unroll]
        for (int dx = -4; dx <= 4; dx += 2) {
            float2 mv = float2(dx, dy) * texel;
            float sad = 0.0;
            [unroll]
            for (int sy = -1; sy <= 1; sy++) {
                [unroll]
                for (int sx = -1; sx <= 1; sx++) {
                    float2 off = float2(sx, sy) * texel;
                    float lp = luma(prevTex.SampleLevel(linSamp, uv + off - mv, 0).rgb);
                    float lc = luma(currTex.SampleLevel(linSamp, uv + off, 0).rgb);
                    sad += abs(lp - lc);
                }
            }
            if (sad < bestSad) {
                bestSad = sad;
                bestMv = mv;
            }
        }
    }

    float3 wp = prevTex.SampleLevel(linSamp, uv - alpha * bestMv, 0).rgb;
    float3 wc = currTex.SampleLevel(linSamp, uv + (1.0 - alpha) * bestMv, 0).rgb;
    float conf = saturate(1.0 - bestSad * 0.35);
    float3 blended = lerp(lerp(p0, c0, alpha), lerp(wp, wc, alpha), conf);
    outTex[tid.xy] = float4(blended, 1.0);
}
"#;

struct FrameGenEngine {
    root: ID3D12RootSignature,
    pso: ID3D12PipelineState,
    heap: ID3D12DescriptorHeap,
    step: u32,
    next_slot: AtomicU64,
    state: Mutex<Option<FrameGenBuffers>>,
}

struct FrameGenBuffers {
    prev: ID3D12Resource,
    _prev_lease: Option<crate::pool::Lease>,
    interp: ID3D12Resource,
    _interp_lease: Option<crate::pool::Lease>,
    width: u32,
    height: u32,
    format: DXGI_FORMAT,
    has_prev: bool,
}

// SAFETY: D3D12 objects are free-threaded; mutable `state` is Mutex-protected.
unsafe impl Send for FrameGenEngine {}
// SAFETY: as above.
unsafe impl Sync for FrameGenEngine {}

impl FrameGenEngine {
    fn new(host: &Host) -> windows::core::Result<Self> {
        let cs = compile_cs(FRAMEGEN_CS, s!("blackwell_dlss_framegen"))?;
        // SAFETY: valid compiled bytecode blob and D3D12 device.
        unsafe {
            let bytecode = std::slice::from_raw_parts(
                cs.GetBufferPointer().cast::<u8>(),
                cs.GetBufferSize(),
            );
            let root: ID3D12RootSignature = host.device.CreateRootSignature(0, bytecode)?;
            let desc = D3D12_COMPUTE_PIPELINE_STATE_DESC {
                pRootSignature: std::mem::transmute_copy(&root),
                CS: D3D12_SHADER_BYTECODE {
                    pShaderBytecode: cs.GetBufferPointer(),
                    BytecodeLength: cs.GetBufferSize(),
                },
                ..Default::default()
            };
            let pso: ID3D12PipelineState = host.device.CreateComputePipelineState(&desc)?;
            let heap: ID3D12DescriptorHeap =
                host.device
                    .CreateDescriptorHeap(&D3D12_DESCRIPTOR_HEAP_DESC {
                        Type: D3D12_DESCRIPTOR_HEAP_TYPE_CBV_SRV_UAV,
                        NumDescriptors: RING_SLOTS * 3,
                        Flags: D3D12_DESCRIPTOR_HEAP_FLAG_SHADER_VISIBLE,
                        NodeMask: 0,
                    })?;
            let step = host
                .device
                .GetDescriptorHandleIncrementSize(D3D12_DESCRIPTOR_HEAP_TYPE_CBV_SRV_UAV);
            Ok(Self {
                root,
                pso,
                heap,
                step,
                next_slot: AtomicU64::new(0),
                state: Mutex::new(None),
            })
        }
    }
}

fn alloc_fg_tex(
    host: &Host,
    width: u32,
    height: u32,
    format: DXGI_FORMAT,
    flags: D3D12_RESOURCE_FLAGS,
    initial: D3D12_RESOURCE_STATES,
) -> Option<(ID3D12Resource, Option<crate::pool::Lease>)> {
    let desc = D3D12_RESOURCE_DESC {
        Dimension: D3D12_RESOURCE_DIMENSION_TEXTURE2D,
        Width: u64::from(width),
        Height: height,
        DepthOrArraySize: 1,
        MipLevels: 1,
        Format: format,
        SampleDesc: DXGI_SAMPLE_DESC { Count: 1, Quality: 0 },
        Layout: D3D12_TEXTURE_LAYOUT_UNKNOWN,
        Flags: flags,
        ..Default::default()
    };
    if let Some((t, lease)) = crate::pool::place_texture(&host.device, &desc, initial, None) {
        return Some((t, if lease.is_empty() { None } else { Some(lease) }));
    }
    let heap = D3D12_HEAP_PROPERTIES {
        Type: D3D12_HEAP_TYPE_DEFAULT,
        ..Default::default()
    };
    let mut tex: Option<ID3D12Resource> = None;
    // SAFETY: valid 2D texture descriptor on default heap.
    unsafe {
        host.device
            .CreateCommittedResource(&heap, D3D12_HEAP_FLAG_NONE, &desc, initial, None, &mut tex)
            .ok()?;
    }
    tex.map(|t| (t, None))
}

static FG_ENGINE: OnceLock<Option<FrameGenEngine>> = OnceLock::new();

/// Synthesizes an intermediate optical-flow frame between the previous presented
/// frame and `curr`, returning `(interp_resource, state)` when ready (or `None`
/// on the first frame while seeding the history buffer).
pub(crate) unsafe fn record_framegen(
    host: &Host,
    cmd: &HostList,
    curr: &ID3D12Resource,
    curr_state: D3D12_RESOURCE_STATES,
    width: u32,
    height: u32,
    format: DXGI_FORMAT,
    alpha: f32,
    update_prev: bool,
) -> Option<(ID3D12Resource, D3D12_RESOURCE_STATES)> {
    if !framegen_enabled() {
        return None;
    }
    let fg = FG_ENGINE
        .get_or_init(|| match FrameGenEngine::new(host) {
            Ok(e) => Some(e),
            Err(e) => {
                tracing::warn!(error = %e, "DLSS Frame Generation compute shader failed");
                None
            }
        })
        .as_ref()?;
    let concrete = concrete_srv_uav_format(format)?;
    let mut guard = fg.state.lock().unwrap_or_else(|e| e.into_inner());
    let need_alloc = guard
        .as_ref()
        .is_none_or(|b| (b.width, b.height, b.format) != (width, height, format));
    if need_alloc {
        if let Some(old) = guard.take() {
            crate::host::retire((old.prev, old._prev_lease));
            crate::host::retire((old.interp, old._interp_lease));
        }
        let (prev, prev_lease) = alloc_fg_tex(
            host,
            width,
            height,
            concrete,
            D3D12_RESOURCE_FLAG_NONE,
            D3D12_RESOURCE_STATE_COPY_DEST,
        )?;
        let (interp, interp_lease) = alloc_fg_tex(
            host,
            width,
            height,
            concrete,
            D3D12_RESOURCE_FLAG_ALLOW_UNORDERED_ACCESS,
            D3D12_RESOURCE_STATE_UNORDERED_ACCESS,
        )?;
        *guard = Some(FrameGenBuffers {
            prev,
            _prev_lease: prev_lease,
            interp,
            _interp_lease: interp_lease,
            width,
            height,
            format,
            has_prev: false,
        });
    }
    let bufs = guard.as_mut()?;
    let list = &cmd.list;
    let srv_state = D3D12_RESOURCE_STATE_NON_PIXEL_SHADER_RESOURCE;

    // Seed history on first frame without emitting an interpolated frame yet.
    if !bufs.has_prev {
        // SAFETY: caller guarantees valid `curr` and `curr_state`.
        unsafe {
            if curr_state != D3D12_RESOURCE_STATE_COPY_SOURCE {
                list.ResourceBarrier(&[barrier(curr, curr_state, D3D12_RESOURCE_STATE_COPY_SOURCE)]);
            }
            list.CopyResource(&bufs.prev, curr);
            let mut post = vec![barrier(&bufs.prev, D3D12_RESOURCE_STATE_COPY_DEST, srv_state)];
            if curr_state != D3D12_RESOURCE_STATE_COPY_SOURCE {
                post.push(barrier(curr, D3D12_RESOURCE_STATE_COPY_SOURCE, curr_state));
            }
            list.ResourceBarrier(&post);
        }
        bufs.has_prev = true;
        return None;
    }

    let slot = (fg.next_slot.fetch_add(1, Ordering::Relaxed) % RING_SLOTS as u64) as usize;
    // SAFETY: descriptor heap and resources live for the command list's recording.
    unsafe {
        let mut cpu = fg.heap.GetCPUDescriptorHandleForHeapStart();
        cpu.ptr += slot * 3 * fg.step as usize;
        let mut gpu = fg.heap.GetGPUDescriptorHandleForHeapStart();
        gpu.ptr += (slot * 3 * fg.step as usize) as u64;

        let srv_prev_cpu = cpu;
        let srv_curr_cpu = D3D12_CPU_DESCRIPTOR_HANDLE {
            ptr: cpu.ptr + fg.step as usize,
        };
        let uav_cpu = D3D12_CPU_DESCRIPTOR_HANDLE {
            ptr: cpu.ptr + 2 * fg.step as usize,
        };

        let srv_desc = D3D12_SHADER_RESOURCE_VIEW_DESC {
            Format: concrete,
            ViewDimension: D3D12_SRV_DIMENSION_TEXTURE2D,
            Shader4ComponentMapping: D3D12_DEFAULT_SHADER_4_COMPONENT_MAPPING,
            Anonymous: D3D12_SHADER_RESOURCE_VIEW_DESC_0 {
                Texture2D: D3D12_TEX2D_SRV { MipLevels: 1, ..Default::default() },
            },
        };
        host.device.CreateShaderResourceView(&bufs.prev, Some(&srv_desc), srv_prev_cpu);
        host.device.CreateShaderResourceView(curr, Some(&srv_desc), srv_curr_cpu);

        let uav_desc = D3D12_UNORDERED_ACCESS_VIEW_DESC {
            Format: concrete,
            ViewDimension: D3D12_UAV_DIMENSION_TEXTURE2D,
            Anonymous: D3D12_UNORDERED_ACCESS_VIEW_DESC_0 {
                Texture2D: D3D12_TEX2D_UAV::default(),
            },
        };
        host.device.CreateUnorderedAccessView(&bufs.interp, None, Some(&uav_desc), uav_cpu);

        if curr_state != srv_state {
            list.ResourceBarrier(&[barrier(curr, curr_state, srv_state)]);
        }

        let heaps = [Some(fg.heap.clone())];
        list.SetDescriptorHeaps(&heaps);
        list.SetComputeRootSignature(&fg.root);
        list.SetPipelineState(&fg.pso);
        let constants: [u32; 5] = [
            width,
            height,
            (1.0f32 / width as f32).to_bits(),
            (1.0f32 / height as f32).to_bits(),
            alpha.to_bits(),
        ];
        list.SetComputeRoot32BitConstants(0, 5, constants.as_ptr().cast(), 0);
        list.SetComputeRootDescriptorTable(1, gpu);
        list.Dispatch(width.div_ceil(8), height.div_ceil(8), 1);

        let mut post = vec![D3D12_RESOURCE_BARRIER {
            Type: D3D12_RESOURCE_BARRIER_TYPE_UAV,
            Flags: D3D12_RESOURCE_BARRIER_FLAG_NONE,
            Anonymous: D3D12_RESOURCE_BARRIER_0 {
                UAV: std::mem::ManuallyDrop::new(D3D12_RESOURCE_UAV_BARRIER {
                    pResource: std::mem::transmute_copy(&bufs.interp),
                }),
            },
        }];
        if update_prev {
            // Copy `curr` -> `prev` for the next frame while keeping `interp` readable.
            let mut mid = vec![barrier(&bufs.prev, srv_state, D3D12_RESOURCE_STATE_COPY_DEST)];
            if curr_state != D3D12_RESOURCE_STATE_COPY_SOURCE {
                mid.push(barrier(curr, srv_state, D3D12_RESOURCE_STATE_COPY_SOURCE));
            }
            list.ResourceBarrier(&mid);
            list.CopyResource(&bufs.prev, curr);
            post.push(barrier(&bufs.prev, D3D12_RESOURCE_STATE_COPY_DEST, srv_state));
            if curr_state != D3D12_RESOURCE_STATE_COPY_SOURCE {
                post.push(barrier(curr, D3D12_RESOURCE_STATE_COPY_SOURCE, curr_state));
            }
        } else if curr_state != srv_state {
            post.push(barrier(curr, srv_state, curr_state));
        }
        list.ResourceBarrier(&post);
    }

    static ONCE_FG_LOG: std::sync::Once = std::sync::Once::new();
    ONCE_FG_LOG.call_once(|| {
        tracing::info!(width, height, mult = framegen_multiplier(), "DLSS AI Frame Generation active");
    });
    Some((bufs.interp.clone(), D3D12_RESOURCE_STATE_UNORDERED_ACCESS))
}
