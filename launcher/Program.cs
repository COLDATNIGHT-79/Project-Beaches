using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace ProjectBeaches
{
    public class GameEntry
    {
        // Identity & Target (exclusive per profile)
        public string Id = "default";
        public string Name = "Select Executable";
        public string Subtitle = "NATIVE D3D12 COMPATIBILITY LAYER";
        public string ExePath = "";
        public string BackgroundPath = "";
        public string LogoPath = "";
        public string TitleArgs = "";
        public string ConsoleProfile = "series-s";
        public string UnimplementedMode = "trap";
        public bool StrictImports = false;
        public string CacheDir = "";
        public string DataDir = "";
        public int ConfigVersion = 41;
         public bool WaitResident = false;
        public bool ClearPipelines = false;
        public bool Precompile = false;
        public string WarmJobs = "";
        public bool WarmNoPipelines = false;

        // Legacy compatibility field for migrating older launcher-games.json
        public string Preset = "";

        // Display, Upscaling & Frame Rate
        public string OutputRes = "2560x1440";
        public string DisplayMode = "auto";
        public string DlssMode = "quality";
        public string DlssSharpness = "0.45";
        public string FrameGen = "3x";
        public string Fps = "0";
        public bool DebugHud = true;
        public bool Fullscreen = true;
        public bool FullscreenOpt = true;
        public bool MouseCapture = true;
        public bool ImeEnglish = true;
        public bool SkipBink = false;

        // Lighting, Ambient, AO & Ray Tracing
        public bool SsrEnabled = false;
        public bool AmbientOnce = true;
        public string AmbientLevel = "0.85";
        public string AmbientAir = "0.15";
        public string AmbientSpecular = "off";
        public bool AmbientSpecularAlpha = true;
        public string AmbientSky = "auto";
        public string AmbientReflect = "0.5";
        public string AmbientShade = "0.2,0.75";
        public string AmbientTint = "1.0,0.98,0.94";
        public bool EnableRays = false;
        public bool BvhQuarantine = false;

        // Memory, VRAM & Textures
        public string PcMemoryGb = "32";
        public bool CardBuffers = true;
        public string CardBuffersMinMb = "1";
        public string CardBuffersMb = "1024";
        public string CardWindowsMb = "1024";
        public string TextureBudgetMb = "";
        public string TextureRoomPercent = "72";
        public string TextureStageMb = "256";
        public string TextureStageMs = "16";
        public string TextureGateS = "120";
        public string EarlyTexturesMs = "12";
        public bool TextureNoWait = true;
        public string TextureSweep = "2";
        public string GpuUpload = "1";
        public bool InplaceMode = false;

        // Command Lists, Workers, DirectStorage & Shaders
        public string FillWorkers = "12";
        public string Workers = "";
        public string LateWaitLists = "256";
        public bool ParallelPreludes = true;
        public bool WideMerge = true;
        public bool WideRefresh = true;
        public bool IndirectWindow = true;
        public bool BindCache = true;
        public bool DeclareOnce = true;
        public bool CardRehashRuns = true;
        public bool JoinCopies = true;
        public string RelayMode = "2";
        public bool AsyncSubmit = true;
        public bool SyncGpu = false;
        public bool SweepEnabled = true;
        public string PipelineWaitMs = "120";
        public string PipelineGateS = "30";
        public string PipelineWorkers = "";
        public string DstorageStagingMb = "256";
        public bool ShaderOpt = true;
        public bool WaveWhy = false;
        public bool WaterLight = false;
        public bool EarlyDepth = true;
        public bool ThreadTicket = true;
        public bool RawViewClamp = true;

        // Diagnostics & Extra Environment Overrides
        public string LogFilter = "info";
        public bool MemProfile = false;
        public bool D3d12Debug = false;
        public bool D3d12Gbv = false;
        public bool D3d12Dred = false;
        public bool D3d12Warp = false;
        public bool GpuTiming = false;
        public string LeaveOut = "02384a60fda6f2d0,731a39171b568298";
        public string SkipPipelines = "";
        public string CustomEnvVars = "";
    }

    public class LauncherStore
    {
        public string SelectedId = "default";
        public List<GameEntry> Games = new List<GameEntry>();
    }

    public static class Program
    {
        private static string AppBaseDir;
        private static string ConfigDir;
        private static string BinDir;
        private static string StorePath;
        private static LauncherStore Store = new LauncherStore();
        private static bool IsLaunching = false;

        // UI refs
        private static Window MainWin;
        private static StackPanel RailGamesPanel;
        private static Grid PageHome, PageSettings, PageAddGame, PageLogs;
        private static Image ImgHeroBg, ImgGameLogo;
        private static StackPanel PanelTitleText, PanelInlineRename;
        private static TextBlock TxtTopTitle, TxtTopSub, TxtGameTitle, TxtGameSubtitle, TxtExeBadge, TxtHomeStatus, TxtSettingsGameBanner, TxtLogSubtitle, TxtLogBox;
        private static ProgressBar PrgPrecompile;
        private static TextBox TxtInlineRename;
        private static Button BtnPlay, BtnLocateHome, BtnWarmHome, BtnDeleteGame, BtnRenameHome, BtnDownloadSdkHome, BtnDownloadSdkSet;
        private static TextBlock TxtSdkStatusSet;
        private static Process ActiveRunningProc;
        private static Window OverlayWin;
        private static EventWaitHandle ActiveMenuOpenEvent;
        private static bool RestartRequested = false;
        private static bool SdkDownloadInFlight = false;

        [StructLayout(LayoutKind.Sequential)]
        private struct WINRECT { public int Left, Top, Right, Bottom; }

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hWnd, out WINRECT lpRect);

        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

        // Settings controls: Identity & Execution
        private static TextBox TxtSetName, TxtSetSubtitle, TxtSetExe, TxtSetTitleArgs, TxtSetBg, TxtSetLogo, TxtSetCacheDir, TxtSetDataDir;
        private static ComboBox CbConsole, CbUnimpl, CbWarmJobs;
        private static CheckBox ChkStrict, ChkClear, ChkWarm, ChkWarmNoPipelines;

        // Settings controls: Display & Upscaling
        private static ComboBox CbOutputRes, CbDisplayMode, CbDlssSharpness, CbFps, CbDlss, CbFrameGen;
        private static CheckBox ChkDebugHud, ChkFullscreen, ChkFullscreenOpt, ChkMouseCapture, ChkImeEnglish, ChkSkipBink;

        // Settings controls: Lighting & RT
        private static ComboBox CbAmbientLevel, CbAmbientAir, CbAmbientSpecular, CbAmbientShade;
        private static CheckBox ChkSsrEnabled, ChkAmbientOnce, ChkAmbientSpecularAlpha, ChkRays, ChkBvhQuarantine;

        // Settings controls: Memory & Textures
        private static ComboBox CbPcMemGb, CbCardMinMb, CbCardMb, CbCardWinMb, CbTexBudgetMb, CbTexRoomPct, CbTexStageMb, CbTexStageMs, CbTexGateS, CbEarlyTexMs, CbTexSweep, CbGpuUpload;
        private static CheckBox ChkCardBuffers, ChkTexNoWait, ChkInplace;

        // Settings controls: Pipeline & Synchronization
        private static ComboBox CbFillWorkers, CbWorkers, CbLateWaitLists, CbPipeWaitMs, CbPipeGateS, CbPipeWorkers, CbDstorageStagingMb, CbRelay;
        private static CheckBox ChkParallelPreludes, ChkWideMerge, ChkWideRefresh, ChkIndirectWindow, ChkBindCache, ChkDeclareOnce, ChkCardRehashRuns, ChkJoinCopies, ChkAsyncSubmit, ChkSyncGpu, ChkSweepEnabled, ChkShaderOpt, ChkWaveWhy, ChkWaterLight, ChkEarlyDepth, ChkThreadTicket, ChkRawViewClamp;

        // Settings controls: Diagnostics & Custom Env
        private static ComboBox CbLogFilter, CbLeaveOut, CbSkipPipelines;
        private static TextBox TxtCustomEnv;
        private static CheckBox ChkMemProfile, ChkD3dDebug, ChkD3dGbv, ChkD3dDred, ChkD3dWarp, ChkGpuTiming;

        // Add game controls
        private static TextBox TxtAddName, TxtAddSubtitle, TxtAddExe, TxtAddBg, TxtAddLogo;
        private static ComboBox CbAddConsole;

        [STAThread]
        public static void Main(string[] args)
        {
            AppBaseDir = AppDomain.CurrentDomain.BaseDirectory;
            ConfigDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "victory");
            BinDir = Path.Combine(ConfigDir, "bin");
            StorePath = Path.Combine(ConfigDir, "launcher-games.json");
            LoadStore();

            var app = new Application();
            MainWin = BuildWindow();
            RebuildRail();
            ApplyActiveGameToHome();
            RefreshLogPreview();
            app.Run(MainWin);
        }

        private static string GetDefaultCacheDir(GameEntry g)
        {
            if (string.Equals(g.Id, "default", StringComparison.OrdinalIgnoreCase))
            {
                return Path.Combine(ConfigDir, "cache");
            }
            string safe = Regex.Replace(g.Id ?? "profile", @"[^A-Za-z0-9._-]", "_");
            return Path.Combine(ConfigDir, "cache", safe);
        }

        private static string GetEffectiveCacheDir(GameEntry g)
        {
            return string.IsNullOrWhiteSpace(g.CacheDir) ? GetDefaultCacheDir(g) : g.CacheDir.Trim();
        }

        private static string GetDefaultDataDir(GameEntry g)
        {
            if (string.Equals(g.Id, "default", StringComparison.OrdinalIgnoreCase))
            {
                return Path.Combine(ConfigDir, "data");
            }
            string safe = Regex.Replace(g.Id ?? "profile", @"[^A-Za-z0-9._-]", "_");
            return Path.Combine(ConfigDir, "data", safe);
        }

        private static string GetEffectiveDataDir(GameEntry g)
        {
            return string.IsNullOrWhiteSpace(g.DataDir) ? GetDefaultDataDir(g) : g.DataDir.Trim();
        }

        private static string GetGameLogPath(GameEntry g)
        {
            if (string.Equals(g.Id, "default", StringComparison.OrdinalIgnoreCase))
            {
                return Path.Combine(ConfigDir, "logs", "runtime-latest.log");
            }
            string safe = Regex.Replace(g.Id ?? "profile", @"[^A-Za-z0-9._-]", "_");
            return Path.Combine(ConfigDir, "logs", safe + "-latest.log");
        }

        private static string GetGameMemCsvPath(GameEntry g)
        {
            string safe = Regex.Replace(g.Id ?? "profile", @"[^A-Za-z0-9._-]", "_");
            return Path.Combine(ConfigDir, "logs", safe + "-mem-profile.csv");
        }

        private static string DetectDefaultGameExe()
        {
            string cur = AppBaseDir;
            for (int i = 0; i < 6 && !string.IsNullOrEmpty(cur); i++)
            {
                string gamePathTxt = Path.Combine(cur, "target", "release", "game-path.txt");
                if (File.Exists(gamePathTxt))
                {
                    string cand = File.ReadAllText(gamePathTxt).Trim();
                    if (File.Exists(cand)) return cand;
                }
                var parent = Directory.GetParent(cur);
                cur = parent != null ? parent.FullName : null;
            }
            return "";
        }

        private static GameEntry CreateDefaultEntry()
        {
            string exe = DetectDefaultGameExe();
            var g = new GameEntry
            {
                Id = "default",
                Name = !string.IsNullOrEmpty(exe) ? Path.GetFileName(exe) : "Select Executable",
                Subtitle = "NATIVE D3D12 COMPATIBILITY LAYER",
                ExePath = exe,
                ConsoleProfile = "series-x"
            };
            g.CacheDir = GetDefaultCacheDir(g);
            g.DataDir = GetDefaultDataDir(g);
            return g;
        }

        private static bool IsDefaultPlaceholderName(string name, string oldExePath)
        {
            if (string.IsNullOrWhiteSpace(name)) return true;
            string n = name.Trim();
            if (string.Equals(n, "PROJECT BEACHES", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(n, "SELECT EXECUTABLE", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(n, "TARGET APPLICATION", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(n, "COMPATIBILITY PROFILE", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
            if (!string.IsNullOrEmpty(oldExePath))
            {
                string oldFile = Path.GetFileName(oldExePath);
                if (string.Equals(n, oldFile, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(n, Path.GetFileNameWithoutExtension(oldExePath), StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }

        private static void NormalizeGame(GameEntry g)
        {
            if (string.IsNullOrWhiteSpace(g.Id))
            {
                g.Id = "default";
            }
            if (IsDefaultPlaceholderName(g.Name, null))
            {
                g.Name = !string.IsNullOrEmpty(g.ExePath) ? Path.GetFileName(g.ExePath) : "Select Executable";
            }
            if (string.IsNullOrWhiteSpace(g.Subtitle))
            {
                g.Subtitle = "NATIVE D3D12 COMPATIBILITY LAYER";
            }
            if (string.IsNullOrWhiteSpace(g.CacheDir)) g.CacheDir = GetDefaultCacheDir(g);
            if (string.IsNullOrWhiteSpace(g.DataDir)) g.DataDir = GetDefaultDataDir(g);
            if (g.ConfigVersion < 18)
            {
                // Move 4-7 MiB gameplay buffers onto GPU compute diffing (`1024 MiB` cap)
                // and pair with parallel `relay_card_back` + `88%` ReBAR/VRAM headroom.
                if (string.IsNullOrWhiteSpace(g.CacheDir)) g.CacheDir = GetDefaultCacheDir(g);
                if (string.IsNullOrWhiteSpace(g.DataDir)) g.DataDir = GetDefaultDataDir(g);
                g.Fps = "0";
                g.PcMemoryGb = "32";
                g.EnableRays = false;
                g.DebugHud = true;
                g.MemProfile = true;
                g.InplaceMode = false;
                g.D3d12Debug = false;
                g.D3d12Gbv = false;
                g.CardBuffers = true;
                g.CardBuffersMinMb = "4";
                g.CardBuffersMb = "1024";
                g.TextureRoomPercent = "88";
                g.TextureNoWait = true;
                g.TextureStageMb = "256";
                g.TextureStageMs = "100";
                g.RelayMode = "2";
                g.AsyncSubmit = false;
                g.SyncGpu = false;
                g.ClearPipelines = false;
                g.PipelineWaitMs = "500";
                g.DstorageStagingMb = "512";
                g.ConfigVersion = 18;
            }
            if (g.ConfigVersion < 19)
            {
                g.Fullscreen = true;
                g.MouseCapture = true;
                g.ImeEnglish = true;
                g.SkipBink = true;
                g.WaterLight = false;
                g.EarlyDepth = false;
                g.ThreadTicket = true;
                g.RawViewClamp = true;
                g.ConfigVersion = 19;
            }
            if (g.ConfigVersion < 20)
            {
                g.EarlyDepth = true;
                g.AmbientLevel = "0.8";
                g.AmbientAir = "1.5";
                g.AmbientSpecular = "1";
                g.AmbientSpecularAlpha = false;
                g.AmbientShade = "1.0,0.6";
                g.LeaveOut = "02384a60fda6f2d0,731a39171b568298";
                g.ConfigVersion = 20;
            }
            if (g.ConfigVersion < 21)
            {
                // Restore Bink intro video (without green seek flash), apply fast startup/FPS settings,
                // keep memory splitting + Streamline VRAM headroom.
                g.SkipBink = false;
                g.TextureStageMs = "16";
                g.EarlyTexturesMs = "12";
                g.PipelineWaitMs = "32";
                g.PipelineGateS = "30";
                g.AsyncSubmit = true;
                g.TextureRoomPercent = "84";
                g.ConfigVersion = 21;
            }
            if (g.ConfigVersion < 22)
            {
                // Align with nvidia/main high-FPS defaults (`VICTORY_THIN=1`, `VICTORY_CARD_STEPS=2`,
                // `VICTORY_LAND=1`, 80% texture room headroom for Frame Gen / Streamline).
                g.RelayMode = "2";
                g.AsyncSubmit = true;
                g.TextureRoomPercent = string.Equals(g.FrameGen, "off", StringComparison.OrdinalIgnoreCase) ? "86" : "80";
                g.ConfigVersion = 22;
            }
            if (g.ConfigVersion < 23)
            {
                // Fix 2x HUD scaling + blurry 1706x960->windowed output: native 4K layout (`3840x2160`)
                // with DLSS Performance (`1920x1080` internal -> 4K Transformer K) keeps crisp HUD & image.
                // Fix loading/water backlog, white specular eye/floor glare, and GPU diff threshold (`1 MiB`).
                g.OutputRes = "3840x2160";
                g.DlssMode = "performance";
                g.AmbientSpecular = "0.25,0.2";
                g.CardBuffersMinMb = "1";
                g.CardBuffersMb = "1024";
                g.TextureStageMs = "64";
                g.EarlyTexturesMs = "24";
                g.TextureRoomPercent = string.Equals(g.FrameGen, "off", StringComparison.OrdinalIgnoreCase) ? "88" : "80";
                g.ConfigVersion = 23;
            }
            if (g.ConfigVersion < 24)
            {
                // Keep 4K output for 1x crisp HUD scaling with DLSS Performance (1080p internal)
                // and default DLSS preset (fixing black world regression), while cutting VRAM/RAM
                // spillover (0 GB Shared PCIe) and finishing pipeline compiles for 30+ FPS.
                g.OutputRes = "3840x2160";
                g.DlssMode = "performance";
                g.TextureRoomPercent = string.Equals(g.FrameGen, "off", StringComparison.OrdinalIgnoreCase) ? "68" : "62";
                g.CardBuffersMinMb = "8";
                g.CardBuffersMb = "512";
                g.TextureStageMs = "32";
                g.EarlyTexturesMs = "16";
                g.PipelineWaitMs = "120";
                g.FillWorkers = "8";
                g.DstorageStagingMb = "256";
                g.ConfigVersion = 24;
            }
            if (g.ConfigVersion < 25)
            {
                // Restore 2048 MiB / 1 MiB card buffers so 432 MB/frame of shader-written buffers
                // stay on GPU (stopping CPU snapshot/PCIe bottlenecks), keep 65% texture room for
                // 0 GB Shared spillover, and tone down SSR miss glare & white speckles.
                g.AmbientSpecular = "0.08,0.0";
                g.CardBuffersMinMb = "1";
                g.CardBuffersMb = "2048";
                g.TextureRoomPercent = string.Equals(g.FrameGen, "off", StringComparison.OrdinalIgnoreCase) ? "65" : "60";
                g.FillWorkers = "12";
                g.ConfigVersion = 25;
            }
            if (g.ConfigVersion < 26)
            {
                // Switch default to Xbox Series S profile + SSR disabled (toggleable) for 30+ FPS target.
                g.ConsoleProfile = "series-s";
                g.SsrEnabled = false;
                g.OutputRes = "1920x1080";
                g.DisplayMode = "auto";
                g.DlssMode = "quality";
                g.TextureStageMs = "16";
                g.EarlyTexturesMs = "12";
                g.ConfigVersion = 26;
            }
            if (g.ConfigVersion < 32)
            {
                // 1440p @ 30-40+ FPS: move vertex/index/constant windows to VRAM (1024 MiB instead of 0 PCIe),
                // keep 72% texture headroom + 1024 MiB card buffers to stop RAM/VRAM thrashing, keep DLSS active
                // to avoid 30-pass FFX FSR4 NewBE fallback, keep calm alpha reflections for glasses, and turn
                // heavy diagnostic telemetry (MemProfile/WaveWhy) off by default.
                g.OutputRes = "2560x1440";
                g.FullscreenOpt = true;
                if (string.IsNullOrWhiteSpace(g.DlssMode) || string.Equals(g.DlssMode, "off", StringComparison.OrdinalIgnoreCase))
                    g.DlssMode = string.Equals(g.ConsoleProfile, "series-s", StringComparison.OrdinalIgnoreCase) ? "quality" : "balanced";
                g.SsrEnabled = false;
                g.AmbientSpecular = "0.08,0.0";
                g.AmbientSpecularAlpha = true;
                g.CardWindowsMb = "1024";
                g.CardBuffersMb = "1024";
                g.CardBuffersMinMb = "1";
                g.TextureRoomPercent = "72";
                g.TextureStageMs = "16";
                g.EarlyTexturesMs = "12";
                g.MemProfile = false;
                g.WaveWhy = false;
                g.ConfigVersion = 32;
            }
            if (g.ConfigVersion < 33)
            {
                // Default all DLSS runs to 1080p -> 1440p upscaling.
                g.ConsoleProfile = "series-x";
                g.OutputRes = "1080to1440";
                if (string.IsNullOrWhiteSpace(g.DlssMode) || string.Equals(g.DlssMode, "off", StringComparison.OrdinalIgnoreCase))
                    g.DlssMode = "quality";
                g.ConfigVersion = 33;
            }
            if (g.ConfigVersion < 34)
            {
                // Use Xbox Series S profile + SSR disabled + 80% texture room headroom for 40-50 FPS target.
                g.ConsoleProfile = "series-s";
                g.SsrEnabled = false;
                g.OutputRes = "1080to1440";
                if (string.IsNullOrWhiteSpace(g.DlssMode) || string.Equals(g.DlssMode, "off", StringComparison.OrdinalIgnoreCase))
                    g.DlssMode = "quality";
                g.TextureRoomPercent = "75";
                g.ConfigVersion = 34;
            }
            if (g.ConfigVersion < 35)
            {
                // Blackwell RTX 50-series 3X Multi Frame Gen, ~7 GB VRAM / ~19 GB RAM targets,
                // SSR disabled, and single-bounce lighting (`AmbientOnce`) to stop scene light explosions.
                g.ConsoleProfile = "series-s";
                g.SsrEnabled = false;
                g.AmbientOnce = true;
                g.OutputRes = "1080to1440";
                g.DlssMode = "quality";
                g.FrameGen = "3x";
                g.TextureRoomPercent = "54";
                g.CardBuffersMb = "1024";
                g.TextureStageMb = "128";
                g.DstorageStagingMb = "128";
                g.ConfigVersion = 35;
            }
            if (g.ConfigVersion < 36)
            {
                // Restore enough VRAM texture room (70%) + 1536 MiB card buffers so nearby
                // textures always upload (`so_far=75000` room starvation fixed) and CPU snapshots stay 0 ms.
                g.TextureRoomPercent = "70";
                g.CardBuffersMb = "1536";
                g.ConfigVersion = 36;
            }
            if (g.ConfigVersion < 37)
            {
                // Clear legacy SyncGpu=true stall, enable Blackwell 3X Multi Frame Gen,
                // and set AmbientSpecular sky=0 to eliminate purple probe glare.
                g.SyncGpu = false;
                g.AsyncSubmit = true;
                g.FrameGen = "3x";
                g.AmbientSpecular = "0.08,0.0";
                g.OutputRes = "1080to1440";
                g.DlssMode = "quality";
                g.SsrEnabled = false;
                g.AmbientOnce = true;
                g.ConfigVersion = 37;
            }
            if (g.ConfigVersion < 38)
            {
                // Use native 2560x1440 output with DLSS upscaling (avoiding 1080p render/UI scaling mismatch)
                // and lift crushed dark shadows with brighter ambient fill.
                g.OutputRes = "2560x1440";
                g.DlssMode = "quality";
                g.AmbientOnce = true;
                g.AmbientLevel = "0.85";
                g.AmbientAir = "0.15";
                g.AmbientShade = "0.2,0.75";
                g.ConfigVersion = 38;
            }
            if (g.ConfigVersion < 39)
            {
                // Native 4K UI/HUD layout with DLSS Quality (2560x1440 internal -> 4K DLSS)
                // fixes 1440p HUD/menu scaling without 1080p/Series-S blur, and restores
                // SyncGpu=false + 3X Frame Gen for smooth FPS.
                g.ConsoleProfile = "series-x";
                g.OutputRes = "3840x2160";
                g.DlssMode = "quality";
                g.FrameGen = "3x";
                g.SyncGpu = false;
                g.AsyncSubmit = true;
                g.LateWaitLists = "1024";
                g.CardBuffers = true;
                g.CardBuffersMinMb = "1";
                g.CardBuffersMb = "2048";
                g.TextureRoomPercent = "70";
                g.AmbientOnce = true;
                g.AmbientLevel = "0.85";
                g.AmbientAir = "0.15";
                g.AmbientSpecular = "0.08,0.0";
                g.AmbientShade = "0.2,0.75";
                g.ConfigVersion = 39;
            }
            if (g.ConfigVersion < 40)
            {
                // Keep max output resolution at native 2560x1440 with DLSS Quality and 3X Frame Gen.
                g.ConsoleProfile = "series-x";
                g.OutputRes = "2560x1440";
                g.DlssMode = "quality";
                g.FrameGen = "3x";
                g.SyncGpu = false;
                g.AsyncSubmit = true;
                g.LateWaitLists = "1024";
                g.CardBuffers = true;
                g.CardBuffersMinMb = "1";
                g.CardBuffersMb = "2048";
                g.TextureRoomPercent = "70";
                g.AmbientOnce = true;
                g.AmbientLevel = "0.85";
                g.AmbientAir = "0.15";
                g.AmbientSpecular = "0.08,0.0";
                g.AmbientShade = "0.2,0.75";
                g.ConfigVersion = 40;
            }
            if (g.ConfigVersion < 41)
            {
                // Disable VICTORY_AMBIENT_SPECULAR stand-in reflections (causes yellow/green/red
                // glitch textures on glass/windows) and ensure DXR EnableRays is off by default.
                g.AmbientSpecular = "off";
                g.EnableRays = false;
                g.ConfigVersion = 41;
            }
            if (g.ConfigVersion < 42)
            {
                // The stand-in reflection estimate paints unstable colors on
                // reflective surfaces. Keep it disabled for existing profiles.
                g.AmbientSpecular = "off";
                g.ConfigVersion = 42;
            }
            if (g.ConfigVersion < 43)
            {
                // Quick performance presets used to turn the broken stand-in
                // reflections back on; keep profiles on the safe setting.
                g.AmbientSpecular = "off";
                g.ConfigVersion = 43;
            }
            // Keep this invariant even for profiles edited by older launchers.
            g.AmbientSpecular = "off";
                       if (g.ConfigVersion < 35)
            {
                // 35: Apply the VRAM/RAM heaping fixes and force VRAM residency asynchronous mapping.
                g.CardBuffers = true;
                g.CardBuffersMinMb = "1";
                g.CardBuffersMb = "1024";
                g.CardWindowsMb = "1024";
                g.TextureRoomPercent = "75";
                g.DstorageStagingMb = "512"; // Bumped from 256 to prevent cutscene deadlocks
                g.SsrEnabled = false;        // Make sure SSR is off
                g.AsyncSubmit = true;
                g.WaitResident = false;      // Fixes the 3 FPS scene-load stall
                g.ConfigVersion = 35;        // <--- Bump this to 35!
            }
            if (!string.IsNullOrWhiteSpace(g.Preset))
            {
                if (string.IsNullOrWhiteSpace(g.AmbientLevel) || g.AmbientLevel == "0.6")
                {
                    string p = g.Preset.Trim().ToLowerInvariant();
                    g.AmbientLevel = (p == "lowest" || p == "low" || p == "medium" || p == "high") ? "0.6" : g.Preset.Trim();
                }
                g.Preset = "";
            }
            if (string.IsNullOrWhiteSpace(g.ConsoleProfile)) g.ConsoleProfile = "series-x";
            if (string.IsNullOrWhiteSpace(g.UnimplementedMode)) g.UnimplementedMode = "trap";
            if (string.IsNullOrWhiteSpace(g.OutputRes) || string.Equals(g.OutputRes.Trim(), "1080to1440", StringComparison.OrdinalIgnoreCase)) g.OutputRes = "2560x1440";
            if (string.IsNullOrWhiteSpace(g.DisplayMode)) g.DisplayMode = "auto";
            if (string.IsNullOrWhiteSpace(g.DlssMode)) g.DlssMode = "quality";
            if (string.IsNullOrWhiteSpace(g.DlssSharpness)) g.DlssSharpness = "0.45";
            if (string.IsNullOrWhiteSpace(g.FrameGen)) g.FrameGen = "off";
            if (string.IsNullOrWhiteSpace(g.Fps)) g.Fps = "0";
            if (string.IsNullOrWhiteSpace(g.AmbientLevel)) g.AmbientLevel = "0.8";
            if (string.IsNullOrWhiteSpace(g.AmbientAir)) g.AmbientAir = "1.5";
            if (string.IsNullOrWhiteSpace(g.AmbientSpecular)) g.AmbientSpecular = "off";
            if (string.IsNullOrWhiteSpace(g.AmbientShade)) g.AmbientShade = "1.0,0.6";
            if (g.LeaveOut == null) g.LeaveOut = "02384a60fda6f2d0,731a39171b568298";
            if (string.IsNullOrWhiteSpace(g.PcMemoryGb)) g.PcMemoryGb = "32";
            if (string.IsNullOrWhiteSpace(g.CardBuffersMinMb)) g.CardBuffersMinMb = "1";
            if (string.IsNullOrWhiteSpace(g.CardBuffersMb)) g.CardBuffersMb = "1024";
            if (string.IsNullOrWhiteSpace(g.CardWindowsMb)) g.CardWindowsMb = "1024";
            if (string.IsNullOrWhiteSpace(g.TextureRoomPercent)) g.TextureRoomPercent = "72";
            if (string.IsNullOrWhiteSpace(g.TextureStageMb)) g.TextureStageMb = "256";
            if (string.IsNullOrWhiteSpace(g.TextureStageMs)) g.TextureStageMs = "16";
            if (string.IsNullOrWhiteSpace(g.TextureGateS)) g.TextureGateS = "120";
            if (string.IsNullOrWhiteSpace(g.EarlyTexturesMs)) g.EarlyTexturesMs = "12";
            if (string.IsNullOrWhiteSpace(g.TextureSweep)) g.TextureSweep = "2";
            if (string.IsNullOrWhiteSpace(g.GpuUpload)) g.GpuUpload = "1";
            if (string.IsNullOrWhiteSpace(g.FillWorkers)) g.FillWorkers = "12";
            if (string.IsNullOrWhiteSpace(g.LateWaitLists)) g.LateWaitLists = "256";
            if (string.IsNullOrWhiteSpace(g.RelayMode)) g.RelayMode = "2";
            if (string.IsNullOrWhiteSpace(g.PipelineGateS)) g.PipelineGateS = "120";
            if (string.IsNullOrWhiteSpace(g.DstorageStagingMb)) g.DstorageStagingMb = "256";
            if (string.IsNullOrWhiteSpace(g.LogFilter)) g.LogFilter = "info";
        }

        private static void LoadStore()
        {
            try
            {
                if (File.Exists(StorePath))
                {
                    var json = File.ReadAllText(StorePath, Encoding.UTF8);
                    var ser = new JavaScriptSerializer();
                    var loaded = ser.Deserialize<LauncherStore>(json);
                    if (loaded != null && loaded.Games != null && loaded.Games.Count > 0)
                    {
                        Store = loaded;
                    }
                }
            }
            catch { }

            if (Store.Games.Count == 0)
            {
                Store.Games.Add(CreateDefaultEntry());
                Store.SelectedId = "default";
            }
            else if (string.IsNullOrEmpty(Store.Games[0].ExePath))
            {
                Store.Games[0].ExePath = DetectDefaultGameExe();
            }

            foreach (var g in Store.Games) NormalizeGame(g);
            if (!Store.Games.Any(x => x.Id == Store.SelectedId)) Store.SelectedId = Store.Games[0].Id;
        }

        private static void SaveStore()
        {
            try
            {
                Directory.CreateDirectory(ConfigDir);
                var ser = new JavaScriptSerializer();
                File.WriteAllText(StorePath, ser.Serialize(Store), Encoding.UTF8);
            }
            catch { }
        }

        private static GameEntry ActiveGame()
        {
            var g = Store.Games.FirstOrDefault(x => x.Id == Store.SelectedId);
            return g ?? Store.Games[0];
        }

        private static string EnsureBundledBinary(string resourceName)
        {
            Directory.CreateDirectory(BinDir);
            string targetPath = Path.Combine(BinDir, resourceName);
            var asm = Assembly.GetExecutingAssembly();
            using (var resStream = asm.GetManifestResourceStream(resourceName))
            {
                if (resStream == null)
                {
                    // Dev fallback when not embedded
                    string beside = Path.Combine(AppBaseDir, resourceName);
                    if (File.Exists(beside)) return beside;
                    string repoExe = Path.GetFullPath(Path.Combine(AppBaseDir, "..", "..", "target", "release", resourceName));
                    if (File.Exists(repoExe)) return repoExe;
                    return null;
                }

                byte[] embeddedBytes;
                using (var ms = new MemoryStream())
                {
                    resStream.CopyTo(ms);
                    embeddedBytes = ms.ToArray();
                }

                bool needsWrite = !File.Exists(targetPath);
                if (!needsWrite)
                {
                    var fi = new FileInfo(targetPath);
                    if (fi.Length != embeddedBytes.Length)
                    {
                        needsWrite = true;
                    }
                    else
                    {
                        using (var sha = SHA256.Create())
                        using (var fs = File.OpenRead(targetPath))
                        {
                            byte[] h1 = sha.ComputeHash(embeddedBytes);
                            byte[] h2 = sha.ComputeHash(fs);
                            if (!h1.SequenceEqual(h2)) needsWrite = true;
                        }
                    }
                }

                if (needsWrite)
                {
                    File.WriteAllBytes(targetPath, embeddedBytes);
                }
                return targetPath;
            }
        }

        private static Window BuildWindow()
        {
            string xaml = @"
<Window xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
        xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'
        Title='Project Beaches' Width='1160' Height='700'
        WindowStartupLocation='CenterScreen' WindowStyle='None'
        AllowsTransparency='True' Background='Transparent' ResizeMode='NoResize'>
    <Window.Resources>
        <FontFamily x:Key='DisplayFont'>Bahnschrift, Segoe UI Variable Display, Segoe UI</FontFamily>
        <FontFamily x:Key='BodyFont'>Segoe UI Variable Text, Segoe UI</FontFamily>
        <FontFamily x:Key='MonoFont'>Cascadia Mono, Consolas</FontFamily>

        <Style x:Key='RailIconBtn' TargetType='Button'>
            <Setter Property='Width' Value='44'/>
            <Setter Property='Height' Value='44'/>
            <Setter Property='Foreground' Value='#C8D3E6'/>
            <Setter Property='Background' Value='#1A2030'/>
            <Setter Property='BorderBrush' Value='#2E374F'/>
            <Setter Property='BorderThickness' Value='1'/>
            <Setter Property='FontFamily' Value='{StaticResource DisplayFont}'/>
            <Setter Property='FontWeight' Value='Bold'/>
            <Setter Property='FontSize' Value='15'/>
            <Setter Property='Cursor' Value='Hand'/>
            <Setter Property='Template'>
                <Setter.Value>
                    <ControlTemplate TargetType='Button'>
                        <Border x:Name='bd' CornerRadius='12' Background='{TemplateBinding Background}'
                                BorderBrush='{TemplateBinding BorderBrush}' BorderThickness='{TemplateBinding BorderThickness}'>
                            <ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/>
                        </Border>
                        <ControlTemplate.Triggers>
                            <Trigger Property='IsMouseOver' Value='True'>
                                <Setter TargetName='bd' Property='Background' Value='#273047'/>
                                <Setter TargetName='bd' Property='BorderBrush' Value='#00E5A3'/>
                            </Trigger>
                        </ControlTemplate.Triggers>
                    </ControlTemplate>
                </Setter.Value>
            </Setter>
        </Style>

        <Style x:Key='PlayPillBtn' TargetType='Button'>
            <Setter Property='Foreground' Value='#0B0E14'/>
            <Setter Property='BorderThickness' Value='0'/>
            <Setter Property='FontFamily' Value='{StaticResource DisplayFont}'/>
            <Setter Property='FontWeight' Value='Bold'/>
            <Setter Property='Cursor' Value='Hand'/>
            <Setter Property='Template'>
                <Setter.Value>
                    <ControlTemplate TargetType='Button'>
                        <Border x:Name='bd' CornerRadius='24' Padding='{TemplateBinding Padding}'>
                            <Border.Background>
                                <LinearGradientBrush StartPoint='0,0' EndPoint='1,1'>
                                    <GradientStop Color='#F5F8FF' Offset='0'/>
                                    <GradientStop Color='#DDE7F7' Offset='1'/>
                                </LinearGradientBrush>
                            </Border.Background>
                            <Border.Effect>
                                <DropShadowEffect Color='#000000' BlurRadius='18' ShadowDepth='3' Opacity='0.45'/>
                            </Border.Effect>
                            <ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/>
                        </Border>
                        <ControlTemplate.Triggers>
                            <Trigger Property='IsMouseOver' Value='True'>
                                <Setter TargetName='bd' Property='Background'>
                                    <Setter.Value>
                                        <LinearGradientBrush StartPoint='0,0' EndPoint='1,1'>
                                            <GradientStop Color='#FFD338' Offset='0'/>
                                            <GradientStop Color='#FF9600' Offset='1'/>
                                        </LinearGradientBrush>
                                    </Setter.Value>
                                </Setter>
                            </Trigger>
                            <Trigger Property='IsEnabled' Value='False'>
                                <Setter TargetName='bd' Property='Opacity' Value='0.5'/>
                            </Trigger>
                        </ControlTemplate.Triggers>
                    </ControlTemplate>
                </Setter.Value>
            </Setter>
        </Style>

        <Style x:Key='GlassBtn' TargetType='Button'>
            <Setter Property='Foreground' Value='#EEF3FC'/>
            <Setter Property='Background' Value='#99141A26'/>
            <Setter Property='BorderBrush' Value='#55FFFFFF'/>
            <Setter Property='BorderThickness' Value='1'/>
            <Setter Property='FontFamily' Value='{StaticResource DisplayFont}'/>
            <Setter Property='FontWeight' Value='SemiBold'/>
            <Setter Property='Cursor' Value='Hand'/>
            <Setter Property='Template'>
                <Setter.Value>
                    <ControlTemplate TargetType='Button'>
                        <Border x:Name='bd' Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}'
                                BorderThickness='{TemplateBinding BorderThickness}' CornerRadius='10' Padding='{TemplateBinding Padding}'>
                            <ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/>
                        </Border>
                        <ControlTemplate.Triggers>
                            <Trigger Property='IsMouseOver' Value='True'>
                                <Setter TargetName='bd' Property='Background' Value='#CC222B3E'/>
                            </Trigger>
                        </ControlTemplate.Triggers>
                    </ControlTemplate>
                </Setter.Value>
            </Setter>
        </Style>

        <Style x:Key='DangerBtn' TargetType='Button' BasedOn='{StaticResource GlassBtn}'>
            <Setter Property='Foreground' Value='#FFB4B4'/>
            <Setter Property='Background' Value='#663A1418'/>
            <Setter Property='BorderBrush' Value='#66FF6B6B'/>
        </Style>

        <Style x:Key='DarkTextBox' TargetType='TextBox'>
            <Setter Property='Height' Value='34'/>
            <Setter Property='Foreground' Value='#E6EDF8'/>
            <Setter Property='Background' Value='#141924'/>
            <Setter Property='BorderBrush' Value='#2E374D'/>
            <Setter Property='BorderThickness' Value='1'/>
            <Setter Property='CaretBrush' Value='#00E5A3'/>
            <Setter Property='Padding' Value='10,6'/>
            <Setter Property='FontFamily' Value='{StaticResource BodyFont}'/>
            <Setter Property='FontSize' Value='12.5'/>
        </Style>

        <Style x:Key='FieldLabel' TargetType='TextBlock'>
            <Setter Property='FontFamily' Value='{StaticResource DisplayFont}'/>
            <Setter Property='FontWeight' Value='SemiBold'/>
            <Setter Property='FontSize' Value='11.5'/>
            <Setter Property='Foreground' Value='#B8C4DA'/>
            <Setter Property='Margin' Value='0,0,0,5'/>
        </Style>

        <Style x:Key='SectionTitle' TargetType='TextBlock'>
            <Setter Property='FontFamily' Value='{StaticResource DisplayFont}'/>
            <Setter Property='FontWeight' Value='Bold'/>
            <Setter Property='FontSize' Value='14'/>
            <Setter Property='Foreground' Value='#00E5A3'/>
            <Setter Property='Margin' Value='0,0,0,12'/>
        </Style>

        <Style TargetType='ComboBoxItem'>
            <Setter Property='Foreground' Value='#E6EDF8'/>
            <Setter Property='Background' Value='#161C29'/>
            <Setter Property='Padding' Value='12,7'/>
            <Setter Property='FontFamily' Value='{StaticResource BodyFont}'/>
            <Setter Property='FontSize' Value='12.5'/>
            <Setter Property='Template'>
                <Setter.Value>
                    <ControlTemplate TargetType='ComboBoxItem'>
                        <Border x:Name='bd' Background='{TemplateBinding Background}' Padding='{TemplateBinding Padding}'>
                            <ContentPresenter/>
                        </Border>
                        <ControlTemplate.Triggers>
                            <Trigger Property='IsHighlighted' Value='True'>
                                <Setter TargetName='bd' Property='Background' Value='#28334A'/>
                                <Setter Property='Foreground' Value='#00E5A3'/>
                            </Trigger>
                            <Trigger Property='IsSelected' Value='True'>
                                <Setter TargetName='bd' Property='Background' Value='#1F283B'/>
                            </Trigger>
                        </ControlTemplate.Triggers>
                    </ControlTemplate>
                </Setter.Value>
            </Setter>
        </Style>

        <Style x:Key='DarkCombo' TargetType='ComboBox'>
            <Setter Property='Height' Value='34'/>
            <Setter Property='Foreground' Value='#E6EDF8'/>
            <Setter Property='Background' Value='#161C29'/>
            <Setter Property='BorderBrush' Value='#2E374D'/>
            <Setter Property='BorderThickness' Value='1'/>
            <Setter Property='FontFamily' Value='{StaticResource BodyFont}'/>
            <Setter Property='FontSize' Value='12.5'/>
            <Setter Property='Template'>
                <Setter.Value>
                    <ControlTemplate TargetType='ComboBox'>
                        <Grid>
                            <ToggleButton x:Name='ToggleButton' Focusable='False'
                                          IsChecked='{Binding IsDropDownOpen, Mode=TwoWay, RelativeSource={RelativeSource TemplatedParent}}'
                                          ClickMode='Press'>
                                <ToggleButton.Template>
                                    <ControlTemplate TargetType='ToggleButton'>
                                        <Border x:Name='bd' Background='#161C29' BorderBrush='#2E374D' BorderThickness='1' CornerRadius='7'>
                                            <Grid>
                                                <Grid.ColumnDefinitions>
                                                    <ColumnDefinition Width='*'/>
                                                    <ColumnDefinition Width='30'/>
                                                </Grid.ColumnDefinitions>
                                                <Path Grid.Column='1' HorizontalAlignment='Center' VerticalAlignment='Center'
                                                      Data='M 0 0 L 5 5 L 10 0 Z' Fill='#9AA8C4'/>
                                            </Grid>
                                        </Border>
                                        <ControlTemplate.Triggers>
                                            <Trigger Property='IsMouseOver' Value='True'>
                                                <Setter TargetName='bd' Property='BorderBrush' Value='#00E5A3'/>
                                            </Trigger>
                                        </ControlTemplate.Triggers>
                                    </ControlTemplate>
                                </ToggleButton.Template>
                            </ToggleButton>
                            <ContentPresenter x:Name='ContentSite' IsHitTestVisible='False'
                                              Content='{TemplateBinding SelectionBoxItem}'
                                              ContentTemplate='{TemplateBinding SelectionBoxItemTemplate}'
                                              Margin='11,0,32,0' VerticalAlignment='Center' HorizontalAlignment='Left'>
                                <ContentPresenter.Resources>
                                    <Style TargetType='TextBlock'>
                                        <Setter Property='Foreground' Value='#E6EDF8'/>
                                    </Style>
                                </ContentPresenter.Resources>
                            </ContentPresenter>
                            <Popup x:Name='Popup' Placement='Bottom' IsOpen='{TemplateBinding IsDropDownOpen}'
                                   AllowsTransparency='True' Focusable='False' PopupAnimation='Slide'>
                                <Border x:Name='DropDownBorder' MinWidth='{TemplateBinding ActualWidth}' MaxHeight='240'
                                        Margin='0,4,0,0' Background='#161C29' BorderBrush='#34405C' BorderThickness='1' CornerRadius='7'>
                                    <ScrollViewer SnapsToDevicePixels='True'>
                                        <StackPanel IsItemsHost='True' KeyboardNavigation.DirectionalNavigation='Contained'/>
                                    </ScrollViewer>
                                </Border>
                            </Popup>
                        </Grid>
                    </ControlTemplate>
                </Setter.Value>
            </Setter>
        </Style>

        <Style x:Key='ToggleSwitch' TargetType='CheckBox'>
            <Setter Property='Foreground' Value='#DCE4F2'/>
            <Setter Property='FontFamily' Value='{StaticResource BodyFont}'/>
            <Setter Property='FontSize' Value='12.5'/>
            <Setter Property='Cursor' Value='Hand'/>
            <Setter Property='Margin' Value='0,0,0,8'/>
            <Setter Property='Template'>
                <Setter.Value>
                    <ControlTemplate TargetType='CheckBox'>
                        <StackPanel Orientation='Horizontal' VerticalAlignment='Center'>
                            <Border x:Name='track' Width='42' Height='22' CornerRadius='11' Background='#232B3D' BorderBrush='#39435B' BorderThickness='1'>
                                <Border x:Name='knob' Width='16' Height='16' CornerRadius='8' Background='#94A0B8'
                                        HorizontalAlignment='Left' Margin='2,0,0,0'/>
                            </Border>
                            <ContentPresenter Margin='10,0,0,0' VerticalAlignment='Center'/>
                        </StackPanel>
                        <ControlTemplate.Triggers>
                            <Trigger Property='IsChecked' Value='True'>
                                <Setter TargetName='track' Property='Background' Value='#00C88C'/>
                                <Setter TargetName='track' Property='BorderBrush' Value='#00E5A3'/>
                                <Setter TargetName='knob' Property='Background' Value='#0A0D14'/>
                                <Setter TargetName='knob' Property='HorizontalAlignment' Value='Right'/>
                                <Setter TargetName='knob' Property='Margin' Value='0,0,2,0'/>
                            </Trigger>
                        </ControlTemplate.Triggers>
                    </ControlTemplate>
                </Setter.Value>
            </Setter>
        </Style>

        <Style x:Key='DarkTabControl' TargetType='TabControl'>
            <Setter Property='Background' Value='Transparent'/>
            <Setter Property='BorderThickness' Value='0'/>
            <Setter Property='Padding' Value='0,12,0,0'/>
        </Style>

        <Style TargetType='TabItem'>
            <Setter Property='Foreground' Value='#9AA8C4'/>
            <Setter Property='FontFamily' Value='{StaticResource DisplayFont}'/>
            <Setter Property='FontWeight' Value='SemiBold'/>
            <Setter Property='FontSize' Value='12'/>
            <Setter Property='Cursor' Value='Hand'/>
            <Setter Property='Template'>
                <Setter.Value>
                    <ControlTemplate TargetType='TabItem'>
                        <Border x:Name='bd' Background='#131824' BorderBrush='#252E42' BorderThickness='1' CornerRadius='8' Padding='14,7' Margin='0,0,8,0'>
                            <ContentPresenter ContentSource='Header' HorizontalAlignment='Center' VerticalAlignment='Center'/>
                        </Border>
                        <ControlTemplate.Triggers>
                            <Trigger Property='IsSelected' Value='True'>
                                <Setter TargetName='bd' Property='Background' Value='#1D2A3A'/>
                                <Setter TargetName='bd' Property='BorderBrush' Value='#00E5A3'/>
                                <Setter Property='Foreground' Value='#00E5A3'/>
                            </Trigger>
                            <Trigger Property='IsMouseOver' Value='True'>
                                <Setter TargetName='bd' Property='BorderBrush' Value='#3B4B6B'/>
                            </Trigger>
                        </ControlTemplate.Triggers>
                    </ControlTemplate>
                </Setter.Value>
            </Setter>
        </Style>
    </Window.Resources>

    <Border CornerRadius='16' Background='#0B0E15' BorderBrush='#283044' BorderThickness='1' Margin='12' ClipToBounds='True'>
        <Border.Effect>
            <DropShadowEffect Color='#000000' BlurRadius='24' ShadowDepth='4' Opacity='0.65'/>
        </Border.Effect>
        <Grid>
            <Grid>
                <Grid.Background>
                    <LinearGradientBrush StartPoint='0,0' EndPoint='1,1'>
                        <GradientStop Color='#14112B' Offset='0'/>
                        <GradientStop Color='#561B4D' Offset='0.48'/>
                        <GradientStop Color='#C94C67' Offset='0.82'/>
                        <GradientStop Color='#0F1829' Offset='1'/>
                    </LinearGradientBrush>
                </Grid.Background>
                <Image x:Name='ImgHeroBg' Stretch='UniformToFill'/>
                <Border>
                    <Border.Background>
                        <LinearGradientBrush StartPoint='0,0' EndPoint='0,1'>
                            <GradientStop Color='#55080B12' Offset='0'/>
                            <GradientStop Color='#15080B12' Offset='0.45'/>
                            <GradientStop Color='#E6080B12' Offset='1'/>
                        </LinearGradientBrush>
                    </Border.Background>
                </Border>
            </Grid>

            <Border x:Name='TitleBar' Height='42' VerticalAlignment='Top' Background='#660B0E15'>
                <Grid>
                    <StackPanel Orientation='Horizontal' VerticalAlignment='Center' Margin='84,0,0,0'>
                        <TextBlock x:Name='TxtTopTitle' Text='PROJECT BEACHES' FontFamily='{StaticResource DisplayFont}' FontWeight='Bold' FontSize='12.5' Foreground='#DCE4F2'/>
                        <TextBlock x:Name='TxtTopSub' Text='// EXECUTABLE' FontFamily='{StaticResource MonoFont}' FontSize='10.5' Foreground='#8FA0BF' Margin='10,1,0,0'/>
                    </StackPanel>
                    <StackPanel Orientation='Horizontal' HorizontalAlignment='Right' VerticalAlignment='Center' Margin='10,0'>
                        <Button x:Name='BtnMin' Content='—' Width='34' Height='28' Background='Transparent' Foreground='#DCE4F2' BorderThickness='0' Cursor='Hand' FontWeight='Bold'/>
                        <Button x:Name='BtnClose' Content='✕' Width='34' Height='28' Background='Transparent' Foreground='#DCE4F2' BorderThickness='0' Cursor='Hand' FontWeight='Bold'/>
                    </StackPanel>
                </Grid>
            </Border>

            <Border Width='68' HorizontalAlignment='Left' Background='#C80C1018' BorderBrush='#25FFFFFF' BorderThickness='0,0,1,0'>
                <DockPanel LastChildFill='False' Margin='0,14,0,14'>
                    <StackPanel DockPanel.Dock='Top' HorizontalAlignment='Center'>
                        <StackPanel x:Name='RailGamesPanel'/>
                        <Button x:Name='BtnAddGameRail' Style='{StaticResource RailIconBtn}' Content='+' FontSize='22' ToolTip='Add target executable profile' Margin='0,6,0,0'/>
                    </StackPanel>
                    <StackPanel DockPanel.Dock='Bottom' HorizontalAlignment='Center'>
                        <Button x:Name='BtnLocateRail' Style='{StaticResource RailIconBtn}' Content='📁' FontSize='15' ToolTip='Locate target executable' Margin='0,0,0,8'/>
                        <Button x:Name='BtnSettingsRail' Style='{StaticResource RailIconBtn}' Content='⚙' FontSize='16' ToolTip='Exclusive settings for active profile' Margin='0,0,0,8'/>
                        <Button x:Name='BtnLogsRail' Style='{StaticResource RailIconBtn}' Content='≡' FontSize='18' ToolTip='Active profile runtime log'/>
                    </StackPanel>
                </DockPanel>
            </Border>

            <Grid Margin='68,42,0,0'>
                <!-- HOME PAGE -->
                <Grid x:Name='PageHome' Margin='34,26,34,28'>
                    <StackPanel VerticalAlignment='Top' HorizontalAlignment='Left'>
                        <Image x:Name='ImgGameLogo' MaxHeight='115' MaxWidth='380' Stretch='Uniform' HorizontalAlignment='Left' Visibility='Collapsed'/>
                        <StackPanel x:Name='PanelTitleText'>
                            <TextBlock x:Name='TxtGameSubtitle' Text='NATIVE D3D12 COMPATIBILITY LAYER' FontFamily='{StaticResource MonoFont}' FontSize='11' Foreground='#00E5A3'/>
                            <StackPanel Orientation='Horizontal' VerticalAlignment='Center' Margin='0,2,0,0'>
                                <TextBlock x:Name='TxtGameTitle' Text='Select Executable' FontFamily='{StaticResource DisplayFont}' FontWeight='Bold' FontSize='40' Foreground='#F4F7FC'/>
                                <Button x:Name='BtnRenameHome' Style='{StaticResource GlassBtn}' Height='28' Padding='10,0' Content='RENAME' FontSize='10.5' Margin='14,4,0,0' VerticalAlignment='Center' ToolTip='Rename this profile in the launcher'/>
                            </StackPanel>
                            <StackPanel x:Name='PanelInlineRename' Orientation='Horizontal' Visibility='Collapsed' Margin='0,4,0,2'>
                                <TextBox x:Name='TxtInlineRename' Style='{StaticResource DarkTextBox}' Width='340' Height='36' FontSize='15' FontWeight='SemiBold'/>
                                <Button x:Name='BtnRenameSave' Style='{StaticResource PlayPillBtn}' Height='34' Padding='14,0' Content='SAVE' FontSize='11.5' Margin='8,0,0,0'/>
                                <Button x:Name='BtnRenameCancel' Style='{StaticResource GlassBtn}' Height='34' Padding='12,0' Content='CANCEL' FontSize='11' Margin='6,0,0,0'/>
                            </StackPanel>
                        </StackPanel>
                        <Border Background='#99101622' BorderBrush='#384664' BorderThickness='1' CornerRadius='8' Padding='10,5' Margin='0,8,0,0' HorizontalAlignment='Left'>
                            <TextBlock x:Name='TxtExeBadge' Text='EXE TO EXECUTE: None selected' FontFamily='{StaticResource MonoFont}' FontSize='11.5' Foreground='#DCE6F8'/>
                        </Border>
                    </StackPanel>

                    <StackPanel Orientation='Horizontal' VerticalAlignment='Bottom' HorizontalAlignment='Left'>
                        <Button x:Name='BtnLocateHome' Style='{StaticResource GlassBtn}' Height='38' Padding='14,0' Content='LOCATE EXE' FontSize='12' Margin='0,0,10,0'/>
                        <Button x:Name='BtnCustomizeHome' Style='{StaticResource GlassBtn}' Height='38' Padding='14,0' Content='PROFILE SETTINGS' FontSize='12' Margin='0,0,10,0'/>
                        <Button x:Name='BtnWarmHome' Style='{StaticResource GlassBtn}' Height='38' Padding='14,0' Content='PRE-COMPILE' FontSize='12' Margin='0,0,10,0'/>
                        <Button x:Name='BtnDownloadSdkHome' Style='{StaticResource GlassBtn}' Height='38' Padding='14,0' Content='DOWNLOAD FG SDK (~70 MB)' FontSize='11.5'/>
                    </StackPanel>

                    <StackPanel VerticalAlignment='Bottom' HorizontalAlignment='Right' Width='400'>
                        <Button x:Name='BtnPlay' Style='{StaticResource PlayPillBtn}' Height='52' Content='PLAY' FontSize='20' Padding='20,0'/>
                        <ProgressBar x:Name='PrgPrecompile' Height='6' Minimum='0' Maximum='100' Value='0' IsIndeterminate='True'
                                     Foreground='#38BDF8' Background='#1E293B' BorderThickness='0' Margin='0,8,0,0' Visibility='Collapsed'/>
                        <TextBlock x:Name='TxtHomeStatus' Text='Ready to launch' FontFamily='{StaticResource BodyFont}' FontSize='11.5'
                                   Foreground='#C5D1E6' HorizontalAlignment='Right' Margin='0,6,4,0' TextTrimming='CharacterEllipsis'/>
                    </StackPanel>
                </Grid>

                <!-- SETTINGS PAGE (Exclusive per-game, all configurable values editable) -->
                <Grid x:Name='PageSettings' Visibility='Collapsed' Background='#ED0D1119'>
                    <ScrollViewer VerticalScrollBarVisibility='Auto' Padding='28,20'>
                        <StackPanel MaxWidth='980'>
                            <DockPanel Margin='0,0,0,14'>
                                <StackPanel DockPanel.Dock='Left'>
                                    <TextBlock Text='EXCLUSIVE GAME CONFIGURATION' FontFamily='{StaticResource DisplayFont}' FontWeight='Bold' FontSize='24' Foreground='#F4F7FC'/>
                                    <TextBlock x:Name='TxtSettingsGameBanner' Text='Profile settings apply exclusively to this game.' FontFamily='{StaticResource MonoFont}' FontSize='11.5' Foreground='#00E5A3' Margin='0,3,0,0'/>
                                </StackPanel>
                                <StackPanel DockPanel.Dock='Right' Orientation='Horizontal' HorizontalAlignment='Right' VerticalAlignment='Center'>
                                    <Button x:Name='BtnResetDefaults' Style='{StaticResource GlassBtn}' Height='34' Padding='12,0' Content='RESET DEFAULTS' FontSize='11.5' Margin='0,0,8,0'/>
                                    <Button x:Name='BtnDeleteGame' Style='{StaticResource DangerBtn}' Height='34' Padding='12,0' Content='REMOVE GAME' FontSize='11.5' Margin='0,0,8,0'/>
                                    <Button x:Name='BtnSetCancel' Style='{StaticResource GlassBtn}' Height='34' Padding='14,0' Content='CANCEL' FontSize='11.5' Margin='0,0,8,0'/>
                                    <Button x:Name='BtnSetSaveBack' Style='{StaticResource PlayPillBtn}' Height='34' Padding='18,0' Content='SAVE &amp; DONE' FontSize='12'/>
                                </StackPanel>
                            </DockPanel>

                            <!-- Quick Presets (writes only to active game) -->
                            <StackPanel Orientation='Horizontal' Margin='0,0,0,14'>
                                <TextBlock Text='QUICK PROFILE:' FontFamily='{StaticResource DisplayFont}' FontWeight='SemiBold' FontSize='11.5' Foreground='#8FA0BF' VerticalAlignment='Center' Margin='0,0,10,0'/>
                                <Button x:Name='BtnPresetBalanced' Style='{StaticResource GlassBtn}' Height='28' Padding='12,0' Content='Series S 1080p (Fast 30fps)' FontSize='11' Margin='0,0,8,0'/>
                                <Button x:Name='BtnPresetPerf' Style='{StaticResource GlassBtn}' Height='28' Padding='12,0' Content='Series S 1440p Perf' FontSize='11' Margin='0,0,8,0'/>
                                <Button x:Name='BtnPreset1440' Style='{StaticResource GlassBtn}' Height='28' Padding='12,0' Content='Series X 4K Perf' FontSize='11'/>
                            </StackPanel>

                            <TabControl Style='{StaticResource DarkTabControl}'>
                                <TabItem Header='Target &amp; Profile'>
                                    <Border Background='#131824' BorderBrush='#252E42' BorderThickness='1' CornerRadius='12' Padding='18'>
                                        <StackPanel>
                                            <TextBlock Style='{StaticResource SectionTitle}' Text='GAME PROFILE, TARGET &amp; CACHE ISOLATION'/>
                                            <Grid>
                                                <Grid.ColumnDefinitions>
                                                    <ColumnDefinition Width='*'/>
                                                    <ColumnDefinition Width='14'/>
                                                    <ColumnDefinition Width='*'/>
                                                    <ColumnDefinition Width='14'/>
                                                    <ColumnDefinition Width='*'/>
                                                </Grid.ColumnDefinitions>
                                                <Grid.RowDefinitions>
                                                    <RowDefinition Height='Auto'/>
                                                    <RowDefinition Height='12'/>
                                                    <RowDefinition Height='Auto'/>
                                                    <RowDefinition Height='12'/>
                                                    <RowDefinition Height='Auto'/>
                                                    <RowDefinition Height='12'/>
                                                    <RowDefinition Height='Auto'/>
                                                </Grid.RowDefinitions>

                                                <StackPanel Grid.Row='0' Grid.Column='0'>
                                                    <TextBlock Style='{StaticResource FieldLabel}' Text='DISPLAY NAME'/>
                                                    <TextBox x:Name='TxtSetName' Style='{StaticResource DarkTextBox}'/>
                                                </StackPanel>
                                                <StackPanel Grid.Row='0' Grid.Column='2'>
                                                    <TextBlock Style='{StaticResource FieldLabel}' Text='SUBTITLE'/>
                                                    <TextBox x:Name='TxtSetSubtitle' Style='{StaticResource DarkTextBox}'/>
                                                </StackPanel>
                                                <StackPanel Grid.Row='0' Grid.Column='4'>
                                                    <TextBlock Style='{StaticResource FieldLabel}' Text='CONSOLE MODEL'/>
                                                    <ComboBox x:Name='CbConsole' Style='{StaticResource DarkCombo}'/>
                                                </StackPanel>

                                                <StackPanel Grid.Row='2' Grid.Column='0' Grid.ColumnSpan='3'>
                                                    <TextBlock Style='{StaticResource FieldLabel}' Text='GAME EXECUTABLE (.EXE)'/>
                                                    <Grid>
                                                        <Grid.ColumnDefinitions>
                                                            <ColumnDefinition Width='*'/>
                                                            <ColumnDefinition Width='6'/>
                                                            <ColumnDefinition Width='Auto'/>
                                                        </Grid.ColumnDefinitions>
                                                        <TextBox x:Name='TxtSetExe' Style='{StaticResource DarkTextBox}'/>
                                                        <Button x:Name='BtnSetBrowseExe' Style='{StaticResource GlassBtn}' Grid.Column='2' Height='34' Padding='12,0' Content='BROWSE' FontSize='11'/>
                                                    </Grid>
                                                </StackPanel>
                                                <StackPanel Grid.Row='2' Grid.Column='4'>
                                                    <TextBlock Style='{StaticResource FieldLabel}' Text='UNIMPLEMENTED IMPORTS'/>
                                                    <ComboBox x:Name='CbUnimpl' Style='{StaticResource DarkCombo}'/>
                                                </StackPanel>

                                                <StackPanel Grid.Row='4' Grid.Column='0'>
                                                    <TextBlock Style='{StaticResource FieldLabel}' Text='BACKGROUND ART (PNG/JPG)'/>
                                                    <Grid>
                                                        <Grid.ColumnDefinitions>
                                                            <ColumnDefinition Width='*'/>
                                                            <ColumnDefinition Width='6'/>
                                                            <ColumnDefinition Width='Auto'/>
                                                            <ColumnDefinition Width='4'/>
                                                            <ColumnDefinition Width='Auto'/>
                                                        </Grid.ColumnDefinitions>
                                                        <TextBox x:Name='TxtSetBg' Style='{StaticResource DarkTextBox}'/>
                                                        <Button x:Name='BtnSetBrowseBg' Style='{StaticResource GlassBtn}' Grid.Column='2' Height='34' Padding='10,0' Content='...' FontSize='11'/>
                                                        <Button x:Name='BtnSetClearBg' Style='{StaticResource GlassBtn}' Grid.Column='4' Height='34' Padding='9,0' Content='✕' FontSize='11'/>
                                                    </Grid>
                                                </StackPanel>
                                                <StackPanel Grid.Row='4' Grid.Column='2'>
                                                    <TextBlock Style='{StaticResource FieldLabel}' Text='CUSTOM LOGO'/>
                                                    <Grid>
                                                        <Grid.ColumnDefinitions>
                                                            <ColumnDefinition Width='*'/>
                                                            <ColumnDefinition Width='6'/>
                                                            <ColumnDefinition Width='Auto'/>
                                                            <ColumnDefinition Width='4'/>
                                                            <ColumnDefinition Width='Auto'/>
                                                        </Grid.ColumnDefinitions>
                                                        <TextBox x:Name='TxtSetLogo' Style='{StaticResource DarkTextBox}'/>
                                                        <Button x:Name='BtnSetBrowseLogo' Style='{StaticResource GlassBtn}' Grid.Column='2' Height='34' Padding='10,0' Content='...' FontSize='11'/>
                                                        <Button x:Name='BtnSetClearLogo' Style='{StaticResource GlassBtn}' Grid.Column='4' Height='34' Padding='9,0' Content='✕' FontSize='11'/>
                                                    </Grid>
                                                </StackPanel>
                                                <StackPanel Grid.Row='4' Grid.Column='4'>
                                                    <TextBlock Style='{StaticResource FieldLabel}' Text='TITLE LAUNCH ARGS (-- args)'/>
                                                    <TextBox x:Name='TxtSetTitleArgs' Style='{StaticResource DarkTextBox}'/>
                                                </StackPanel>

                                                <StackPanel Grid.Row='6' Grid.Column='0'>
                                                    <TextBlock Style='{StaticResource FieldLabel}' Text='CACHE DIRECTORY (VICTORY_CACHE_DIR)'/>
                                                    <TextBox x:Name='TxtSetCacheDir' Style='{StaticResource DarkTextBox}'/>
                                                </StackPanel>
                                                <StackPanel Grid.Row='6' Grid.Column='2'>
                                                    <TextBlock Style='{StaticResource FieldLabel}' Text='SAVE / DATA DIRECTORY (VICTORY_DATA_DIR)'/>
                                                    <TextBox x:Name='TxtSetDataDir' Style='{StaticResource DarkTextBox}'/>
                                                </StackPanel>
                                                <StackPanel Grid.Row='6' Grid.Column='4'>
                                                    <TextBlock Style='{StaticResource FieldLabel}' Text='PRECOMPILE THREADS (--jobs)'/>
                                                    <ComboBox x:Name='CbWarmJobs' Style='{StaticResource DarkCombo}'/>
                                                </StackPanel>
                                            </Grid>
                                            <WrapPanel Margin='0,12,0,0'>
                                                <CheckBox x:Name='ChkStrict' Style='{StaticResource ToggleSwitch}' Content='Strict Imports (--strict)' Margin='0,0,18,6'/>
                                                <CheckBox x:Name='ChkClear' Style='{StaticResource ToggleSwitch}' Content='Rebuild PSO Cache on Launch' Margin='0,0,18,6'/>
                                                <CheckBox x:Name='ChkWarm' Style='{StaticResource ToggleSwitch}' Content='Force Shader &amp; PSO Pre-Compile on Launch' Margin='0,0,18,6'/>
                                                <CheckBox x:Name='ChkWarmNoPipelines' Style='{StaticResource ToggleSwitch}' Content='Translate Shaders Only (--no-pipelines)' Margin='0,0,0,6'/>
                                            </WrapPanel>
                                        </StackPanel>
                                    </Border>
                                </TabItem>

                                <TabItem Header='Display &amp; DLSS'>
                                    <Border Background='#131824' BorderBrush='#252E42' BorderThickness='1' CornerRadius='12' Padding='18'>
                                        <StackPanel>
                                            <TextBlock Style='{StaticResource SectionTitle}' Text='DISPLAY, DLSS &amp; FRAME RATE'/>
                                            <Grid>
                                                <Grid.ColumnDefinitions>
                                                    <ColumnDefinition Width='*'/>
                                                    <ColumnDefinition Width='14'/>
                                                    <ColumnDefinition Width='*'/>
                                                    <ColumnDefinition Width='14'/>
                                                    <ColumnDefinition Width='*'/>
                                                </Grid.ColumnDefinitions>
                                                <Grid.RowDefinitions>
                                                    <RowDefinition Height='Auto'/>
                                                    <RowDefinition Height='12'/>
                                                    <RowDefinition Height='Auto'/>
                                                </Grid.RowDefinitions>

                                                <StackPanel Grid.Row='0' Grid.Column='0'>
                                                    <TextBlock Style='{StaticResource FieldLabel}' Text='OUTPUT RESOLUTION'/>
                                                    <ComboBox x:Name='CbOutputRes' Style='{StaticResource DarkCombo}'/>
                                                </StackPanel>
                                                <StackPanel Grid.Row='0' Grid.Column='2'>
                                                    <TextBlock Style='{StaticResource FieldLabel}' Text='RENDER / DISPLAY MODE'/>
                                                    <ComboBox x:Name='CbDisplayMode' Style='{StaticResource DarkCombo}'/>
                                                </StackPanel>
                                                <StackPanel Grid.Row='0' Grid.Column='4'>
                                                    <TextBlock Style='{StaticResource FieldLabel}' Text='FRAME CAP FPS'/>
                                                    <ComboBox x:Name='CbFps' Style='{StaticResource DarkCombo}'/>
                                                </StackPanel>

                                                <StackPanel Grid.Row='2' Grid.Column='0'>
                                                    <TextBlock Style='{StaticResource FieldLabel}' Text='DLSS MODE (SETS INTERNAL SCENE SIZE)' ToolTip='At 1440p output: Performance renders at 720p, Quality at 960p, Balanced at about 835p, and DLAA at 1440p.'/>
                                                    <ComboBox x:Name='CbDlss' Style='{StaticResource DarkCombo}'/>
                                                </StackPanel>
                                                <StackPanel Grid.Row='2' Grid.Column='2'>
                                                    <TextBlock Style='{StaticResource FieldLabel}' Text='DLSS SHARPNESS'/>
                                                    <ComboBox x:Name='CbDlssSharpness' Style='{StaticResource DarkCombo}'/>
                                                </StackPanel>
                                                <StackPanel Grid.Row='2' Grid.Column='4'>
                                                    <TextBlock Style='{StaticResource FieldLabel}' Text='DLSS FRAME GENERATION'/>
                                                    <ComboBox x:Name='CbFrameGen' Style='{StaticResource DarkCombo}'/>
                                                </StackPanel>
                                            </Grid>
                                            <WrapPanel Margin='0,12,0,0'>
                                                <CheckBox x:Name='ChkDebugHud' Style='{StaticResource ToggleSwitch}' Content='Show Title FPS / Debug HUD (VICTORY_DEBUG_HUD)' Margin='0,0,16,6'/>
                                                <CheckBox x:Name='ChkFullscreen' Style='{StaticResource ToggleSwitch}' Content='Borderless Fullscreen (VICTORY_FULLSCREEN)' Margin='0,0,16,6'/>
                                                <CheckBox x:Name='ChkFullscreenOpt' Style='{StaticResource ToggleSwitch}' Content='Fullscreen Optimizations (Independent Flip)' Margin='0,0,16,6'/>
                                                <CheckBox x:Name='ChkMouseCapture' Style='{StaticResource ToggleSwitch}' Content='Capture Mouse Look (VICTORY_MOUSE_CAPTURE)' Margin='0,0,16,6'/>
                                                <CheckBox x:Name='ChkImeEnglish' Style='{StaticResource ToggleSwitch}' Content='English Keyboard IME (VICTORY_IME_ENGLISH)' Margin='0,0,16,6'/>
                                                <CheckBox x:Name='ChkSkipBink' Style='{StaticResource ToggleSwitch}' Content='Skip Intro Movies (VICTORY_SKIP_BINK)' Margin='0,0,0,6'/>
                                            </WrapPanel>
                                            <StackPanel Orientation='Horizontal' Margin='0,12,0,0' VerticalAlignment='Center'>
                                                <Button x:Name='BtnDownloadSdkSet' Style='{StaticResource GlassBtn}' Height='32' Padding='14,0' Content='DOWNLOAD FRAME GEN SDK (~70 MB)' FontSize='11.5' Margin='0,0,12,0'/>
                                                <TextBlock x:Name='TxtSdkStatusSet' Text='NVIDIA Streamline SDK: checking...' FontFamily='{StaticResource MonoFont}' FontSize='11.5' Foreground='#9AA8C4' VerticalAlignment='Center'/>
                                            </StackPanel>
                                        </StackPanel>
                                    </Border>
                                </TabItem>

                                <TabItem Header='SSR, Lighting &amp; RT'>
                                    <Border Background='#131824' BorderBrush='#252E42' BorderThickness='1' CornerRadius='12' Padding='18'>
                                        <StackPanel>
                                            <TextBlock Style='{StaticResource SectionTitle}' Text='SSR, LIGHTING, AMBIENT, AO &amp; RAY TRACING'/>
                                            <Grid>
                                                <Grid.ColumnDefinitions>
                                                    <ColumnDefinition Width='*'/>
                                                    <ColumnDefinition Width='14'/>
                                                    <ColumnDefinition Width='*'/>
                                                    <ColumnDefinition Width='14'/>
                                                    <ColumnDefinition Width='*'/>
                                                </Grid.ColumnDefinitions>
                                                <Grid.RowDefinitions>
                                                    <RowDefinition Height='Auto'/>
                                                    <RowDefinition Height='12'/>
                                                    <RowDefinition Height='Auto'/>
                                                </Grid.RowDefinitions>

                                                <StackPanel Grid.Row='0' Grid.Column='0'>
                                                    <TextBlock Style='{StaticResource FieldLabel}' Text='AMBIENT LEVEL'/>
                                                    <ComboBox x:Name='CbAmbientLevel' Style='{StaticResource DarkCombo}'/>
                                                </StackPanel>
                                                <StackPanel Grid.Row='0' Grid.Column='2'>
                                                    <TextBlock Style='{StaticResource FieldLabel}' Text='AMBIENT AIR (VICTORY_AMBIENT_AIR)'/>
                                                    <ComboBox x:Name='CbAmbientAir' Style='{StaticResource DarkCombo}'/>
                                                </StackPanel>
                                                <StackPanel Grid.Row='0' Grid.Column='4'>
                                                    <TextBlock Style='{StaticResource FieldLabel}' Text='REFLECTION ESTIMATE (DISABLED FOR STABLE GLOSSY SURFACES)'/>
                                                    <ComboBox x:Name='CbAmbientSpecular' Style='{StaticResource DarkCombo}'/>
                                                </StackPanel>

                                                <StackPanel Grid.Row='2' Grid.Column='0' Grid.ColumnSpan='5'>
                                                    <TextBlock Style='{StaticResource FieldLabel}' Text='DEPTH AO SHADE (strength,radius)'/>
                                                    <ComboBox x:Name='CbAmbientShade' Style='{StaticResource DarkCombo}'/>
                                                </StackPanel>
                                            </Grid>
                                            <WrapPanel Margin='0,12,0,0'>
                                                <CheckBox x:Name='ChkSsrEnabled' Style='{StaticResource ToggleSwitch}' Content='Screen-Space Reflections (SSR)' Margin='0,0,18,6'/>
                                                <CheckBox x:Name='ChkAmbientOnce' Style='{StaticResource ToggleSwitch}' Content='Single-Bounce Light (Prevent Scene Flash)' Margin='0,0,18,6'/>
                                                <CheckBox x:Name='ChkAmbientSpecularAlpha' Style='{StaticResource ToggleSwitch}' Content='Glass &amp; Alpha Specular (disabled)' IsEnabled='False' Margin='0,0,18,6'/>
                                                <CheckBox x:Name='ChkRays' Style='{StaticResource ToggleSwitch}' Content='Enable Ray Tracing (BVH + ActivateRays + RT Resolve)' Margin='0,0,18,6'/>
                                                <CheckBox x:Name='ChkBvhQuarantine' Style='{StaticResource ToggleSwitch}' Content='BVH Quarantine (VICTORY_BVH_QUARANTINE)' Margin='0,0,0,6'/>
                                            </WrapPanel>
                                        </StackPanel>
                                    </Border>
                                </TabItem>

                                <TabItem Header='Memory &amp; VRAM'>
                                    <Border Background='#131824' BorderBrush='#252E42' BorderThickness='1' CornerRadius='12' Padding='18'>
                                        <StackPanel>
                                            <TextBlock Style='{StaticResource SectionTitle}' Text='MEMORY, VRAM, CARD POOL &amp; TEXTURE STREAMING'/>
                                            <Grid>
                                                <Grid.ColumnDefinitions>
                                                    <ColumnDefinition Width='*'/>
                                                    <ColumnDefinition Width='14'/>
                                                    <ColumnDefinition Width='*'/>
                                                    <ColumnDefinition Width='14'/>
                                                    <ColumnDefinition Width='*'/>
                                                </Grid.ColumnDefinitions>
                                                <Grid.RowDefinitions>
                                                    <RowDefinition Height='Auto'/>
                                                    <RowDefinition Height='12'/>
                                                    <RowDefinition Height='Auto'/>
                                                    <RowDefinition Height='12'/>
                                                    <RowDefinition Height='Auto'/>
                                                    <RowDefinition Height='12'/>
                                                    <RowDefinition Height='Auto'/>
                                                </Grid.RowDefinitions>

                                                <StackPanel Grid.Row='0' Grid.Column='0'>
                                                    <TextBlock Style='{StaticResource FieldLabel}' Text='PC MEMORY BUDGET GB'/>
                                                    <ComboBox x:Name='CbPcMemGb' Style='{StaticResource DarkCombo}'/>
                                                </StackPanel>
                                                <StackPanel Grid.Row='0' Grid.Column='2'>
                                                    <TextBlock Style='{StaticResource FieldLabel}' Text='CARD BUFFER MIN (MB)'/>
                                                    <ComboBox x:Name='CbCardMinMb' Style='{StaticResource DarkCombo}'/>
                                                </StackPanel>
                                                <StackPanel Grid.Row='0' Grid.Column='4'>
                                                    <TextBlock Style='{StaticResource FieldLabel}' Text='CARD BUFFER MAX POOL (MB)'/>
                                                    <ComboBox x:Name='CbCardMb' Style='{StaticResource DarkCombo}'/>
                                                </StackPanel>

                                                <StackPanel Grid.Row='2' Grid.Column='0'>
                                                    <TextBlock Style='{StaticResource FieldLabel}' Text='CARD WINDOWS (MB)'/>
                                                    <ComboBox x:Name='CbCardWinMb' Style='{StaticResource DarkCombo}'/>
                                                </StackPanel>
                                                <StackPanel Grid.Row='2' Grid.Column='2'>
                                                    <TextBlock Style='{StaticResource FieldLabel}' Text='TEXTURE BUDGET (MB)'/>
                                                    <ComboBox x:Name='CbTexBudgetMb' Style='{StaticResource DarkCombo}'/>
                                                </StackPanel>
                                                <StackPanel Grid.Row='2' Grid.Column='4'>
                                                    <TextBlock Style='{StaticResource FieldLabel}' Text='TEXTURE ROOM PERCENT'/>
                                                    <ComboBox x:Name='CbTexRoomPct' Style='{StaticResource DarkCombo}'/>
                                                </StackPanel>

                                                <StackPanel Grid.Row='4' Grid.Column='0'>
                                                    <TextBlock Style='{StaticResource FieldLabel}' Text='TEXTURE STAGE BUDGET (MB)'/>
                                                    <ComboBox x:Name='CbTexStageMb' Style='{StaticResource DarkCombo}'/>
                                                </StackPanel>
                                                <StackPanel Grid.Row='4' Grid.Column='2'>
                                                    <TextBlock Style='{StaticResource FieldLabel}' Text='TEXTURE STAGE BUDGET (MS)'/>
                                                    <ComboBox x:Name='CbTexStageMs' Style='{StaticResource DarkCombo}'/>
                                                </StackPanel>
                                                <StackPanel Grid.Row='4' Grid.Column='4'>
                                                    <TextBlock Style='{StaticResource FieldLabel}' Text='EARLY TEXTURES WINDOW (MS)'/>
                                                    <ComboBox x:Name='CbEarlyTexMs' Style='{StaticResource DarkCombo}'/>
                                                </StackPanel>

                                                <StackPanel Grid.Row='6' Grid.Column='0'>
                                                    <TextBlock Style='{StaticResource FieldLabel}' Text='TEXTURE GATE TIMEOUT (S)'/>
                                                    <ComboBox x:Name='CbTexGateS' Style='{StaticResource DarkCombo}'/>
                                                </StackPanel>
                                                <StackPanel Grid.Row='6' Grid.Column='2'>
                                                    <TextBlock Style='{StaticResource FieldLabel}' Text='TEXTURE SWEEP MODE'/>
                                                    <ComboBox x:Name='CbTexSweep' Style='{StaticResource DarkCombo}'/>
                                                </StackPanel>
                                                <StackPanel Grid.Row='6' Grid.Column='4'>
                                                    <TextBlock Style='{StaticResource FieldLabel}' Text='REBAR GPU UPLOAD'/>
                                                    <ComboBox x:Name='CbGpuUpload' Style='{StaticResource DarkCombo}'/>
                                                </StackPanel>
                                            </Grid>
                                            <WrapPanel Margin='0,12,0,0'>
                                                <CheckBox x:Name='ChkCardBuffers' Style='{StaticResource ToggleSwitch}' Content='Enable Card Buffers' Margin='0,0,18,0'/>
                                                <CheckBox x:Name='ChkTexNoWait' Style='{StaticResource ToggleSwitch}' Content='Texture No-Wait' Margin='0,0,18,0'/>
                                                <CheckBox x:Name='ChkInplace' Style='{StaticResource ToggleSwitch}' Content='In-Place Memory (VICTORY_INPLACE)' Margin='0'/>
                                            </WrapPanel>
                                        </StackPanel>
                                    </Border>
                                </TabItem>

                                <TabItem Header='Workers &amp; Sync'>
                                    <Border Background='#131824' BorderBrush='#252E42' BorderThickness='1' CornerRadius='12' Padding='18'>
                                        <StackPanel>
                                            <TextBlock Style='{StaticResource SectionTitle}' Text='RUNTIME WORKERS, PIPELINES &amp; SYNCHRONIZATION'/>
                                            <Grid>
                                                <Grid.ColumnDefinitions>
                                                    <ColumnDefinition Width='*'/>
                                                    <ColumnDefinition Width='14'/>
                                                    <ColumnDefinition Width='*'/>
                                                    <ColumnDefinition Width='14'/>
                                                    <ColumnDefinition Width='*'/>
                                                </Grid.ColumnDefinitions>
                                                <Grid.RowDefinitions>
                                                    <RowDefinition Height='Auto'/>
                                                    <RowDefinition Height='12'/>
                                                    <RowDefinition Height='Auto'/>
                                                    <RowDefinition Height='12'/>
                                                    <RowDefinition Height='Auto'/>
                                                </Grid.RowDefinitions>

                                                <StackPanel Grid.Row='0' Grid.Column='0'>
                                                    <TextBlock Style='{StaticResource FieldLabel}' Text='FILL WORKERS'/>
                                                    <ComboBox x:Name='CbFillWorkers' Style='{StaticResource DarkCombo}'/>
                                                </StackPanel>
                                                <StackPanel Grid.Row='0' Grid.Column='2'>
                                                    <TextBlock Style='{StaticResource FieldLabel}' Text='PARALLEL WORKERS'/>
                                                    <ComboBox x:Name='CbWorkers' Style='{StaticResource DarkCombo}'/>
                                                </StackPanel>
                                                <StackPanel Grid.Row='0' Grid.Column='4'>
                                                    <TextBlock Style='{StaticResource FieldLabel}' Text='LATE WAIT LISTS'/>
                                                    <ComboBox x:Name='CbLateWaitLists' Style='{StaticResource DarkCombo}'/>
                                                </StackPanel>

                                                <StackPanel Grid.Row='2' Grid.Column='0'>
                                                    <TextBlock Style='{StaticResource FieldLabel}' Text='PIPELINE WAIT MS'/>
                                                    <ComboBox x:Name='CbPipeWaitMs' Style='{StaticResource DarkCombo}'/>
                                                </StackPanel>
                                                <StackPanel Grid.Row='2' Grid.Column='2'>
                                                    <TextBlock Style='{StaticResource FieldLabel}' Text='PIPELINE GATE (S)'/>
                                                    <ComboBox x:Name='CbPipeGateS' Style='{StaticResource DarkCombo}'/>
                                                </StackPanel>
                                                <StackPanel Grid.Row='2' Grid.Column='4'>
                                                    <TextBlock Style='{StaticResource FieldLabel}' Text='PIPELINE WORKERS'/>
                                                    <ComboBox x:Name='CbPipeWorkers' Style='{StaticResource DarkCombo}'/>
                                                </StackPanel>

                                                <StackPanel Grid.Row='4' Grid.Column='0'>
                                                    <TextBlock Style='{StaticResource FieldLabel}' Text='GPU RELAY MODE'/>
                                                    <ComboBox x:Name='CbRelay' Style='{StaticResource DarkCombo}'/>
                                                </StackPanel>
                                                <StackPanel Grid.Row='4' Grid.Column='2'>
                                                    <TextBlock Style='{StaticResource FieldLabel}' Text='DSTORAGE STAGING FLOOR (MB)'/>
                                                    <ComboBox x:Name='CbDstorageStagingMb' Style='{StaticResource DarkCombo}'/>
                                                </StackPanel>
                                            </Grid>
                                            <WrapPanel Margin='0,12,0,0'>
                                                <CheckBox x:Name='ChkParallelPreludes' Style='{StaticResource ToggleSwitch}' Content='Parallel Preludes' Margin='0,0,16,6'/>
                                                <CheckBox x:Name='ChkWideMerge' Style='{StaticResource ToggleSwitch}' Content='Wide Merge' Margin='0,0,16,6'/>
                                                <CheckBox x:Name='ChkWideRefresh' Style='{StaticResource ToggleSwitch}' Content='Wide Refresh' Margin='0,0,16,6'/>
                                                <CheckBox x:Name='ChkIndirectWindow' Style='{StaticResource ToggleSwitch}' Content='Indirect Window' Margin='0,0,16,6'/>
                                                <CheckBox x:Name='ChkBindCache' Style='{StaticResource ToggleSwitch}' Content='Bind Cache' Margin='0,0,16,6'/>
                                                <CheckBox x:Name='ChkDeclareOnce' Style='{StaticResource ToggleSwitch}' Content='Declare Once' Margin='0,0,16,6'/>
                                                <CheckBox x:Name='ChkCardRehashRuns' Style='{StaticResource ToggleSwitch}' Content='Card Rehash Runs' Margin='0,0,16,6'/>
                                                <CheckBox x:Name='ChkJoinCopies' Style='{StaticResource ToggleSwitch}' Content='Join Copies' Margin='0,0,16,6'/>
                                                <CheckBox x:Name='ChkAsyncSubmit' Style='{StaticResource ToggleSwitch}' Content='Async Submit' Margin='0,0,16,6'/>
                                                <CheckBox x:Name='ChkSyncGpu' Style='{StaticResource ToggleSwitch}' Content='Sync GPU' Margin='0,0,16,6'/>
                                                <CheckBox x:Name='ChkSweepEnabled' Style='{StaticResource ToggleSwitch}' Content='Retired Copy Sweep' Margin='0,0,16,6'/>
                                                <CheckBox x:Name='ChkShaderOpt' Style='{StaticResource ToggleSwitch}' Content='Shader IR Passes (VICTORY_SHADER_OPT)' Margin='0,0,16,6'/>
                                                <CheckBox x:Name='ChkWaveWhy' Style='{StaticResource ToggleSwitch}' Content='Log Wave64 Diagnostics' Margin='0,0,16,6'/>
                                                <CheckBox x:Name='ChkThreadTicket' Style='{StaticResource ToggleSwitch}' Content='NVIDIA Thread Ticket (VICTORY_THREAD_TICKET)' Margin='0,0,16,6'/>
                                                <CheckBox x:Name='ChkRawViewClamp' Style='{StaticResource ToggleSwitch}' Content='Clamp Raw Buffer Views (VICTORY_RAW_VIEW_CLAMP)' Margin='0,0,16,6'/>
                                                <CheckBox x:Name='ChkEarlyDepth' Style='{StaticResource ToggleSwitch}' Content='Console Early Depth Test (VICTORY_EARLY_DEPTH)' Margin='0,0,16,6'/>
                                                <CheckBox x:Name='ChkWaterLight' Style='{StaticResource ToggleSwitch}' Content='Tiled Water Light (VICTORY_WATER_LIGHT)' Margin='0,0,0,6'/>
                                            </WrapPanel>
                                        </StackPanel>
                                    </Border>
                                </TabItem>

                                <TabItem Header='Diagnostics'>
                                    <Border Background='#131824' BorderBrush='#252E42' BorderThickness='1' CornerRadius='12' Padding='18'>
                                        <StackPanel>
                                            <TextBlock Style='{StaticResource SectionTitle}' Text='DIAGNOSTICS &amp; CUSTOM ENVIRONMENT OVERRIDES'/>
                                            <Grid>
                                                <Grid.ColumnDefinitions>
                                                    <ColumnDefinition Width='*'/>
                                                    <ColumnDefinition Width='14'/>
                                                    <ColumnDefinition Width='*'/>
                                                    <ColumnDefinition Width='14'/>
                                                    <ColumnDefinition Width='*'/>
                                                </Grid.ColumnDefinitions>
                                                <StackPanel Grid.Column='0'>
                                                    <TextBlock Style='{StaticResource FieldLabel}' Text='LOG FILTER (VICTORY_LOG)'/>
                                                    <ComboBox x:Name='CbLogFilter' Style='{StaticResource DarkCombo}'/>
                                                </StackPanel>
                                                <StackPanel Grid.Column='2'>
                                                    <TextBlock Style='{StaticResource FieldLabel}' Text='LEAVE OUT SHADER HASHES (VICTORY_LEAVE_OUT)'/>
                                                    <ComboBox x:Name='CbLeaveOut' Style='{StaticResource DarkCombo}'/>
                                                </StackPanel>
                                                <StackPanel Grid.Column='4'>
                                                    <TextBlock Style='{StaticResource FieldLabel}' Text='DIAGNOSTIC SKIP HASHES (VICTORY_SKIP_PIPELINES)'/>
                                                    <ComboBox x:Name='CbSkipPipelines' Style='{StaticResource DarkCombo}'/>
                                                </StackPanel>
                                            </Grid>
                                            <WrapPanel Margin='0,12,0,10'>
                                                <CheckBox x:Name='ChkMemProfile' Style='{StaticResource ToggleSwitch}' Content='Memory Profiler + CSV' Margin='0,0,16,6'/>
                                                <CheckBox x:Name='ChkD3dDebug' Style='{StaticResource ToggleSwitch}' Content='D3D12 Debug Layer' Margin='0,0,16,6'/>
                                                <CheckBox x:Name='ChkD3dGbv' Style='{StaticResource ToggleSwitch}' Content='D3D12 GBV' Margin='0,0,16,6'/>
                                                <CheckBox x:Name='ChkD3dDred' Style='{StaticResource ToggleSwitch}' Content='D3D12 DRED' Margin='0,0,16,6'/>
                                                <CheckBox x:Name='ChkD3dWarp' Style='{StaticResource ToggleSwitch}' Content='WARP Software Adapter' Margin='0,0,16,6'/>
                                                <CheckBox x:Name='ChkGpuTiming' Style='{StaticResource ToggleSwitch}' Content='Per-Pipeline GPU Timing' Margin='0,0,0,6'/>
                                            </WrapPanel>
                                            <TextBlock Style='{StaticResource FieldLabel}' Text='CUSTOM ENV OVERRIDES (one KEY=VALUE per line, applied last)'/>
                                            <TextBox x:Name='TxtCustomEnv' Height='72' AcceptsReturn='True' VerticalScrollBarVisibility='Auto'
                                                     Foreground='#E6EDF8' Background='#141924' BorderBrush='#2E374D' BorderThickness='1'
                                                     CaretBrush='#00E5A3' Padding='10,6' FontFamily='{StaticResource MonoFont}' FontSize='11.5'/>
                                        </StackPanel>
                                    </Border>
                                </TabItem>
                            </TabControl>
                        </StackPanel>
                    </ScrollViewer>
                </Grid>

                <!-- ADD PROFILE PAGE -->
                <Grid x:Name='PageAddGame' Visibility='Collapsed' Background='#ED0D1119'>
                    <Border MaxWidth='620' VerticalAlignment='Center' Background='#131824' BorderBrush='#2A344B' BorderThickness='1' CornerRadius='14' Padding='28'>
                        <StackPanel>
                            <TextBlock Text='ADD APPLICATION PROFILE' FontFamily='{StaticResource DisplayFont}' FontWeight='Bold' FontSize='24' Foreground='#F4F7FC'/>
                            <TextBlock Text='Creates an isolated compatibility profile with its own exclusive graphics, memory, runtime, cache, and log configuration.'
                                       FontFamily='{StaticResource BodyFont}' FontSize='12.5' Foreground='#8F9CB5' Margin='0,4,0,18' TextWrapping='Wrap'/>

                            <TextBlock Style='{StaticResource FieldLabel}' Text='PROFILE NAME'/>
                            <TextBox x:Name='TxtAddName' Style='{StaticResource DarkTextBox}' Margin='0,0,0,12'/>

                            <Grid Margin='0,0,0,12'>
                                <Grid.ColumnDefinitions>
                                    <ColumnDefinition Width='2*'/>
                                    <ColumnDefinition Width='12'/>
                                    <ColumnDefinition Width='*'/>
                                </Grid.ColumnDefinitions>
                                <StackPanel Grid.Column='0'>
                                    <TextBlock Style='{StaticResource FieldLabel}' Text='SUBTITLE'/>
                                    <TextBox x:Name='TxtAddSubtitle' Style='{StaticResource DarkTextBox}'/>
                                </StackPanel>
                                <StackPanel Grid.Column='2'>
                                    <TextBlock Style='{StaticResource FieldLabel}' Text='TARGET HARDWARE'/>
                                    <ComboBox x:Name='CbAddConsole' Style='{StaticResource DarkCombo}'/>
                                </StackPanel>
                            </Grid>

                            <TextBlock Style='{StaticResource FieldLabel}' Text='TARGET EXECUTABLE (.EXE)'/>
                            <Grid Margin='0,0,0,12'>
                                <Grid.ColumnDefinitions>
                                    <ColumnDefinition Width='*'/>
                                    <ColumnDefinition Width='8'/>
                                    <ColumnDefinition Width='Auto'/>
                                </Grid.ColumnDefinitions>
                                <TextBox x:Name='TxtAddExe' Style='{StaticResource DarkTextBox}' Grid.Column='0'/>
                                <Button x:Name='BtnAddBrowseExe' Style='{StaticResource GlassBtn}' Grid.Column='2' Height='34' Padding='14,0' Content='LOCATE EXE' FontSize='11.5'/>
                            </Grid>

                            <TextBlock Style='{StaticResource FieldLabel}' Text='CUSTOM BACKGROUND ART (OPTIONAL)'/>
                            <Grid Margin='0,0,0,12'>
                                <Grid.ColumnDefinitions>
                                    <ColumnDefinition Width='*'/>
                                    <ColumnDefinition Width='8'/>
                                    <ColumnDefinition Width='Auto'/>
                                </Grid.ColumnDefinitions>
                                <TextBox x:Name='TxtAddBg' Style='{StaticResource DarkTextBox}' Grid.Column='0'/>
                                <Button x:Name='BtnAddBrowseBg' Style='{StaticResource GlassBtn}' Grid.Column='2' Height='34' Padding='14,0' Content='BROWSE' FontSize='11.5'/>
                            </Grid>

                            <TextBlock Style='{StaticResource FieldLabel}' Text='CUSTOM LOGO PNG (OPTIONAL)'/>
                            <Grid Margin='0,0,0,22'>
                                <Grid.ColumnDefinitions>
                                    <ColumnDefinition Width='*'/>
                                    <ColumnDefinition Width='8'/>
                                    <ColumnDefinition Width='Auto'/>
                                </Grid.ColumnDefinitions>
                                <TextBox x:Name='TxtAddLogo' Style='{StaticResource DarkTextBox}' Grid.Column='0'/>
                                <Button x:Name='BtnAddBrowseLogo' Style='{StaticResource GlassBtn}' Grid.Column='2' Height='34' Padding='14,0' Content='BROWSE' FontSize='11.5'/>
                            </Grid>

                            <StackPanel Orientation='Horizontal' HorizontalAlignment='Right'>
                                <Button x:Name='BtnAddCancel' Style='{StaticResource GlassBtn}' Height='38' Padding='18,0' Content='CANCEL' FontSize='12' Margin='0,0,10,0'/>
                                <Button x:Name='BtnAddConfirm' Style='{StaticResource PlayPillBtn}' Height='38' Padding='24,0' Content='ADD GAME' FontSize='13'/>
                            </StackPanel>
                        </StackPanel>
                    </Border>
                </Grid>

                <!-- LOGS PAGE -->
                <Grid x:Name='PageLogs' Visibility='Collapsed' Background='#ED0D1119' Margin='0'>
                    <Grid Margin='32,22'>
                        <Grid.RowDefinitions>
                            <RowDefinition Height='Auto'/>
                            <RowDefinition Height='12'/>
                            <RowDefinition Height='*'/>
                        </Grid.RowDefinitions>
                        <DockPanel Grid.Row='0'>
                            <StackPanel DockPanel.Dock='Left'>
                                <TextBlock Text='RUNTIME LOG' FontFamily='{StaticResource DisplayFont}' FontWeight='Bold' FontSize='26' Foreground='#F4F7FC'/>
                                <TextBlock x:Name='TxtLogSubtitle' Text='' FontFamily='{StaticResource MonoFont}' FontSize='11.5' Foreground='#8F9CB5'/>
                            </StackPanel>
                            <StackPanel DockPanel.Dock='Right' Orientation='Horizontal' HorizontalAlignment='Right' VerticalAlignment='Center'>
                                <Button x:Name='BtnLogBack' Style='{StaticResource GlassBtn}' Height='34' Padding='14,0' Content='HOME' FontSize='12' Margin='0,0,8,0'/>
                                <Button x:Name='BtnRefreshLog' Style='{StaticResource GlassBtn}' Height='34' Padding='14,0' Content='REFRESH' FontSize='12' Margin='0,0,8,0'/>
                                <Button x:Name='BtnOpenLogs' Style='{StaticResource GlassBtn}' Height='34' Padding='14,0' Content='OPEN FOLDER' FontSize='12'/>
                            </StackPanel>
                        </DockPanel>
                        <Border Grid.Row='2' Background='#0A0D14' BorderBrush='#232B3E' BorderThickness='1' CornerRadius='10' Padding='14'>
                            <ScrollViewer VerticalScrollBarVisibility='Auto' HorizontalScrollBarVisibility='Auto'>
                                <TextBlock x:Name='TxtLogBox' FontFamily='{StaticResource MonoFont}' FontSize='11' Foreground='#B7C4DC' TextWrapping='NoWrap'/>
                            </ScrollViewer>
                        </Border>
                    </Grid>
                </Grid>
            </Grid>
        </Grid>
    </Border>
</Window>";

            var win = (Window)XamlReader.Parse(xaml);

            var titleBar = (Border)win.FindName("TitleBar");
            titleBar.MouseLeftButtonDown += (s, e) => { if (e.LeftButton == MouseButtonState.Pressed) win.DragMove(); };
            ((Button)win.FindName("BtnMin")).Click += (s, e) => win.WindowState = WindowState.Minimized;
            ((Button)win.FindName("BtnClose")).Click += (s, e) => { SaveStore(); win.Close(); };

            RailGamesPanel = (StackPanel)win.FindName("RailGamesPanel");
            PageHome = (Grid)win.FindName("PageHome");
            PageSettings = (Grid)win.FindName("PageSettings");
            PageAddGame = (Grid)win.FindName("PageAddGame");
            PageLogs = (Grid)win.FindName("PageLogs");

            ImgHeroBg = (Image)win.FindName("ImgHeroBg");
            ImgGameLogo = (Image)win.FindName("ImgGameLogo");
            PanelTitleText = (StackPanel)win.FindName("PanelTitleText");
            PanelInlineRename = (StackPanel)win.FindName("PanelInlineRename");
            TxtTopTitle = (TextBlock)win.FindName("TxtTopTitle");
            TxtTopSub = (TextBlock)win.FindName("TxtTopSub");
            TxtGameTitle = (TextBlock)win.FindName("TxtGameTitle");
            TxtGameSubtitle = (TextBlock)win.FindName("TxtGameSubtitle");
            TxtExeBadge = (TextBlock)win.FindName("TxtExeBadge");
            TxtInlineRename = (TextBox)win.FindName("TxtInlineRename");
            TxtHomeStatus = (TextBlock)win.FindName("TxtHomeStatus");
            TxtSettingsGameBanner = (TextBlock)win.FindName("TxtSettingsGameBanner");
            TxtLogSubtitle = (TextBlock)win.FindName("TxtLogSubtitle");
            TxtLogBox = (TextBlock)win.FindName("TxtLogBox");

            BtnPlay = (Button)win.FindName("BtnPlay");
            BtnLocateHome = (Button)win.FindName("BtnLocateHome");
            BtnWarmHome = (Button)win.FindName("BtnWarmHome");
            BtnDownloadSdkHome = (Button)win.FindName("BtnDownloadSdkHome");
            BtnDownloadSdkSet = (Button)win.FindName("BtnDownloadSdkSet");
            TxtSdkStatusSet = (TextBlock)win.FindName("TxtSdkStatusSet");
            BtnDeleteGame = (Button)win.FindName("BtnDeleteGame");
            BtnRenameHome = (Button)win.FindName("BtnRenameHome");
            PrgPrecompile = (ProgressBar)win.FindName("PrgPrecompile");

            // Settings refs
            TxtSetName = (TextBox)win.FindName("TxtSetName");
            TxtSetSubtitle = (TextBox)win.FindName("TxtSetSubtitle");
            TxtSetExe = (TextBox)win.FindName("TxtSetExe");
            TxtSetTitleArgs = (TextBox)win.FindName("TxtSetTitleArgs");
            TxtSetBg = (TextBox)win.FindName("TxtSetBg");
            TxtSetLogo = (TextBox)win.FindName("TxtSetLogo");
            TxtSetCacheDir = (TextBox)win.FindName("TxtSetCacheDir");
            TxtSetDataDir = (TextBox)win.FindName("TxtSetDataDir");
            CbWarmJobs = (ComboBox)win.FindName("CbWarmJobs");
            CbConsole = (ComboBox)win.FindName("CbConsole");
            CbUnimpl = (ComboBox)win.FindName("CbUnimpl");
            ChkStrict = (CheckBox)win.FindName("ChkStrict");
            ChkClear = (CheckBox)win.FindName("ChkClear");
            ChkWarm = (CheckBox)win.FindName("ChkWarm");
            ChkWarmNoPipelines = (CheckBox)win.FindName("ChkWarmNoPipelines");

            CbOutputRes = (ComboBox)win.FindName("CbOutputRes");
            CbDisplayMode = (ComboBox)win.FindName("CbDisplayMode");
            CbDlssSharpness = (ComboBox)win.FindName("CbDlssSharpness");
            CbFps = (ComboBox)win.FindName("CbFps");
            CbDlss = (ComboBox)win.FindName("CbDlss");
            CbFrameGen = (ComboBox)win.FindName("CbFrameGen");
            ChkDebugHud = (CheckBox)win.FindName("ChkDebugHud");
            ChkFullscreen = (CheckBox)win.FindName("ChkFullscreen");
            ChkFullscreenOpt = (CheckBox)win.FindName("ChkFullscreenOpt");
            ChkMouseCapture = (CheckBox)win.FindName("ChkMouseCapture");
            ChkImeEnglish = (CheckBox)win.FindName("ChkImeEnglish");
            ChkSkipBink = (CheckBox)win.FindName("ChkSkipBink");

            CbAmbientLevel = (ComboBox)win.FindName("CbAmbientLevel");
            CbAmbientAir = (ComboBox)win.FindName("CbAmbientAir");
            CbAmbientSpecular = (ComboBox)win.FindName("CbAmbientSpecular");
            CbAmbientShade = (ComboBox)win.FindName("CbAmbientShade");
            ChkSsrEnabled = (CheckBox)win.FindName("ChkSsrEnabled");
            ChkAmbientOnce = (CheckBox)win.FindName("ChkAmbientOnce");
            ChkAmbientSpecularAlpha = (CheckBox)win.FindName("ChkAmbientSpecularAlpha");
            ChkAmbientSpecularAlpha.IsEnabled = false;
            ChkRays = (CheckBox)win.FindName("ChkRays");
            ChkBvhQuarantine = (CheckBox)win.FindName("ChkBvhQuarantine");

            CbPcMemGb = (ComboBox)win.FindName("CbPcMemGb");
            CbCardMinMb = (ComboBox)win.FindName("CbCardMinMb");
            CbCardMb = (ComboBox)win.FindName("CbCardMb");
            CbCardWinMb = (ComboBox)win.FindName("CbCardWinMb");
            CbTexBudgetMb = (ComboBox)win.FindName("CbTexBudgetMb");
            CbTexRoomPct = (ComboBox)win.FindName("CbTexRoomPct");
            CbTexStageMb = (ComboBox)win.FindName("CbTexStageMb");
            CbTexStageMs = (ComboBox)win.FindName("CbTexStageMs");
            CbTexGateS = (ComboBox)win.FindName("CbTexGateS");
            CbEarlyTexMs = (ComboBox)win.FindName("CbEarlyTexMs");
            CbTexSweep = (ComboBox)win.FindName("CbTexSweep");
            CbGpuUpload = (ComboBox)win.FindName("CbGpuUpload");
            ChkCardBuffers = (CheckBox)win.FindName("ChkCardBuffers");
            ChkTexNoWait = (CheckBox)win.FindName("ChkTexNoWait");
            ChkInplace = (CheckBox)win.FindName("ChkInplace");

            CbFillWorkers = (ComboBox)win.FindName("CbFillWorkers");
            CbWorkers = (ComboBox)win.FindName("CbWorkers");
            CbLateWaitLists = (ComboBox)win.FindName("CbLateWaitLists");
            CbPipeWaitMs = (ComboBox)win.FindName("CbPipeWaitMs");
            CbPipeGateS = (ComboBox)win.FindName("CbPipeGateS");
            CbPipeWorkers = (ComboBox)win.FindName("CbPipeWorkers");
            CbDstorageStagingMb = (ComboBox)win.FindName("CbDstorageStagingMb");
            CbRelay = (ComboBox)win.FindName("CbRelay");
            ChkParallelPreludes = (CheckBox)win.FindName("ChkParallelPreludes");
            ChkWideMerge = (CheckBox)win.FindName("ChkWideMerge");
            ChkWideRefresh = (CheckBox)win.FindName("ChkWideRefresh");
            ChkIndirectWindow = (CheckBox)win.FindName("ChkIndirectWindow");
            ChkBindCache = (CheckBox)win.FindName("ChkBindCache");
            ChkDeclareOnce = (CheckBox)win.FindName("ChkDeclareOnce");
            ChkCardRehashRuns = (CheckBox)win.FindName("ChkCardRehashRuns");
            ChkJoinCopies = (CheckBox)win.FindName("ChkJoinCopies");
            ChkAsyncSubmit = (CheckBox)win.FindName("ChkAsyncSubmit");
            ChkSyncGpu = (CheckBox)win.FindName("ChkSyncGpu");
            ChkSweepEnabled = (CheckBox)win.FindName("ChkSweepEnabled");
            ChkShaderOpt = (CheckBox)win.FindName("ChkShaderOpt");
            ChkWaveWhy = (CheckBox)win.FindName("ChkWaveWhy");
            ChkThreadTicket = (CheckBox)win.FindName("ChkThreadTicket");
            ChkRawViewClamp = (CheckBox)win.FindName("ChkRawViewClamp");
            ChkEarlyDepth = (CheckBox)win.FindName("ChkEarlyDepth");
            ChkWaterLight = (CheckBox)win.FindName("ChkWaterLight");

            CbLogFilter = (ComboBox)win.FindName("CbLogFilter");
            CbLeaveOut = (ComboBox)win.FindName("CbLeaveOut");
            CbSkipPipelines = (ComboBox)win.FindName("CbSkipPipelines");
            TxtCustomEnv = (TextBox)win.FindName("TxtCustomEnv");
            ChkMemProfile = (CheckBox)win.FindName("ChkMemProfile");
            ChkD3dDebug = (CheckBox)win.FindName("ChkD3dDebug");
            ChkD3dGbv = (CheckBox)win.FindName("ChkD3dGbv");
            ChkD3dDred = (CheckBox)win.FindName("ChkD3dDred");
            ChkD3dWarp = (CheckBox)win.FindName("ChkD3dWarp");
            ChkGpuTiming = (CheckBox)win.FindName("ChkGpuTiming");

            InitCombo(CbConsole, PresetsConsole);
            InitCombo(CbUnimpl, PresetsUnimpl);
            InitCombo(CbWarmJobs, PresetsThreadCounts);
            InitCombo(CbOutputRes, PresetsOutputRes);
            InitCombo(CbDisplayMode, PresetsDisplayMode);
            InitCombo(CbFps, PresetsFps);
            InitCombo(CbDlss, PresetsDlss);
            InitCombo(CbDlssSharpness, PresetsSharpness);
            InitCombo(CbFrameGen, PresetsFrameGen);
            InitCombo(CbAmbientLevel, PresetsAmbientLevel);
            InitCombo(CbAmbientAir, PresetsAmbientAir);
            InitCombo(CbAmbientSpecular, PresetsAmbientSpecular);
            CbAmbientSpecular.IsEnabled = false;
            InitCombo(CbAmbientShade, PresetsAmbientShade);
            InitCombo(CbPcMemGb, PresetsPcMemGb);
            InitCombo(CbCardMinMb, PresetsCardMinMb);
            InitCombo(CbCardMb, PresetsCardMaxMb);
            InitCombo(CbCardWinMb, PresetsCardWinMb);
            InitCombo(CbTexBudgetMb, PresetsTexBudgetMb);
            InitCombo(CbTexRoomPct, PresetsTexRoomPct);
            InitCombo(CbTexStageMb, PresetsTexStageMb);
            InitCombo(CbTexStageMs, PresetsTexStageMs);
            InitCombo(CbEarlyTexMs, PresetsEarlyTexMs);
            InitCombo(CbTexGateS, PresetsGateS);
            InitCombo(CbTexSweep, PresetsTexSweep);
            InitCombo(CbGpuUpload, PresetsGpuUpload);
            InitCombo(CbFillWorkers, PresetsFillWorkers);
            InitCombo(CbWorkers, PresetsThreadCounts);
            InitCombo(CbLateWaitLists, PresetsLateWaitLists);
            InitCombo(CbPipeWaitMs, PresetsPipeWaitMs);
            InitCombo(CbPipeGateS, PresetsGateS);
            InitCombo(CbPipeWorkers, PresetsThreadCounts);
            InitCombo(CbRelay, PresetsRelay);
            InitCombo(CbDstorageStagingMb, PresetsDstorageMb);
            InitCombo(CbLogFilter, PresetsLogFilter);
            InitCombo(CbLeaveOut, PresetsLeaveOut);
            InitCombo(CbSkipPipelines, PresetsSkipPipelines);

            // Add game refs
            TxtAddName = (TextBox)win.FindName("TxtAddName");
            TxtAddSubtitle = (TextBox)win.FindName("TxtAddSubtitle");
            TxtAddExe = (TextBox)win.FindName("TxtAddExe");
            TxtAddBg = (TextBox)win.FindName("TxtAddBg");
            TxtAddLogo = (TextBox)win.FindName("TxtAddLogo");
            CbAddConsole = (ComboBox)win.FindName("CbAddConsole");
            InitCombo(CbAddConsole, PresetsConsole);

            // Rail & Home wiring
            ((Button)win.FindName("BtnAddGameRail")).Click += (s, e) =>
            {
                TxtAddName.Text = "";
                TxtAddSubtitle.Text = "NATIVE D3D12 COMPATIBILITY LAYER";
                TxtAddExe.Text = "";
                TxtAddBg.Text = "";
                TxtAddLogo.Text = "";
                SetComboValue(CbAddConsole, "series-s");
                ShowPage(2);
            };
            ((Button)win.FindName("BtnLocateRail")).Click += (s, e) => LocateGameExeForActive();
            BtnLocateHome.Click += (s, e) => LocateGameExeForActive();
            ((Button)win.FindName("BtnSettingsRail")).Click += (s, e) => { BindSettingsFromActive(); ShowPage(1); };
            ((Button)win.FindName("BtnCustomizeHome")).Click += (s, e) => { BindSettingsFromActive(); ShowPage(1); };
            ((Button)win.FindName("BtnLogsRail")).Click += (s, e) => { RefreshLogPreview(); ShowPage(3); };

            BtnWarmHome.Click += (s, e) => StartLaunch(true);
            BtnPlay.Click += (s, e) => StartLaunch(false);
            BtnDownloadSdkHome.Click += (s, e) => RunDownloadSdkAsync();
            BtnDownloadSdkSet.Click += (s, e) => RunDownloadSdkAsync();
            RefreshSdkStatusUi();

            Action openInlineRename = () =>
            {
                TxtInlineRename.Text = ActiveGame().Name;
                PanelInlineRename.Visibility = Visibility.Visible;
                BtnRenameHome.Visibility = Visibility.Collapsed;
                TxtGameTitle.Visibility = Visibility.Collapsed;
                TxtInlineRename.Focus();
                TxtInlineRename.SelectAll();
            };
            Action closeInlineRename = () =>
            {
                PanelInlineRename.Visibility = Visibility.Collapsed;
                BtnRenameHome.Visibility = Visibility.Visible;
                TxtGameTitle.Visibility = Visibility.Visible;
            };
            Action commitInlineRename = () =>
            {
                var g = ActiveGame();
                if (!string.IsNullOrWhiteSpace(TxtInlineRename.Text))
                {
                    g.Name = TxtInlineRename.Text.Trim();
                    SaveStore();
                }
                closeInlineRename();
                RebuildRail();
                ApplyActiveGameToHome();
            };
            BtnRenameHome.Click += (s, e) => openInlineRename();
            ((Button)win.FindName("BtnRenameSave")).Click += (s, e) => commitInlineRename();
            ((Button)win.FindName("BtnRenameCancel")).Click += (s, e) => closeInlineRename();
            TxtInlineRename.KeyDown += (s, e) =>
            {
                if (e.Key == Key.Enter) { commitInlineRename(); e.Handled = true; }
                else if (e.Key == Key.Escape) { closeInlineRename(); e.Handled = true; }
            };

            // Quick presets write to UI fields of the active game only
            ((Button)win.FindName("BtnPresetBalanced")).Click += (s, e) =>
            {
                SetComboValue(CbConsole, "series-x");
                SetComboValue(CbOutputRes, "2560x1440");
                SetComboValue(CbDisplayMode, "auto");
                SetComboValue(CbDlss, "quality");
                SetComboValue(CbDlssSharpness, "0.45");
                SetComboValue(CbFrameGen, "off");
                SetComboValue(CbFps, "0");
                SetComboValue(CbAmbientLevel, "0.8");
                SetComboValue(CbAmbientSpecular, "off");
                ChkSsrEnabled.IsChecked = false;
            };
            ((Button)win.FindName("BtnPresetPerf")).Click += (s, e) =>
            {
                SetComboValue(CbConsole, "series-x");
                SetComboValue(CbOutputRes, "2560x1440");
                SetComboValue(CbDisplayMode, "auto");
                SetComboValue(CbDlss, "performance");
                SetComboValue(CbDlssSharpness, "0.45");
                SetComboValue(CbFrameGen, "off");
                SetComboValue(CbFps, "0");
                SetComboValue(CbAmbientLevel, "0.8");
                SetComboValue(CbAmbientSpecular, "off");
                ChkSsrEnabled.IsChecked = false;
            };
            ((Button)win.FindName("BtnPreset1440")).Click += (s, e) =>
            {
                SetComboValue(CbConsole, "series-x");
                SetComboValue(CbOutputRes, "3840x2160");
                SetComboValue(CbDisplayMode, "auto");
                SetComboValue(CbDlss, "performance");
                SetComboValue(CbDlssSharpness, "0.45");
                SetComboValue(CbFrameGen, "off");
                SetComboValue(CbFps, "0");
                SetComboValue(CbAmbientLevel, "0.8");
                SetComboValue(CbAmbientSpecular, "off");
                ChkSsrEnabled.IsChecked = false;
            };

            // Settings actions
            ((Button)win.FindName("BtnSetBrowseExe")).Click += (s, e) =>
            {
                string prevExe = TxtSetExe.Text;
                if (PickExe(TxtSetExe) && IsDefaultPlaceholderName(TxtSetName.Text, prevExe))
                {
                    TxtSetName.Text = Path.GetFileName(TxtSetExe.Text);
                }
            };
            ((Button)win.FindName("BtnSetBrowseBg")).Click += (s, e) => PickImage(TxtSetBg, "Select Background Art");
            ((Button)win.FindName("BtnSetClearBg")).Click += (s, e) => TxtSetBg.Text = "";
            ((Button)win.FindName("BtnSetBrowseLogo")).Click += (s, e) => PickImage(TxtSetLogo, "Select Custom Logo (PNG/JPG)");
            ((Button)win.FindName("BtnSetClearLogo")).Click += (s, e) => TxtSetLogo.Text = "";

            ((Button)win.FindName("BtnResetDefaults")).Click += (s, e) =>
            {
                var g = ActiveGame();
                var fresh = new GameEntry
                {
                    Id = g.Id,
                    Name = g.Name,
                    Subtitle = g.Subtitle,
                    ExePath = g.ExePath,
                    BackgroundPath = g.BackgroundPath,
                    LogoPath = g.LogoPath,
                    CacheDir = GetDefaultCacheDir(g),
                    DataDir = GetDefaultDataDir(g)
                };
                int idx = Store.Games.FindIndex(x => x.Id == g.Id);
                if (idx >= 0) Store.Games[idx] = fresh;
                SaveStore();
                BindSettingsFromActive();
            };

            BtnDeleteGame.Click += (s, e) =>
            {
                if (Store.Games.Count <= 1) return;
                var g = ActiveGame();
                var res = MessageBox.Show("Remove profile '" + g.Name + "' from the launcher?\n(Game files on disk are never deleted.)",
                    "Remove Game", MessageBoxButton.YesNo, MessageBoxImage.Question);
                if (res == MessageBoxResult.Yes)
                {
                    Store.Games.RemoveAll(x => x.Id == g.Id);
                    Store.SelectedId = Store.Games[0].Id;
                    SaveStore();
                    RebuildRail();
                    ApplyActiveGameToHome();
                    ShowPage(0);
                }
            };

            ((Button)win.FindName("BtnSetCancel")).Click += (s, e) => ShowPage(0);
            ((Button)win.FindName("BtnSetSaveBack")).Click += (s, e) =>
            {
                SaveSettingsToActive();
                RebuildRail();
                ApplyActiveGameToHome();
                ShowPage(0);
            };

            // Add game actions
            ((Button)win.FindName("BtnAddBrowseExe")).Click += (s, e) =>
            {
                string prevExe = TxtAddExe.Text;
                if (PickExe(TxtAddExe) && IsDefaultPlaceholderName(TxtAddName.Text, prevExe))
                {
                    TxtAddName.Text = Path.GetFileName(TxtAddExe.Text);
                }
            };
            ((Button)win.FindName("BtnAddBrowseBg")).Click += (s, e) => PickImage(TxtAddBg, "Select Background Art");
            ((Button)win.FindName("BtnAddBrowseLogo")).Click += (s, e) => PickImage(TxtAddLogo, "Select Custom Logo");
            ((Button)win.FindName("BtnAddCancel")).Click += (s, e) => ShowPage(0);
            ((Button)win.FindName("BtnAddConfirm")).Click += (s, e) =>
            {
                string exe = TxtAddExe.Text.Trim();
                if (string.IsNullOrEmpty(exe) || !File.Exists(exe))
                {
                    MessageBox.Show("Please locate a valid target executable (.exe).", "Add Profile", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }
                string name = string.IsNullOrWhiteSpace(TxtAddName.Text) ? Path.GetFileName(exe) : TxtAddName.Text.Trim();
                string console = CbAddConsole.SelectedItem != null ? CbAddConsole.SelectedItem.ToString() : "series-x";
                string sub = string.IsNullOrWhiteSpace(TxtAddSubtitle.Text)
                    ? "NATIVE D3D12 COMPATIBILITY LAYER"
                    : TxtAddSubtitle.Text.Trim();
                var entry = new GameEntry
                {
                    Id = "game-" + DateTime.UtcNow.Ticks,
                    Name = name,
                    Subtitle = sub,
                    ConsoleProfile = console,
                    ExePath = exe,
                    BackgroundPath = TxtAddBg.Text.Trim(),
                    LogoPath = TxtAddLogo.Text.Trim()
                };
                entry.CacheDir = GetDefaultCacheDir(entry);
                entry.DataDir = GetDefaultDataDir(entry);
                NormalizeGame(entry);
                Store.Games.Add(entry);
                Store.SelectedId = entry.Id;
                SaveStore();
                RebuildRail();
                ApplyActiveGameToHome();
                ShowPage(0);
            };

            // Logs actions
            ((Button)win.FindName("BtnLogBack")).Click += (s, e) => ShowPage(0);
            ((Button)win.FindName("BtnRefreshLog")).Click += (s, e) => RefreshLogPreview();
            ((Button)win.FindName("BtnOpenLogs")).Click += (s, e) =>
            {
                string dir = Path.Combine(ConfigDir, "logs");
                Directory.CreateDirectory(dir);
                Process.Start("explorer.exe", dir);
            };

            return win;
        }

        private static void ShowPage(int page)
        {
            PageHome.Visibility = page == 0 ? Visibility.Visible : Visibility.Collapsed;
            PageSettings.Visibility = page == 1 ? Visibility.Visible : Visibility.Collapsed;
            PageAddGame.Visibility = page == 2 ? Visibility.Visible : Visibility.Collapsed;
            PageLogs.Visibility = page == 3 ? Visibility.Visible : Visibility.Collapsed;
        }

        private static void RebuildRail()
        {
            RailGamesPanel.Children.Clear();
            foreach (var g in Store.Games)
            {
                bool active = g.Id == Store.SelectedId;
                var btn = new Button
                {
                    Width = 44,
                    Height = 44,
                    Margin = new Thickness(0, 0, 0, 8),
                    ToolTip = g.Name,
                    Cursor = Cursors.Hand,
                    BorderThickness = new Thickness(active ? 2 : 1),
                    BorderBrush = (Brush)new BrushConverter().ConvertFrom(active ? "#00E5A3" : "#2E374F"),
                    Background = (Brush)new BrushConverter().ConvertFrom("#182032"),
                    Foreground = (Brush)new BrushConverter().ConvertFrom("#F3F6FC"),
                    FontWeight = FontWeights.Bold,
                    FontSize = 13
                };

                string tag = g.Name.Length >= 2 ? g.Name.Substring(0, 2).ToUpperInvariant() : g.Name.ToUpperInvariant();
                if (!string.IsNullOrEmpty(g.LogoPath) && File.Exists(g.LogoPath))
                {
                    try
                    {
                        var img = new Image { Source = LoadBitmap(g.LogoPath), Stretch = Stretch.Uniform, Margin = new Thickness(4) };
                        btn.Content = img;
                    }
                    catch { btn.Content = tag; }
                }
                else
                {
                    btn.Content = tag;
                }

                string id = g.Id;
                btn.Click += (s, e) =>
                {
                    Store.SelectedId = id;
                    SaveStore();
                    RebuildRail();
                    ApplyActiveGameToHome();
                    ShowPage(0);
                };
                RailGamesPanel.Children.Add(btn);
            }
        }

        private static BitmapImage LoadBitmap(string path)
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.UriSource = new Uri(path, UriKind.Absolute);
            bmp.EndInit();
            return bmp;
        }

        private static void ApplyActiveGameToHome()
        {
            var g = ActiveGame();
            string exeName = !string.IsNullOrEmpty(g.ExePath) ? Path.GetFileName(g.ExePath) : "No executable selected";
            TxtTopTitle.Text = "PROJECT BEACHES";
            TxtTopSub.Text = string.Format("// {0} · {1}", exeName, g.ConsoleProfile.ToUpperInvariant());
            TxtExeBadge.Text = "EXE TO EXECUTE: " + exeName;
            PanelInlineRename.Visibility = Visibility.Collapsed;
            BtnRenameHome.Visibility = Visibility.Visible;
            TxtGameTitle.Visibility = Visibility.Visible;

            if (!string.IsNullOrEmpty(g.BackgroundPath) && File.Exists(g.BackgroundPath))
            {
                try { ImgHeroBg.Source = LoadBitmap(g.BackgroundPath); }
                catch { ImgHeroBg.Source = null; }
            }
            else
            {
                ImgHeroBg.Source = null;
            }

            if (!string.IsNullOrEmpty(g.LogoPath) && File.Exists(g.LogoPath))
            {
                try
                {
                    ImgGameLogo.Source = LoadBitmap(g.LogoPath);
                    ImgGameLogo.Visibility = Visibility.Visible;
                    PanelTitleText.Visibility = Visibility.Collapsed;
                }
                catch
                {
                    ImgGameLogo.Visibility = Visibility.Collapsed;
                    PanelTitleText.Visibility = Visibility.Visible;
                }
            }
            else
            {
                ImgGameLogo.Visibility = Visibility.Collapsed;
                PanelTitleText.Visibility = Visibility.Visible;
                TxtGameTitle.Text = g.Name;
                TxtGameSubtitle.Text = g.Subtitle;
            }

            bool hasExe = !string.IsNullOrEmpty(g.ExePath) && File.Exists(g.ExePath);
            BtnLocateHome.Content = hasExe ? "LOCATE EXE" : "LOCATE EXE (!)";
            string cacheRoot = GetEffectiveCacheDir(g);
            string shaderDir = Path.Combine(cacheRoot, "shaders");
            string psoBin = Path.Combine(cacheRoot, "pipelines", "host-pipelines.bin");
            int shaderDirs = Directory.Exists(shaderDir) ? Directory.GetDirectories(shaderDir).Length : 0;
            bool hasPso = File.Exists(psoBin) && new FileInfo(psoBin).Length > 0;
            bool hasSdk = HasStreamlineSdk();
            TxtHomeStatus.Text = hasExe
                ? string.Format("Ready · {0} · DLSS {1} · FG {2} ({3}) · Shaders {4} · {5}",
                    g.OutputRes, g.DlssMode, g.FrameGen, hasSdk ? "SDK Ready" : "No SDK", shaderDirs, hasPso ? "PSOs Compiled" : "Needs Pre-Compile")
                : "Target executable not set — click Locate Exe";
            RefreshSdkStatusUi();
        }

        private static string NvidiaSdkRoot()
        {
            return Path.Combine(ConfigDir, "nvidia-sdk");
        }

        private static string FindStreamlineDir()
        {
            string[] candidates = new[]
            {
                Path.Combine(NvidiaSdkRoot(), "Streamline", "bin", "x64"),
                Path.Combine(BinDir, "nvidia-sdk", "Streamline", "bin", "x64"),
                Path.Combine(AppBaseDir, "nvidia-sdk", "Streamline", "bin", "x64"),
                Path.GetFullPath(Path.Combine(AppBaseDir, "..", "..", "nvidia-sdk", "Streamline", "bin", "x64"))
            };
            foreach (var dir in candidates)
            {
                if (File.Exists(Path.Combine(dir, "sl.interposer.dll"))) return dir;
            }
            return null;
        }

        private static bool HasStreamlineSdk()
        {
            return FindStreamlineDir() != null;
        }

        private static bool HasDeclinedSdk()
        {
            return File.Exists(Path.Combine(NvidiaSdkRoot(), "declined"));
        }

        private static void MarkDeclinedSdk()
        {
            Directory.CreateDirectory(NvidiaSdkRoot());
            File.WriteAllText(Path.Combine(NvidiaSdkRoot(), "declined"), "asked once\r\n");
        }

        private static void RefreshSdkStatusUi()
        {
            string slDir = FindStreamlineDir();
            bool hasSdk = slDir != null;
            if (BtnDownloadSdkHome != null)
            {
                BtnDownloadSdkHome.Content = hasSdk ? "FG SDK: READY" : "DOWNLOAD FG SDK (~70 MB)";
            }
            if (BtnDownloadSdkSet != null)
            {
                BtnDownloadSdkSet.Content = hasSdk ? "RE-DOWNLOAD FRAME GEN SDK (~70 MB)" : "DOWNLOAD FRAME GEN SDK (~70 MB)";
            }
            if (TxtSdkStatusSet != null)
            {
                TxtSdkStatusSet.Text = hasSdk
                    ? "NVIDIA Streamline SDK: Installed (" + slDir + ")"
                    : "NVIDIA Streamline SDK: Missing (~70 MB download required for DLSS / Frame Gen)";
                TxtSdkStatusSet.Foreground = (Brush)new BrushConverter().ConvertFrom(hasSdk ? "#00E5A3" : "#F59E0B");
            }
        }

        private static bool DownloadSdkSync()
        {
            string exe = EnsureBundledBinary("victory.exe");
            if (string.IsNullOrEmpty(exe) || !File.Exists(exe))
            {
                throw new FileNotFoundException("Bundled victory.exe runtime is unavailable.");
            }
            var psi = new ProcessStartInfo(exe, "get-dlss")
            {
                UseShellExecute = false,
                CreateNoWindow = false,
                WorkingDirectory = BinDir
            };
            using (var p = Process.Start(psi))
            {
                p.WaitForExit();
                return p.ExitCode == 0 && HasStreamlineSdk();
            }
        }

        private static void RunDownloadSdkAsync()
        {
            if (SdkDownloadInFlight) return;
            SdkDownloadInFlight = true;
            if (BtnDownloadSdkHome != null) BtnDownloadSdkHome.IsEnabled = false;
            if (BtnDownloadSdkSet != null) BtnDownloadSdkSet.IsEnabled = false;
            if (TxtSdkStatusSet != null) TxtSdkStatusSet.Text = "Downloading NVIDIA Streamline SDK (~70 MB) in console window...";
            if (TxtHomeStatus != null) TxtHomeStatus.Text = "Downloading NVIDIA Frame Gen SDK (~70 MB)...";

            Task.Run(() =>
            {
                bool ok = false;
                string err = null;
                try { ok = DownloadSdkSync(); }
                catch (Exception ex) { err = ex.Message; }
                MainWin.Dispatcher.Invoke(() =>
                {
                    SdkDownloadInFlight = false;
                    if (BtnDownloadSdkHome != null) BtnDownloadSdkHome.IsEnabled = true;
                    if (BtnDownloadSdkSet != null) BtnDownloadSdkSet.IsEnabled = true;
                    RefreshSdkStatusUi();
                    ApplyActiveGameToHome();
                    if (!ok)
                    {
                        MessageBox.Show(
                            "Streamline SDK download did not complete" + (string.IsNullOrEmpty(err) ? "." : ": " + err),
                            "NVIDIA SDK Download", MessageBoxButton.OK, MessageBoxImage.Warning);
                    }
                });
            });
        }

        private static bool PickExe(TextBox target)
        {
            var dlg = new OpenFileDialog
            {
                Title = "Locate Target Executable",
                Filter = "Executable (*.exe)|*.exe|All Files (*.*)|*.*"
            };
            if (dlg.ShowDialog() == true)
            {
                target.Text = dlg.FileName;
                return true;
            }
            return false;
        }

        private static void PickImage(TextBox target, string title)
        {
            var dlg = new OpenFileDialog
            {
                Title = title,
                Filter = "Images (*.png;*.jpg;*.jpeg;*.webp;*.bmp)|*.png;*.jpg;*.jpeg;*.webp;*.bmp|All Files (*.*)|*.*"
            };
            if (dlg.ShowDialog() == true) target.Text = dlg.FileName;
        }

        private static void LocateGameExeForActive()
        {
            var g = ActiveGame();
            var dlg = new OpenFileDialog
            {
                Title = "Locate Target Executable (" + g.Name + ")",
                Filter = "Executable (*.exe)|*.exe|All Files (*.*)|*.*"
            };
            if (!string.IsNullOrEmpty(g.ExePath))
            {
                string dir = Path.GetDirectoryName(g.ExePath);
                if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir)) dlg.InitialDirectory = dir;
            }
            if (dlg.ShowDialog() == true)
            {
                string prevExe = g.ExePath;
                g.ExePath = dlg.FileName;
                if (IsDefaultPlaceholderName(g.Name, prevExe))
                {
                    g.Name = Path.GetFileName(g.ExePath);
                }
                SaveStore();
                RebuildRail();
                ApplyActiveGameToHome();
            }
        }

        private static readonly string[] PresetsConsole = new[] { "series-s", "series-x" };
        private static readonly string[] PresetsUnimpl = new[] { "trap", "zero" };
        private static readonly string[] PresetsOutputRes = new[] { "2560x1440", "1920x1080", "3840x2160", "1600x900", "1280x720" };
        private static readonly string[] PresetsDisplayMode = new[] { "auto", "1920x1080", "2560x1440", "3840x2160", "1280x720" };
        private static readonly string[] PresetsFps = new[] { "0", "30", "40", "60", "90", "120", "144" };
        private static readonly string[] PresetsDlss = new[] { "quality", "balanced", "performance", "ultra", "dlaa", "auto", "off" };
        private static readonly string[] PresetsSharpness = new[] { "0.0", "0.25", "0.35", "0.45", "0.50", "0.60", "0.80", "1.0" };
        private static readonly string[] PresetsFrameGen = new[] { "off", "auto", "2x", "3x", "4x", "6x" };
        private static readonly string[] PresetsAmbientLevel = new[] { "0.8", "0.6", "0.5", "1.0", "constant:0.3", "constant:0.6", "off" };
        private static readonly string[] PresetsAmbientAir = new[] { "1.5", "1.0", "0.5", "2.0", "0" };
        private static readonly string[] PresetsAmbientSpecular = new[] { "off" };
        private static readonly string[] PresetsAmbientShade = new[] { "1.0,0.6", "0.8,0.5", "1.2,0.8", "0.0,0.6" };
        private static readonly string[] PresetsPcMemGb = new[] { "32", "28", "24", "16", "0" };
        private static readonly string[] PresetsCardMinMb = new[] { "1", "2", "4", "8", "16" };
        private static readonly string[] PresetsCardMaxMb = new[] { "2048", "1536", "1024", "512", "3072", "4096" };
        private static readonly string[] PresetsCardWinMb = new[] { "0", "256", "512", "1024" };
        private static readonly string[] PresetsTexBudgetMb = new[] { "auto", "6144", "8192", "9216", "10240", "12288" };
        private static readonly string[] PresetsTexRoomPct = new[] { "50", "54", "58", "62", "68", "72", "75", "80", "86" };
        private static readonly string[] PresetsTexStageMb = new[] { "128", "256", "384", "512" };
        private static readonly string[] PresetsTexStageMs = new[] { "8", "12", "16", "24", "32", "64" };
        private static readonly string[] PresetsEarlyTexMs = new[] { "8", "12", "16", "24", "48" };
        private static readonly string[] PresetsGateS = new[] { "30", "60", "120", "240" };
        private static readonly string[] PresetsTexSweep = new[] { "2", "count", "0" };
        private static readonly string[] PresetsGpuUpload = new[] { "1", "auto", "0" };
        private static readonly string[] PresetsFillWorkers = new[] { "12", "8", "6", "16", "4" };
        private static readonly string[] PresetsThreadCounts = new[] { "auto", "4", "6", "8", "12", "16" };
        private static readonly string[] PresetsLateWaitLists = new[] { "128", "256", "512" };
        private static readonly string[] PresetsPipeWaitMs = new[] { "default", "32", "64", "120", "250", "500" };
        private static readonly string[] PresetsRelay = new[] { "2", "1", "0" };
        private static readonly string[] PresetsDstorageMb = new[] { "128", "256", "512" };
        private static readonly string[] PresetsLogFilter = new[] { "info", "warn", "error", "debug" };
        private static readonly string[] PresetsLeaveOut = new[] { "02384a60fda6f2d0,731a39171b568298", "02384a60fda6f2d0", "none" };
        private static readonly string[] PresetsSkipPipelines = new[] { "none", "02384a60fda6f2d0,731a39171b568298" };

        private static void InitCombo(ComboBox cb, string[] options)
        {
            cb.Items.Clear();
            foreach (var x in options) cb.Items.Add(x);
        }

        private static void SetComboValue(ComboBox cb, string val, string blankLabel = null)
        {
            string target = (val ?? "").Trim();
            if (string.IsNullOrEmpty(target) && !string.IsNullOrEmpty(blankLabel))
                target = blankLabel;
            for (int i = 0; i < cb.Items.Count; i++)
            {
                if (string.Equals(cb.Items[i].ToString(), target, StringComparison.OrdinalIgnoreCase))
                {
                    cb.SelectedIndex = i;
                    return;
                }
            }
            if (!string.IsNullOrEmpty(target))
            {
                cb.Items.Insert(0, target);
                cb.SelectedIndex = 0;
                return;
            }
            if (cb.Items.Count > 0) cb.SelectedIndex = 0;
        }

        private static string GetComboValue(ComboBox cb, string blankLabel = null, string fallback = "")
        {
            if (cb == null || cb.SelectedItem == null) return fallback;
            string v = (cb.SelectedItem.ToString() ?? "").Trim();
            if (!string.IsNullOrEmpty(blankLabel) && string.Equals(v, blankLabel, StringComparison.OrdinalIgnoreCase))
                return "";
            return string.IsNullOrEmpty(v) ? fallback : v;
        }

        private static void BindSettingsFromActive()
        {
            var g = ActiveGame();
            TxtSettingsGameBanner.Text = string.Format("Active Profile: {0} (id: {1}) — isolated settings, cache & log", g.Name, g.Id);
            BtnDeleteGame.Visibility = Store.Games.Count > 1 ? Visibility.Visible : Visibility.Collapsed;

            TxtSetName.Text = g.Name;
            TxtSetSubtitle.Text = g.Subtitle;
            TxtSetExe.Text = g.ExePath;
            TxtSetTitleArgs.Text = g.TitleArgs ?? "";
            TxtSetBg.Text = g.BackgroundPath;
            TxtSetLogo.Text = g.LogoPath;
            TxtSetCacheDir.Text = GetEffectiveCacheDir(g);
            TxtSetDataDir.Text = GetEffectiveDataDir(g);
            SetComboValue(CbWarmJobs, g.WarmJobs, "auto");
            SetComboValue(CbConsole, g.ConsoleProfile);
            SetComboValue(CbUnimpl, g.UnimplementedMode);
            ChkStrict.IsChecked = g.StrictImports;
            ChkClear.IsChecked = g.ClearPipelines;
            ChkWarm.IsChecked = g.Precompile;
            ChkWarmNoPipelines.IsChecked = g.WarmNoPipelines;

            SetComboValue(CbOutputRes, g.OutputRes);
            SetComboValue(CbDisplayMode, g.DisplayMode);
            SetComboValue(CbDlssSharpness, g.DlssSharpness);
            SetComboValue(CbFps, g.Fps);
            SetComboValue(CbDlss, g.DlssMode);
            SetComboValue(CbFrameGen, g.FrameGen);
            ChkDebugHud.IsChecked = g.DebugHud;
            ChkFullscreen.IsChecked = g.Fullscreen;
            ChkFullscreenOpt.IsChecked = g.FullscreenOpt;
            ChkMouseCapture.IsChecked = g.MouseCapture;
            ChkImeEnglish.IsChecked = g.ImeEnglish;
            ChkSkipBink.IsChecked = g.SkipBink;

            SetComboValue(CbAmbientLevel, g.AmbientLevel);
            SetComboValue(CbAmbientAir, g.AmbientAir);
            SetComboValue(CbAmbientSpecular, g.AmbientSpecular);
            SetComboValue(CbAmbientShade, g.AmbientShade);
            ChkSsrEnabled.IsChecked = g.SsrEnabled;
            ChkAmbientOnce.IsChecked = g.AmbientOnce;
            ChkAmbientSpecularAlpha.IsChecked = g.AmbientSpecularAlpha;
            ChkRays.IsChecked = g.EnableRays;
            ChkBvhQuarantine.IsChecked = g.BvhQuarantine;

            SetComboValue(CbPcMemGb, g.PcMemoryGb);
            SetComboValue(CbCardMinMb, g.CardBuffersMinMb);
            SetComboValue(CbCardMb, g.CardBuffersMb);
            SetComboValue(CbCardWinMb, g.CardWindowsMb);
            SetComboValue(CbTexBudgetMb, g.TextureBudgetMb, "auto");
            SetComboValue(CbTexRoomPct, g.TextureRoomPercent);
            SetComboValue(CbTexStageMb, g.TextureStageMb);
            SetComboValue(CbTexStageMs, g.TextureStageMs);
            SetComboValue(CbTexGateS, g.TextureGateS);
            SetComboValue(CbEarlyTexMs, g.EarlyTexturesMs);
            SetComboValue(CbTexSweep, g.TextureSweep);
            SetComboValue(CbGpuUpload, g.GpuUpload);
            ChkCardBuffers.IsChecked = g.CardBuffers;
            ChkTexNoWait.IsChecked = g.TextureNoWait;
            ChkInplace.IsChecked = g.InplaceMode;

            SetComboValue(CbFillWorkers, g.FillWorkers);
            SetComboValue(CbWorkers, g.Workers, "auto");
            SetComboValue(CbLateWaitLists, g.LateWaitLists);
            SetComboValue(CbPipeWaitMs, g.PipelineWaitMs, "default");
            SetComboValue(CbPipeGateS, g.PipelineGateS);
            SetComboValue(CbPipeWorkers, g.PipelineWorkers, "auto");
            SetComboValue(CbDstorageStagingMb, g.DstorageStagingMb);
            SetComboValue(CbRelay, g.RelayMode);
            ChkParallelPreludes.IsChecked = g.ParallelPreludes;
            ChkWideMerge.IsChecked = g.WideMerge;
            ChkWideRefresh.IsChecked = g.WideRefresh;
            ChkIndirectWindow.IsChecked = g.IndirectWindow;
            ChkBindCache.IsChecked = g.BindCache;
            ChkDeclareOnce.IsChecked = g.DeclareOnce;
            ChkCardRehashRuns.IsChecked = g.CardRehashRuns;
            ChkJoinCopies.IsChecked = g.JoinCopies;
            ChkAsyncSubmit.IsChecked = g.AsyncSubmit;
            ChkSyncGpu.IsChecked = g.SyncGpu;
            ChkSweepEnabled.IsChecked = g.SweepEnabled;
            ChkShaderOpt.IsChecked = g.ShaderOpt;
            ChkWaveWhy.IsChecked = g.WaveWhy;
            ChkThreadTicket.IsChecked = g.ThreadTicket;
            ChkRawViewClamp.IsChecked = g.RawViewClamp;
            ChkEarlyDepth.IsChecked = g.EarlyDepth;
            ChkWaterLight.IsChecked = g.WaterLight;

            SetComboValue(CbLogFilter, g.LogFilter);
            SetComboValue(CbLeaveOut, g.LeaveOut, "none");
            SetComboValue(CbSkipPipelines, g.SkipPipelines, "none");
            TxtCustomEnv.Text = g.CustomEnvVars ?? "";
            ChkMemProfile.IsChecked = g.MemProfile;
            ChkD3dDebug.IsChecked = g.D3d12Debug;
            ChkD3dGbv.IsChecked = g.D3d12Gbv;
            ChkD3dDred.IsChecked = g.D3d12Dred;
            ChkD3dWarp.IsChecked = g.D3d12Warp;
            ChkGpuTiming.IsChecked = g.GpuTiming;
        }

        private static string ValOr(TextBox tb, string fallback)
        {
            string v = (tb.Text ?? "").Trim();
            return string.IsNullOrEmpty(v) ? fallback : v;
        }

        private static void SaveSettingsToActive()
        {
            var g = ActiveGame();
            if (!string.IsNullOrWhiteSpace(TxtSetName.Text)) g.Name = TxtSetName.Text.Trim();
            if (!string.IsNullOrWhiteSpace(TxtSetSubtitle.Text)) g.Subtitle = TxtSetSubtitle.Text.Trim();
            g.ExePath = (TxtSetExe.Text ?? "").Trim();
            g.TitleArgs = (TxtSetTitleArgs.Text ?? "").Trim();
            g.BackgroundPath = (TxtSetBg.Text ?? "").Trim();
            g.LogoPath = (TxtSetLogo.Text ?? "").Trim();
            g.CacheDir = ValOr(TxtSetCacheDir, GetDefaultCacheDir(g));
            g.DataDir = ValOr(TxtSetDataDir, GetDefaultDataDir(g));
            g.WarmJobs = GetComboValue(CbWarmJobs, "auto", "");
            g.ConsoleProfile = GetComboValue(CbConsole, null, "series-s");
            g.UnimplementedMode = GetComboValue(CbUnimpl, null, "trap");
            g.StrictImports = ChkStrict.IsChecked == true;
            g.ClearPipelines = ChkClear.IsChecked == true;
            g.Precompile = ChkWarm.IsChecked == true;
            g.WarmNoPipelines = ChkWarmNoPipelines.IsChecked == true;

            g.OutputRes = GetComboValue(CbOutputRes, null, "2560x1440");
            g.DisplayMode = GetComboValue(CbDisplayMode, null, "auto");
            g.DlssSharpness = GetComboValue(CbDlssSharpness, null, "0.45");
            g.Fps = GetComboValue(CbFps, null, "0");
            g.DlssMode = GetComboValue(CbDlss, null, "quality");
            g.FrameGen = GetComboValue(CbFrameGen, null, "off");
            g.DebugHud = ChkDebugHud.IsChecked == true;
            g.Fullscreen = ChkFullscreen.IsChecked == true;
            g.FullscreenOpt = ChkFullscreenOpt.IsChecked == true;
            g.MouseCapture = ChkMouseCapture.IsChecked == true;
            g.ImeEnglish = ChkImeEnglish.IsChecked == true;
            g.SkipBink = ChkSkipBink.IsChecked == true;

            g.SsrEnabled = ChkSsrEnabled.IsChecked == true;
            g.AmbientOnce = ChkAmbientOnce.IsChecked == true;
            g.AmbientLevel = GetComboValue(CbAmbientLevel, null, "0.8");
            g.AmbientAir = GetComboValue(CbAmbientAir, null, "1.5");
            g.AmbientSpecular = GetComboValue(CbAmbientSpecular, null, "off");
            g.AmbientShade = GetComboValue(CbAmbientShade, null, "1.0,0.6");
            g.AmbientSpecularAlpha = ChkAmbientSpecularAlpha.IsChecked == true;
            g.EnableRays = ChkRays.IsChecked == true;
            g.BvhQuarantine = ChkBvhQuarantine.IsChecked == true;

            g.PcMemoryGb = GetComboValue(CbPcMemGb, null, "32");
            g.CardBuffersMinMb = GetComboValue(CbCardMinMb, null, "1");
            g.CardBuffersMb = GetComboValue(CbCardMb, null, "1024");
            g.CardWindowsMb = GetComboValue(CbCardWinMb, null, "1024");
            g.TextureBudgetMb = GetComboValue(CbTexBudgetMb, "auto", "");
            g.TextureRoomPercent = GetComboValue(CbTexRoomPct, null, "72");
            g.TextureStageMb = GetComboValue(CbTexStageMb, null, "256");
            g.TextureStageMs = GetComboValue(CbTexStageMs, null, "16");
            g.TextureGateS = GetComboValue(CbTexGateS, null, "120");
            g.EarlyTexturesMs = GetComboValue(CbEarlyTexMs, null, "12");
            g.TextureSweep = GetComboValue(CbTexSweep, null, "2");
            g.GpuUpload = GetComboValue(CbGpuUpload, null, "1");
            g.CardBuffers = ChkCardBuffers.IsChecked == true;
            g.TextureNoWait = ChkTexNoWait.IsChecked == true;
            g.InplaceMode = ChkInplace.IsChecked == true;

            g.FillWorkers = GetComboValue(CbFillWorkers, null, "12");
            g.Workers = GetComboValue(CbWorkers, "auto", "");
            g.LateWaitLists = GetComboValue(CbLateWaitLists, null, "256");
            g.PipelineWaitMs = GetComboValue(CbPipeWaitMs, "default", "");
            g.PipelineGateS = GetComboValue(CbPipeGateS, null, "30");
            g.PipelineWorkers = GetComboValue(CbPipeWorkers, "auto", "");
            g.DstorageStagingMb = GetComboValue(CbDstorageStagingMb, null, "256");
            g.RelayMode = GetComboValue(CbRelay, null, "2");
            g.ParallelPreludes = ChkParallelPreludes.IsChecked == true;
            g.WideMerge = ChkWideMerge.IsChecked == true;
            g.WideRefresh = ChkWideRefresh.IsChecked == true;
            g.IndirectWindow = ChkIndirectWindow.IsChecked == true;
            g.BindCache = ChkBindCache.IsChecked == true;
            g.DeclareOnce = ChkDeclareOnce.IsChecked == true;
            g.CardRehashRuns = ChkCardRehashRuns.IsChecked == true;
            g.JoinCopies = ChkJoinCopies.IsChecked == true;
            g.AsyncSubmit = ChkAsyncSubmit.IsChecked == true;
            g.SyncGpu = ChkSyncGpu.IsChecked == true;
            g.SweepEnabled = ChkSweepEnabled.IsChecked == true;
            g.ShaderOpt = ChkShaderOpt.IsChecked == true;
            g.WaveWhy = ChkWaveWhy.IsChecked == true;
            g.ThreadTicket = ChkThreadTicket.IsChecked == true;
            g.RawViewClamp = ChkRawViewClamp.IsChecked == true;
            g.EarlyDepth = ChkEarlyDepth.IsChecked == true;
            g.WaterLight = ChkWaterLight.IsChecked == true;

            g.LogFilter = GetComboValue(CbLogFilter, null, "info");
            g.LeaveOut = GetComboValue(CbLeaveOut, "none", "");
            g.SkipPipelines = GetComboValue(CbSkipPipelines, "none", "");
            g.CustomEnvVars = TxtCustomEnv.Text ?? "";
            g.MemProfile = ChkMemProfile.IsChecked == true;
            g.D3d12Debug = ChkD3dDebug.IsChecked == true;
            g.D3d12Gbv = ChkD3dGbv.IsChecked == true;
            g.D3d12Dred = ChkD3dDred.IsChecked == true;
            g.D3d12Warp = ChkD3dWarp.IsChecked == true;
            g.GpuTiming = ChkGpuTiming.IsChecked == true;

            NormalizeGame(g);
            SaveStore();
        }

        private static void RefreshLogPreview()
        {
            var g = ActiveGame();
            string logPath = GetGameLogPath(g);
            TxtLogSubtitle.Text = string.Format("{0} -> {1}", g.Name, logPath);
            try
            {
                if (!File.Exists(logPath))
                {
                    TxtLogBox.Text = "No runtime log found yet for this game at:\n" + logPath;
                    return;
                }
                using (var fs = new FileStream(logPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (var sr = new StreamReader(fs, Encoding.UTF8))
                {
                    var all = sr.ReadToEnd().Split(new[] { "\r\n", "\n" }, StringSplitOptions.None);
                    int skip = Math.Max(0, all.Length - 110);
                    TxtLogBox.Text = string.Join(Environment.NewLine, all.Skip(skip));
                }
            }
            catch (Exception ex)
            {
                TxtLogBox.Text = "Unable to read log: " + ex.Message;
            }
        }

        private static string ResolveDisplayMode(GameEntry cfg)
        {
            if (!string.IsNullOrWhiteSpace(cfg.DisplayMode) &&
                !string.Equals(cfg.DisplayMode.Trim(), "auto", StringComparison.OrdinalIgnoreCase))
            {
                return cfg.DisplayMode.Trim();
            }
            if (string.Equals(cfg.ConsoleProfile, "series-s", StringComparison.OrdinalIgnoreCase) &&
                !string.IsNullOrWhiteSpace(cfg.OutputRes))
            {
                return cfg.OutputRes.Trim();
            }
            return "";
        }

        private static void StartLaunch(bool warmOnly)
        {
            if (IsLaunching) return;
            var g = ActiveGame();
            if (string.IsNullOrEmpty(g.ExePath) || !File.Exists(g.ExePath))
            {
                LocateGameExeForActive();
                g = ActiveGame();
                if (string.IsNullOrEmpty(g.ExePath) || !File.Exists(g.ExePath)) return;
            }

            if (!warmOnly)
            {
                bool wantsSl = !string.Equals(g.DlssMode, "off", StringComparison.OrdinalIgnoreCase) ||
                               !string.Equals(g.FrameGen, "off", StringComparison.OrdinalIgnoreCase);
                if (wantsSl && !HasStreamlineSdk() && !HasDeclinedSdk())
                {
                    var ask = MessageBox.Show(
                        "NVIDIA Streamline SDK (DLSS & Frame Generation, ~70 MB) is not downloaded yet.\n\n" +
                        "Download it from NVIDIA GitHub now into %LOCALAPPDATA%\\victory\\nvidia-sdk?\n" +
                        "(Choose No to launch without Streamline Frame Gen; you can download it later from Settings.)",
                        "Download Frame Gen SDK", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
                    if (ask == MessageBoxResult.Cancel) return;
                    if (ask == MessageBoxResult.No)
                    {
                        MarkDeclinedSdk();
                    }
                    else
                    {
                        try
                        {
                            if (!DownloadSdkSync())
                            {
                                MessageBox.Show("SDK download did not complete; continuing with built-in upscaling.",
                                    "Project Beaches", MessageBoxButton.OK, MessageBoxImage.Warning);
                            }
                        }
                        catch (Exception ex)
                        {
                            MessageBox.Show("SDK download failed: " + ex.Message, "Project Beaches", MessageBoxButton.OK, MessageBoxImage.Warning);
                        }
                        RefreshSdkStatusUi();
                    }
                }
            }

            IsLaunching = true;
            RestartRequested = false;
            BtnPlay.IsEnabled = false;
            BtnWarmHome.IsEnabled = false;
            BtnPlay.Content = warmOnly ? "PRE-COMPILING..." : "LAUNCHING...";
            TxtHomeStatus.Text = warmOnly ? "Scanning shaders & PSOs..." : "Preparing runtime...";

            var cfg = g;
            Task.Run(() =>
            {
                try
                {
                    string exe = EnsureBundledBinary("victory.exe");
                    if (string.IsNullOrEmpty(exe) || !File.Exists(exe))
                    {
                        throw new FileNotFoundException("Bundled victory.exe runtime is unavailable.");
                    }

                    string cacheRoot = GetEffectiveCacheDir(cfg);
                    string dataRoot = GetEffectiveDataDir(cfg);
                    string pipelineDir = Path.Combine(cacheRoot, "pipelines");
                    string shaderDir = Path.Combine(cacheRoot, "shaders");
                    string stampFile = Path.Combine(shaderDir, ".exe-stamp");
                    string logPath = GetGameLogPath(cfg);
                    string safeProfileId = Regex.Replace(cfg.Id ?? "profile", @"[^A-Za-z0-9._-]", "_");
                    string precompileLogPath = Path.Combine(ConfigDir, "logs", safeProfileId + "-precompile.log");
                    Directory.CreateDirectory(cacheRoot);
                    Directory.CreateDirectory(dataRoot);
                    Directory.CreateDirectory(Path.Combine(ConfigDir, "logs"));

                    if (cfg.ClearPipelines)
                    {
                        foreach (var f in new[] { "host-pipelines.bin", "host-pipelines.next", "early-pipelines.txt" })
                        {
                            string fp = Path.Combine(pipelineDir, f);
                            if (File.Exists(fp)) File.Delete(fp);
                        }
                        if (File.Exists(stampFile)) File.Delete(stampFile);
                    }

                    string exeHash;
                    using (var sha = SHA256.Create())
                    using (var fs = File.OpenRead(exe))
                    {
                        exeHash = BitConverter.ToString(sha.ComputeHash(fs)).Replace("-", "");
                    }
                    string expectedStamp = string.Format("{0}|rays={1}|console={2}|opt={3}|ed={4}|ticket={5}|wl={6}|leave={7}",
                        exeHash, cfg.EnableRays ? 1 : 0, cfg.ConsoleProfile, cfg.ShaderOpt ? 1 : 0,
                        cfg.EarlyDepth ? 1 : 0, cfg.ThreadTicket ? 1 : 0, cfg.WaterLight ? 1 : 0,
                        (cfg.LeaveOut ?? "").Trim());
                    string currentStamp = File.Exists(stampFile) ? File.ReadAllText(stampFile).Trim() : "";
                    int shaderDirs = Directory.Exists(shaderDir) ? Directory.GetDirectories(shaderDir).Length : 0;
                    bool hasWarm = currentStamp == expectedStamp && shaderDirs >= 200;

                    if (warmOnly || cfg.Precompile)
                    {
                        MainWin.Dispatcher.Invoke(() =>
                        {
                            PrgPrecompile.Visibility = Visibility.Visible;
                            PrgPrecompile.IsIndeterminate = true;
                            TxtHomeStatus.Text = "Opening compiler console & pre-compiling shaders (" + cfg.Name + ")...";
                        });
                        string targetDir = Path.GetDirectoryName(cfg.ExePath) ?? cfg.ExePath;
                        string warmArgs;
                        if (cfg.WarmNoPipelines)
                        {
                            warmArgs = "shaders \"" + targetDir + "\"";
                            if (!string.IsNullOrWhiteSpace(cfg.WarmJobs)) warmArgs += " --jobs " + cfg.WarmJobs.Trim();
                        }
                        else
                        {
                            warmArgs = "preload \"" + targetDir + "\"";
                        }

                        var wpsi = new ProcessStartInfo(exe, warmArgs)
                        {
                            UseShellExecute = false,
                            CreateNoWindow = false,
                            RedirectStandardOutput = false,
                            RedirectStandardError = false,
                            WorkingDirectory = BinDir
                        };
                        wpsi.EnvironmentVariables["VICTORY_CACHE_DIR"] = cacheRoot;
                        wpsi.EnvironmentVariables["VICTORY_DATA_DIR"] = dataRoot;
                        wpsi.EnvironmentVariables["VICTORY_WAVE_WHY"] = cfg.WaveWhy ? "1" : "0";
                        wpsi.EnvironmentVariables["VICTORY_RT_RESOLVE"] = cfg.EnableRays ? "1" : "0";
                        wpsi.EnvironmentVariables["VICTORY_ACTIVATE_RAYS"] = cfg.EnableRays ? "1" : "0";
                        wpsi.EnvironmentVariables["VICTORY_SHADER_OPT"] = cfg.ShaderOpt ? "1" : "0";
                        wpsi.EnvironmentVariables["VICTORY_EARLY_DEPTH"] = cfg.EarlyDepth ? "1" : "0";
                        wpsi.EnvironmentVariables["VICTORY_THREAD_TICKET"] = cfg.ThreadTicket ? "1" : "0";
                        wpsi.EnvironmentVariables["VICTORY_WATER_LIGHT"] = cfg.WaterLight ? "1" : "0";
                        wpsi.EnvironmentVariables["VICTORY_HELPER_OWN"] = "1";
                        if (!string.IsNullOrWhiteSpace(cfg.LeaveOut))
                            wpsi.EnvironmentVariables["VICTORY_LEAVE_OUT"] = cfg.LeaveOut.Trim();
                        var sw = Stopwatch.StartNew();
                        using (var wp = Process.Start(wpsi))
                        {
                            while (!wp.WaitForExit(250))
                            {
                                string elapsedStr = string.Format("{0:0}s", sw.Elapsed.TotalSeconds);
                                MainWin.Dispatcher.BeginInvoke(new Action(() =>
                                {
                                    TxtHomeStatus.Text = "Pre-compiling shaders & pipelines in console window... (" + elapsedStr + ")";
                                }));
                            }
                            if (wp.ExitCode == 0)
                            {
                                Directory.CreateDirectory(shaderDir);
                                File.WriteAllText(stampFile, expectedStamp);
                            }
                            else
                            {
                                throw new Exception("Pre-compilation exited with code " + wp.ExitCode + ".");
                            }
                        }
                        MainWin.Dispatcher.Invoke(() => PrgPrecompile.Visibility = Visibility.Collapsed);
                    }

                    if (warmOnly)
                    {
                        MainWin.Dispatcher.Invoke(() => ApplyActiveGameToHome());
                        return;
                    }

                    string outTrim = (cfg.OutputRes ?? "2560x1440").Trim();
                    bool is4k = string.Equals(outTrim, "3840x2160", StringComparison.OrdinalIgnoreCase);
                    bool is1440 = string.Equals(outTrim, "2560x1440", StringComparison.OrdinalIgnoreCase);
                    bool is1080to1440 = string.Equals(outTrim, "1080to1440", StringComparison.OrdinalIgnoreCase);
                    string slMode = (cfg.DlssMode ?? "quality").Trim().ToLowerInvariant();
                    string slMapped = slMode == "ultra" ? "ultraperformance" : slMode;
                    bool dlssOn = slMode != "off";
                    // Only force 1080p render->1440p when OutputRes is explicitly "1080to1440";
                    // when OutputRes is "2560x1440", DLSS handles internal upscaling natively.
                    bool upscale1080to1440 = is1080to1440;
                    string effectiveConsole = (upscale1080to1440 || is1080to1440 || is1440)
                        ? "series-x"
                        : (string.IsNullOrWhiteSpace(cfg.ConsoleProfile) ? "series-x" : cfg.ConsoleProfile.Trim());
                    bool isSeriesS = string.Equals(effectiveConsole, "series-s", StringComparison.OrdinalIgnoreCase);

                    string displayMode = ResolveDisplayMode(cfg);
                    string cliArgs = string.Format("run --console {0} --unimplemented {1}{2} --execute \"{3}\"",
                        effectiveConsole,
                        cfg.UnimplementedMode,
                        cfg.StrictImports ? " --strict" : "",
                        cfg.ExePath);
                    if (!string.IsNullOrWhiteSpace(cfg.TitleArgs))
                    {
                        cliArgs += " -- " + cfg.TitleArgs.Trim();
                    }

                    var psi = new ProcessStartInfo(exe, cliArgs)
                    {
                        UseShellExecute = false,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        CreateNoWindow = true,
                        WorkingDirectory = BinDir
                    };

                    var env = psi.EnvironmentVariables;
                    env["VICTORY_CACHE_DIR"] = cacheRoot;
                    env["VICTORY_SSR"] = cfg.SsrEnabled ? "1" : "0";
                    env["VICTORY_WAIT_RESIDENT"] = "0"; 
                    env["VICTORY_BURY_LAG"] = "8"; 
                    env["VICTORY_DSTORAGE_STAGING_MB"] = cfg.DstorageStagingMb;
                    env["VICTORY_DATA_DIR"] = dataRoot;
                    string exeStem = Path.GetFileNameWithoutExtension(cfg.ExePath);
                    if (!string.IsNullOrWhiteSpace(exeStem))
                        env["VICTORY_WINDOW_TITLE"] = exeStem;

                    // Display / DLSS / FrameGen
                    env["VICTORY_FPS"] = cfg.Fps;
                    double parsedFps;
                    if (cfg.Fps.Trim() == "0" || string.Equals(cfg.Fps.Trim(), "uncapped", StringComparison.OrdinalIgnoreCase))
                    {
                        env["VICTORY_FRAME_INTERVAL_MS"] = "0";
                    }
                    else if (double.TryParse(cfg.Fps.Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out parsedFps) && parsedFps > 0)
                    {
                        env["VICTORY_FRAME_INTERVAL_MS"] = (1000.0 / parsedFps).ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
                    }
                    env["VICTORY_FULLSCREEN"] = cfg.Fullscreen ? "1" : "0";
                    env["VICTORY_FULLSCREEN_OPT"] = cfg.FullscreenOpt ? "1" : "0";
                    if (!cfg.FullscreenOpt)
                        env["__COMPAT_LAYER"] = "DISABLEDXMAXIMIZEDWINDOWEDMODE";
                    env["VICTORY_MOUSE_CAPTURE"] = cfg.MouseCapture ? "1" : "0";
                    env["VICTORY_IME_ENGLISH"] = cfg.ImeEnglish ? "1" : "0";
                    env["VICTORY_SKIP_BINK"] = cfg.SkipBink ? "1" : "0";
                    string effectiveDlss = (isSeriesS && dlssOn && slMapped == "auto") ? "quality" : slMapped;
                    string fgStr = (cfg.FrameGen ?? "off").Trim().ToLowerInvariant();
                    bool fgOn = fgStr != "off";
                    string fgTimes = "0";
                    if (fgStr == "2x" || fgStr == "auto") fgTimes = "2";
                    else if (fgStr == "3x") fgTimes = "3";
                    else if (fgStr == "4x") fgTimes = "4";
                    else if (fgStr == "6x") fgTimes = "6";

                    string slDir = FindStreamlineDir();
                    if (!string.IsNullOrEmpty(slDir))
                        env["VICTORY_STREAMLINE_DIR"] = slDir;

                    env["VICTORY_MENU_CONSOLE"] = effectiveConsole;
                    env["VICTORY_DLSS"] = dlssOn ? "1" : "0";
                    if (dlssOn && effectiveDlss != "auto")
                        env["VICTORY_DLSS_MODE"] = effectiveDlss;
                    if (isSeriesS && dlssOn)
                    {
                        string sRes = "720";
                        if (effectiveDlss == "dlaa") sRes = "1080";
                        else if (effectiveDlss == "balanced") sRes = "626";
                        else if (effectiveDlss == "performance" || effectiveDlss == "ultraperformance") sRes = "540";
                        env["VICTORY_MENU_S_RES"] = sRes;
                    }
                    env["VICTORY_DLSS_PRESET"] = "k";
                    env["VICTORY_DLSS_SHARPNESS"] = cfg.DlssSharpness;
                    env["VICTORY_FRAMEGEN"] = fgOn ? "1" : "0";
                    env["VICTORY_FRAMEGEN_X"] = fgTimes;
                    if (dlssOn && !fgOn)
                        env["VICTORY_STREAMLINE_PRESENT"] = "1";
                    if (fgOn)
                    {
                        env["VICTORY_FSR_FRAMEGEN"] = "1";
                        env["VICTORY_DLSS_FRAMEGEN"] = fgStr;
                    }
                    env["VICTORY_OUTPUT_RES"] = cfg.OutputRes;
                    if (!string.IsNullOrEmpty(displayMode))
                        env["VICTORY_DISPLAY_MODE"] = displayMode;
                    env["VICTORY_NATIVE_1440P"] = (!isSeriesS && (upscale1080to1440 || is1080to1440 || is1440)) ? "1" : "0";
                    env["VICTORY_RENDER_1080P"] = (!isSeriesS && (upscale1080to1440 || is1080to1440)) ? "1" : "0";
                    env["VICTORY_DEBUG_HUD"] = cfg.DebugHud ? "1" : "0";
                    env["VICTORY_PANEL"] = cfg.DebugHud ? "1" : "0";
                    env["VICTORY_FPS_LINE"] = "1";
                    env["VICTORY_F1_OVERLAY"] = "1";

                    // Thin-list worker recording + submission joining cuts submissions/frame from 56 -> 21
                    env["VICTORY_THIN"] = "1";
                    env["VICTORY_JOIN_PARTS"] = "8";
                    // Allow 2 frames in flight in the async submit queue so the title
                    // thread doesn't stall ~20 ms at Present waiting for the prior frame.
                    env["VICTORY_SUBMIT_FRAMES"] = "2";
                    env["VICTORY_RELAY"] = string.IsNullOrWhiteSpace(cfg.RelayMode) ? "2" : cfg.RelayMode;
                    env["VICTORY_RELAY_COPY"] = "1";
                    env["VICTORY_WIDE_BACK"] = "1";
                    // ── Perf pack: cut "lists' steps" from 20–30 ms to <8 ms ──
                    // Raise nothing_new pre-filter threshold: eliminates ~7000
                    // unchanged heap-view copies before any thread wakes.
                    env["VICTORY_NOTHING_FEW"] = "65536";
                    // Force wide refresh even on <4-CPU counts; already on when ≥4.
                    env["VICTORY_WIDE_REFRESH"] = cfg.WideRefresh ? "1" : "0";
                    // Front-load refreshes before writes: overlaps CPU refresh with
                    // the previous frame's GPU work, hiding most of its latency.
                    env["VICTORY_REFRESH_FRONT"] = "1";
                    // Allow more flights in-air before settling to eliminate the
                    // "waiting for flights" / 512-list settle spikes (~42 ms/frame).
                    env["VICTORY_LATE_WAIT_LISTS"] = "1024";
                    // ── VRAM headroom ──
                    if (!fgOn)
                        env["VICTORY_TEXTURE_ROOM_PERCENT"] = string.IsNullOrWhiteSpace(cfg.TextureRoomPercent) ? "80" : cfg.TextureRoomPercent;
                    env["VICTORY_CARD_REHASH_RUNS"] = "1";
                    env["VICTORY_JOIN_COPIES"] = "1";
                    env["VICTORY_CARD_STEPS"] = "2";
                    env["VICTORY_PLACED_ORDER"] = "1";
                    env["VICTORY_PLACED_READS"] = "1";
                    env["VICTORY_CARD_AWAKE"] = "1";
                    env["VICTORY_CARD_BUFFERS_MIN_KB"] = "64";
                    env["VICTORY_INDIRECT_WINDOW"] = "1";
                    env["VICTORY_INDIRECT_BATCH"] = "2";
                    env["VICTORY_UPLOAD_AHEAD"] = "1";
                    env["VICTORY_SHOW_AFTER"] = "1";
                    env["VICTORY_MAP_THREADS"] = "1";
                    env["VICTORY_TEXSPK_PASS_MS"] = "8";
                    env["VICTORY_PASSES_HOT"] = "1";
                    env["VICTORY_HELPER_PRIORITY"] = "1";
                    env["VICTORY_WC_NO_BACK"] = "1";
                    env["VICTORY_WC_NO_BACK_MIN_KB"] = "1024";
                    env["VICTORY_SOFT_VIEWS"] = "copies";
                    env["VICTORY_TEXTURE_POOL"] = "1";
                    env["VICTORY_RIPE_BLOCKS"] = "0";
                    env["VICTORY_TEXTURE_NO_WAIT"] = "1";
                    env["VICTORY_TEXTURE_CATCHUP"] = "0";
                    env["VICTORY_TEXTURE_STAGE_MS"] = string.IsNullOrWhiteSpace(cfg.TextureStageMs) ? "16" : cfg.TextureStageMs.Trim();
                    env["VICTORY_LEVELS_ON_DEMAND"] = "0";
                    env["VICTORY_PRELUDE_UPLOADS"] = "1";
                    env["VICTORY_SHOW_NEW_LATER"] = "1";
                    env["VICTORY_POOL_SMALL"] = "0";
                    env["VICTORY_TABLED_REREAD"] = "1";
                    env["VICTORY_QUEUE_HOST_TEXTURES"] = "0";
                    env["VICTORY_HEAP_SYNC_FIRST"] = "1";
                    env["VICTORY_SYNC_IN_PLACE"] = "1";
                    env["VICTORY_SPANS_QUICK"] = "1";
                    env["VICTORY_SYNC_FINE"] = "1";
                    env["VICTORY_HEAP_SYNC_AT_SUBMIT"] = "1";
                    env["VICTORY_PIPELINE_BOOK"] = "1";
                    env["VICTORY_SLOT_EVICT"] = "1";
                    env["VICTORY_ALLOCATOR_TRIM"] = "1";
                    env["VICTORY_BUDGET_PACK"] = "1";
                    env["VICTORY_UNIFIED_MEMORY"] = "1";

                    // Ambient, SSR & Ray Tracing
                    env["VICTORY_SSR"] = cfg.SsrEnabled ? "1" : "0";
                    env["VICTORY_AMBIENT_ONCE"] = cfg.AmbientOnce ? "1" : "0";
                    env["VICTORY_AMBIENT"] = cfg.AmbientLevel;
                    env["VICTORY_AMBIENT_AIR"] = cfg.AmbientAir;
                    env["VICTORY_AMBIENT_SPECULAR"] = cfg.AmbientSpecular;
                    env["VICTORY_AMBIENT_SPECULAR_ALPHA"] = cfg.AmbientSpecularAlpha ? "1" : "0";
                    env["VICTORY_AMBIENT_SHADE"] = cfg.AmbientShade;
                    env["VICTORY_HELPER_OWN"] = "1";
                    env["VICTORY_BVH_BUILDER"] = cfg.EnableRays ? "1" : "0";
                    env["VICTORY_ACTIVATE_RAYS"] = cfg.EnableRays ? "1" : "0";
                    env["VICTORY_RT_RESOLVE"] = cfg.EnableRays ? "1" : "0";
                    env["VICTORY_BVH_QUARANTINE"] = cfg.BvhQuarantine ? "1" : "0";

                    // Respect user overrides only when explicitly changed from old defaults
                    env["VICTORY_CARD_BUFFERS"] = cfg.CardBuffers ? "1" : "0";
                    if (cfg.CardBuffers && !string.IsNullOrWhiteSpace(cfg.CardBuffersMb))
                        env["VICTORY_CARD_BUFFERS_MB"] = cfg.CardBuffersMb.Trim();
                    if (!string.IsNullOrWhiteSpace(cfg.TextureBudgetMb))
                        env["VICTORY_TEXTURE_BUDGET_MB"] = cfg.TextureBudgetMb.Trim();
                    if (fgOn)
                        env["VICTORY_TEXTURE_ROOM_PERCENT"] = "80";
                    if (!cfg.SweepEnabled) env["VICTORY_SWEEP"] = "0";
                    if (!string.IsNullOrWhiteSpace(cfg.PipelineWorkers))
                        env["VICTORY_PIPELINE_WORKERS"] = cfg.PipelineWorkers.Trim();
                    env["VICTORY_EARLY_DEPTH"] = cfg.EarlyDepth ? "1" : "0";
                    env["VICTORY_WATER_LIGHT"] = cfg.WaterLight ? "1" : "0";
                    if (!cfg.AsyncSubmit) env["VICTORY_ASYNC_SUBMIT"] = "0";
                    if (cfg.SyncGpu) env["VICTORY_SYNC_GPU"] = "1";
                    if (cfg.InplaceMode) env["VICTORY_INPLACE"] = "1";
                    if (!cfg.RawViewClamp) env["VICTORY_RAW_VIEW_CLAMP"] = "0";
                    if (!cfg.ThreadTicket) env["VICTORY_THREAD_TICKET"] = "0";
                    if (!cfg.ShaderOpt) env["VICTORY_SHADER_OPT"] = "0";
                    if (cfg.WaveWhy) env["VICTORY_WAVE_WHY"] = "1";

                    // Diagnostics
                    if (!string.IsNullOrWhiteSpace(cfg.LogFilter))
                        env["VICTORY_LOG"] = cfg.LogFilter.Trim();
                    env["VICTORY_MEM_PROFILE"] = cfg.MemProfile ? "1" : "0";
                    if (cfg.MemProfile)
                        env["VICTORY_MEM_PROFILE_CSV"] = GetGameMemCsvPath(cfg);
                    if (cfg.D3d12Debug) env["VICTORY_D3D12_DEBUG"] = "1";
                    if (cfg.D3d12Gbv) env["VICTORY_D3D12_GBV"] = "1";
                    if (cfg.D3d12Dred) env["VICTORY_D3D12_DRED"] = "1";
                    if (cfg.D3d12Warp) env["VICTORY_D3D12_WARP"] = "1";
                    if (cfg.GpuTiming) env["VICTORY_GPU_TIMING"] = "1";
                    if (!string.IsNullOrWhiteSpace(cfg.LeaveOut))
                        env["VICTORY_LEAVE_OUT"] = cfg.LeaveOut.Trim();
                    if (!string.IsNullOrWhiteSpace(cfg.SkipPipelines))
                        env["VICTORY_SKIP_PIPELINES"] = cfg.SkipPipelines.Trim();

                    // Custom user overrides applied last
                    if (!string.IsNullOrWhiteSpace(cfg.CustomEnvVars))
                    {
                        foreach (var rawLine in cfg.CustomEnvVars.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries))
                        {
                            string trimmed = rawLine.Trim();
                            if (trimmed.StartsWith("#")) continue;
                            int eq = trimmed.IndexOf('=');
                            if (eq > 0)
                            {
                                string k = trimmed.Substring(0, eq).Trim();
                                string v = trimmed.Substring(eq + 1).Trim();
                                if (!string.IsNullOrEmpty(k)) env[k] = v;
                            }
                        }
                    }

                    MainWin.Dispatcher.Invoke(() =>
                    {
                        BtnPlay.Content = "RUNNING (F1: OVERLAY)";
                        TxtHomeStatus.Text = string.Format("Running {0} ({1} -> {2}) · Press F1 in-game for overlay", cfg.Name, string.IsNullOrEmpty(displayMode) ? "auto" : displayMode, cfg.OutputRes);
                    });

                    using (var proc = Process.Start(psi))
                    using (var f1Event = new EventWaitHandle(false, EventResetMode.AutoReset, "Local\\ProjectBeaches_F1Menu_" + proc.Id))
                    using (var menuOpenEvent = new EventWaitHandle(false, EventResetMode.ManualReset, "Local\\ProjectBeaches_MenuOpen_" + proc.Id))
                    using (var logWriter = new StreamWriter(logPath, false, Encoding.UTF8))
                    {
                        ActiveRunningProc = proc;
                        ActiveMenuOpenEvent = menuOpenEvent;
                        object writeLock = new object();
                        proc.OutputDataReceived += (s, ev) => { if (ev.Data != null) lock (writeLock) logWriter.WriteLine(ev.Data); };
                        proc.ErrorDataReceived += (s, ev) => { if (ev.Data != null) lock (writeLock) logWriter.WriteLine(ev.Data); };
                        proc.BeginOutputReadLine();
                        proc.BeginErrorReadLine();

                        var stopWatcher = new ManualResetEventSlim(false);
                        var watcher = Task.Run(() =>
                        {
                            WaitHandle[] handles = new WaitHandle[] { f1Event, stopWatcher.WaitHandle };
                            while (!proc.HasExited)
                            {
                                int signaled = WaitHandle.WaitAny(handles, 250);
                                if (signaled == 1) break;
                                if (signaled == 0)
                                {
                                    try { MainWin.Dispatcher.Invoke(() => ToggleInGameOverlay(proc, menuOpenEvent)); }
                                    catch { }
                                }
                            }
                        });

                        proc.WaitForExit();
                        stopWatcher.Set();
                        try { watcher.Wait(1000); } catch { }
                        menuOpenEvent.Reset();
                        ActiveMenuOpenEvent = null;
                        ActiveRunningProc = null;
                        MainWin.Dispatcher.Invoke(() => CloseInGameOverlay());
                    }

                    MainWin.Dispatcher.Invoke(() => RefreshLogPreview());
                }
                catch (Exception ex)
                {
                    MainWin.Dispatcher.Invoke(() => MessageBox.Show("Launch failed: " + ex.Message, "Project Beaches", MessageBoxButton.OK, MessageBoxImage.Error));
                }
                finally
                {
                    MainWin.Dispatcher.Invoke(() =>
                    {
                        bool restart = RestartRequested;
                        RestartRequested = false;
                        IsLaunching = false;
                        BtnPlay.IsEnabled = true;
                        BtnWarmHome.IsEnabled = true;
                        BtnPlay.Content = "PLAY";
                        PrgPrecompile.Visibility = Visibility.Collapsed;
                        ApplyActiveGameToHome();
                        if (restart)
                        {
                            StartLaunch(false);
                        }
                    });
                }
            });
        }

        private static void CloseInGameOverlay()
        {
            if (ActiveMenuOpenEvent != null)
            {
                try { ActiveMenuOpenEvent.Reset(); } catch { }
            }
            if (OverlayWin != null)
            {
                try { OverlayWin.Close(); } catch { }
                OverlayWin = null;
            }
            if (ActiveRunningProc != null && !ActiveRunningProc.HasExited)
            {
                try
                {
                    IntPtr h = ActiveRunningProc.MainWindowHandle;
                    if (h != IntPtr.Zero) SetForegroundWindow(h);
                }
                catch { }
            }
        }

        private static void ToggleInGameOverlay(Process proc, EventWaitHandle menuOpenEvent)
        {
            if (OverlayWin != null)
            {
                CloseInGameOverlay();
                return;
            }

            menuOpenEvent.Set();
            var g = ActiveGame();
            double left = 120, top = 80;
            try
            {
                IntPtr h = proc.MainWindowHandle;
                WINRECT r;
                if (h != IntPtr.Zero && GetWindowRect(h, out r))
                {
                    int gw = r.Right - r.Left;
                    int gh = r.Bottom - r.Top;
                    int ow = 860, oh = 620;
                    left = r.Left + Math.Max(20, (gw - ow) / 2.0);
                    top = r.Top + Math.Max(20, (gh - oh) / 2.0);
                }
            }
            catch { }

            string xaml = @"
<Window xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
        xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'
        Title='Project Beaches In-Game Overlay' Width='860' Height='620'
        WindowStyle='None' AllowsTransparency='True' Background='Transparent' Topmost='True' ShowInTaskbar='False'>
    <Window.Resources>
        <Style TargetType='ComboBoxItem'>
            <Setter Property='Foreground' Value='#E6EDF8'/>
            <Setter Property='Background' Value='#161C29'/>
            <Setter Property='Padding' Value='10,6'/>
            <Setter Property='FontFamily' Value='Segoe UI'/>
            <Setter Property='FontSize' Value='12'/>
            <Setter Property='Template'>
                <Setter.Value>
                    <ControlTemplate TargetType='ComboBoxItem'>
                        <Border x:Name='bd' Background='{TemplateBinding Background}' Padding='{TemplateBinding Padding}'>
                            <ContentPresenter/>
                        </Border>
                        <ControlTemplate.Triggers>
                            <Trigger Property='IsHighlighted' Value='True'>
                                <Setter TargetName='bd' Property='Background' Value='#28334A'/>
                                <Setter Property='Foreground' Value='#00E5A3'/>
                            </Trigger>
                        </ControlTemplate.Triggers>
                    </ControlTemplate>
                </Setter.Value>
            </Setter>
        </Style>
        <Style x:Key='OvrCombo' TargetType='ComboBox'>
            <Setter Property='Height' Value='32'/>
            <Setter Property='Foreground' Value='#E6EDF8'/>
            <Setter Property='Background' Value='#161C29'/>
            <Setter Property='FontFamily' Value='Segoe UI'/>
            <Setter Property='FontSize' Value='12'/>
            <Setter Property='Template'>
                <Setter.Value>
                    <ControlTemplate TargetType='ComboBox'>
                        <Grid>
                            <ToggleButton Focusable='False' IsChecked='{Binding IsDropDownOpen, Mode=TwoWay, RelativeSource={RelativeSource TemplatedParent}}' ClickMode='Press'>
                                <ToggleButton.Template>
                                    <ControlTemplate TargetType='ToggleButton'>
                                        <Border x:Name='bd' Background='#161C29' BorderBrush='#2E374D' BorderThickness='1' CornerRadius='6'>
                                            <Grid>
                                                <Grid.ColumnDefinitions>
                                                    <ColumnDefinition Width='*'/>
                                                    <ColumnDefinition Width='26'/>
                                                </Grid.ColumnDefinitions>
                                                <Path Grid.Column='1' HorizontalAlignment='Center' VerticalAlignment='Center' Data='M 0 0 L 5 5 L 10 0 Z' Fill='#9AA8C4'/>
                                            </Grid>
                                        </Border>
                                        <ControlTemplate.Triggers>
                                            <Trigger Property='IsMouseOver' Value='True'>
                                                <Setter TargetName='bd' Property='BorderBrush' Value='#00E5A3'/>
                                            </Trigger>
                                        </ControlTemplate.Triggers>
                                    </ControlTemplate>
                                </ToggleButton.Template>
                            </ToggleButton>
                            <ContentPresenter IsHitTestVisible='False' Content='{TemplateBinding SelectionBoxItem}' ContentTemplate='{TemplateBinding SelectionBoxItemTemplate}' Margin='10,0,28,0' VerticalAlignment='Center' HorizontalAlignment='Left'>
                                <ContentPresenter.Resources>
                                    <Style TargetType='TextBlock'><Setter Property='Foreground' Value='#E6EDF8'/></Style>
                                </ContentPresenter.Resources>
                            </ContentPresenter>
                            <Popup Placement='Bottom' IsOpen='{TemplateBinding IsDropDownOpen}' AllowsTransparency='True' Focusable='False'>
                                <Border MinWidth='{TemplateBinding ActualWidth}' MaxHeight='220' Margin='0,3,0,0' Background='#161C29' BorderBrush='#34405C' BorderThickness='1' CornerRadius='6'>
                                    <ScrollViewer SnapsToDevicePixels='True'><StackPanel IsItemsHost='True'/></ScrollViewer>
                                </Border>
                            </Popup>
                        </Grid>
                    </ControlTemplate>
                </Setter.Value>
            </Setter>
        </Style>
        <Style TargetType='TabItem'>
            <Setter Property='Foreground' Value='#9AA8C4'/>
            <Setter Property='FontFamily' Value='Bahnschrift, Segoe UI'/>
            <Setter Property='FontWeight' Value='SemiBold'/>
            <Setter Property='FontSize' Value='12'/>
            <Setter Property='Cursor' Value='Hand'/>
            <Setter Property='Template'>
                <Setter.Value>
                    <ControlTemplate TargetType='TabItem'>
                        <Border x:Name='bd' Background='#131824' BorderBrush='#252E42' BorderThickness='1' CornerRadius='7' Padding='12,6' Margin='0,0,6,0'>
                            <ContentPresenter ContentSource='Header' HorizontalAlignment='Center' VerticalAlignment='Center'/>
                        </Border>
                        <ControlTemplate.Triggers>
                            <Trigger Property='IsSelected' Value='True'>
                                <Setter TargetName='bd' Property='Background' Value='#1D2A3A'/>
                                <Setter TargetName='bd' Property='BorderBrush' Value='#00E5A3'/>
                                <Setter Property='Foreground' Value='#00E5A3'/>
                            </Trigger>
                        </ControlTemplate.Triggers>
                    </ControlTemplate>
                </Setter.Value>
            </Setter>
        </Style>
    </Window.Resources>
    <Border CornerRadius='14' Background='#F00D1119' BorderBrush='#00E5A3' BorderThickness='1.5' Padding='20'>
        <Grid>
            <Grid.RowDefinitions>
                <RowDefinition Height='Auto'/>
                <RowDefinition Height='*'/>
                <RowDefinition Height='Auto'/>
            </Grid.RowDefinitions>
            <DockPanel Grid.Row='0' Margin='0,0,0,12'>
                <StackPanel DockPanel.Dock='Left'>
                    <TextBlock Text='IN-GAME GRAPHICS OVERLAY (F1 / ESC TO RESUME)' FontFamily='Bahnschrift, Segoe UI' FontWeight='Bold' FontSize='17' Foreground='#F4F7FC'/>
                    <TextBlock x:Name='OvrSdkStatus' Text='SDK status...' FontFamily='Cascadia Mono, Consolas' FontSize='11' Foreground='#00E5A3' Margin='0,3,0,0'/>
                </StackPanel>
                <Button x:Name='BtnOvrSdk' DockPanel.Dock='Right' Content='DOWNLOAD SDK (~70 MB)' Padding='12,6' Background='#1A2233' Foreground='#EEF3FC' BorderBrush='#384664' Cursor='Hand'/>
            </DockPanel>
            <TabControl Grid.Row='1' Background='Transparent' BorderThickness='0' Padding='0,10,0,0'>
                <TabItem Header='Display &amp; DLSS'>
                    <ScrollViewer VerticalScrollBarVisibility='Auto'>
                        <StackPanel Margin='2,4,6,4'>
                            <TextBlock Text='RESOLUTION &amp; BLACKWELL UPSCALING' Foreground='#7EE7B8' FontSize='10.5' FontWeight='Bold' Margin='0,0,0,8'/>
                            <Grid>
                                <Grid.ColumnDefinitions>
                                    <ColumnDefinition Width='*'/><ColumnDefinition Width='12'/><ColumnDefinition Width='*'/><ColumnDefinition Width='12'/><ColumnDefinition Width='*'/>
                                </Grid.ColumnDefinitions>
                                <Grid.RowDefinitions>
                                    <RowDefinition Height='Auto'/><RowDefinition Height='10'/>
                                    <RowDefinition Height='Auto'/><RowDefinition Height='10'/>
                                    <RowDefinition Height='Auto'/>
                                </Grid.RowDefinitions>
                                <StackPanel Grid.Row='0' Grid.Column='0'>
                                    <TextBlock Text='CONSOLE PROFILE' Foreground='#B8C4DA' FontSize='10.5' FontWeight='SemiBold' Margin='0,0,0,4'/>
                                    <ComboBox x:Name='OvrConsole' Style='{StaticResource OvrCombo}'/>
                                </StackPanel>
                                <StackPanel Grid.Row='0' Grid.Column='2'>
                                    <TextBlock Text='OUTPUT RESOLUTION' Foreground='#B8C4DA' FontSize='10.5' FontWeight='SemiBold' Margin='0,0,0,4'/>
                                    <ComboBox x:Name='OvrOutputRes' Style='{StaticResource OvrCombo}'/>
                                </StackPanel>
                                <StackPanel Grid.Row='0' Grid.Column='4'>
                                    <TextBlock Text='DISPLAY MODE' Foreground='#B8C4DA' FontSize='10.5' FontWeight='SemiBold' Margin='0,0,0,4'/>
                                    <ComboBox x:Name='OvrDisplayMode' Style='{StaticResource OvrCombo}'/>
                                </StackPanel>
                                <StackPanel Grid.Row='2' Grid.Column='0'>
                                    <TextBlock Text='FPS LIMIT (0 = UNCAPPED)' Foreground='#B8C4DA' FontSize='10.5' FontWeight='SemiBold' Margin='0,0,0,4'/>
                                    <ComboBox x:Name='OvrFps' Style='{StaticResource OvrCombo}'/>
                                </StackPanel>
                                <StackPanel Grid.Row='2' Grid.Column='2'>
                                    <TextBlock Text='DLSS SUPER RESOLUTION' Foreground='#B8C4DA' FontSize='10.5' FontWeight='SemiBold' Margin='0,0,0,4'/>
                                    <ComboBox x:Name='OvrDlss' Style='{StaticResource OvrCombo}'/>
                                </StackPanel>
                                <StackPanel Grid.Row='2' Grid.Column='4'>
                                    <TextBlock Text='DLSS SHARPNESS' Foreground='#B8C4DA' FontSize='10.5' FontWeight='SemiBold' Margin='0,0,0,4'/>
                                    <ComboBox x:Name='OvrSharpness' Style='{StaticResource OvrCombo}'/>
                                </StackPanel>
                                <StackPanel Grid.Row='4' Grid.Column='0'>
                                    <TextBlock Text='MULTI FRAME GEN (BLACKWELL)' Foreground='#B8C4DA' FontSize='10.5' FontWeight='SemiBold' Margin='0,0,0,4'/>
                                    <ComboBox x:Name='OvrFrameGen' Style='{StaticResource OvrCombo}'/>
                                </StackPanel>
                            </Grid>
                            <TextBlock Text='WINDOW &amp; HUD CONTROLS' Foreground='#7EE7B8' FontSize='10.5' FontWeight='Bold' Margin='0,14,0,6'/>
                            <WrapPanel>
                                <CheckBox x:Name='OvrFullscreen' Content='Borderless Fullscreen' Foreground='#D5DFEE' Margin='0,0,16,8'/>
                                <CheckBox x:Name='OvrFullscreenOpt' Content='Fullscreen Optimizations' Foreground='#D5DFEE' Margin='0,0,16,8'/>
                                <CheckBox x:Name='OvrDebugHud' Content='Stats HUD (Toggle: F9 / F3)' Foreground='#D5DFEE' Margin='0,0,16,8'/>
                                <CheckBox x:Name='OvrMouseCapture' Content='Capture Mouse' Foreground='#D5DFEE' Margin='0,0,16,8'/>
                                <CheckBox x:Name='OvrSkipBink' Content='Skip Intro Video' Foreground='#D5DFEE' Margin='0,0,0,8'/>
                            </WrapPanel>
                        </StackPanel>
                    </ScrollViewer>
                </TabItem>
                <TabItem Header='Lighting &amp; SSR'>
                    <ScrollViewer VerticalScrollBarVisibility='Auto'>
                        <StackPanel Margin='2,4,6,4'>
                            <TextBlock Text='GLOBAL ILLUMINATION &amp; ATMOSPHERE' Foreground='#7EE7B8' FontSize='10.5' FontWeight='Bold' Margin='0,0,0,8'/>
                            <Grid>
                                <Grid.ColumnDefinitions>
                                    <ColumnDefinition Width='*'/><ColumnDefinition Width='12'/><ColumnDefinition Width='*'/>
                                </Grid.ColumnDefinitions>
                                <Grid.RowDefinitions>
                                    <RowDefinition Height='Auto'/><RowDefinition Height='10'/>
                                    <RowDefinition Height='Auto'/>
                                </Grid.RowDefinitions>
                                <StackPanel Grid.Row='0' Grid.Column='0'>
                                    <TextBlock Text='AMBIENT LIGHT LEVEL' Foreground='#B8C4DA' FontSize='10.5' FontWeight='SemiBold' Margin='0,0,0,4'/>
                                    <ComboBox x:Name='OvrAmbient' Style='{StaticResource OvrCombo}'/>
                                </StackPanel>
                                <StackPanel Grid.Row='0' Grid.Column='2'>
                                    <TextBlock Text='AIR / FOG SCATTER CAP' Foreground='#B8C4DA' FontSize='10.5' FontWeight='SemiBold' Margin='0,0,0,4'/>
                                    <ComboBox x:Name='OvrAmbientAir' Style='{StaticResource OvrCombo}'/>
                                </StackPanel>
                                <StackPanel Grid.Row='2' Grid.Column='0'>
                                    <TextBlock Text='SPECULAR STAND-IN' Foreground='#B8C4DA' FontSize='10.5' FontWeight='SemiBold' Margin='0,0,0,4'/>
                                    <ComboBox x:Name='OvrAmbientSpecular' Style='{StaticResource OvrCombo}'/>
                                </StackPanel>
                                <StackPanel Grid.Row='2' Grid.Column='2'>
                                    <TextBlock Text='DEPTH AO SHADE' Foreground='#B8C4DA' FontSize='10.5' FontWeight='SemiBold' Margin='0,0,0,4'/>
                                    <ComboBox x:Name='OvrAmbientShade' Style='{StaticResource OvrCombo}'/>
                                </StackPanel>
                            </Grid>
                            <TextBlock Text='REFLECTIONS &amp; STABILITY TOGGLES' Foreground='#7EE7B8' FontSize='10.5' FontWeight='Bold' Margin='0,14,0,6'/>
                            <WrapPanel>
                                <CheckBox x:Name='OvrSsrEnabled' Content='Screen-Space Reflections (SSR)' Foreground='#D5DFEE' Margin='0,0,16,8'/>
                                <CheckBox x:Name='OvrAmbientOnce' Content='Single-Bounce Light (Prevent Scene Flash)' Foreground='#D5DFEE' Margin='0,0,16,8'/>
                                <CheckBox x:Name='OvrSpecAlpha' Content='Glass &amp; Alpha Specular (disabled)' IsEnabled='False' Foreground='#D5DFEE' Margin='0,0,16,8'/>
                                <CheckBox x:Name='OvrRays' Content='Ray Tracing (BVH)' Foreground='#D5DFEE' Margin='0,0,16,8'/>
                                <CheckBox x:Name='OvrWaterLight' Content='Water Light' Foreground='#D5DFEE' Margin='0,0,16,8'/>
                                <CheckBox x:Name='OvrEarlyDepth' Content='Console Early Depth' Foreground='#D5DFEE' Margin='0,0,0,8'/>
                            </WrapPanel>
                        </StackPanel>
                    </ScrollViewer>
                </TabItem>
                <TabItem Header='Memory &amp; VRAM Pool'>
                    <ScrollViewer VerticalScrollBarVisibility='Auto'>
                        <StackPanel Margin='2,4,6,4'>
                            <TextBlock Text='VRAM &amp; TEXTURE STREAMING BUDGETS' Foreground='#7EE7B8' FontSize='10.5' FontWeight='Bold' Margin='0,0,0,8'/>
                            <Grid>
                                <Grid.ColumnDefinitions>
                                    <ColumnDefinition Width='*'/><ColumnDefinition Width='12'/><ColumnDefinition Width='*'/><ColumnDefinition Width='12'/><ColumnDefinition Width='*'/>
                                </Grid.ColumnDefinitions>
                                <Grid.RowDefinitions>
                                    <RowDefinition Height='Auto'/><RowDefinition Height='10'/>
                                    <RowDefinition Height='Auto'/><RowDefinition Height='10'/>
                                    <RowDefinition Height='Auto'/>
                                </Grid.RowDefinitions>
                                <StackPanel Grid.Row='0' Grid.Column='0'>
                                    <TextBlock Text='VRAM TEXTURE CEILING %' Foreground='#B8C4DA' FontSize='10.5' FontWeight='SemiBold' Margin='0,0,0,4'/>
                                    <ComboBox x:Name='OvrRoomPct' Style='{StaticResource OvrCombo}'/>
                                </StackPanel>
                                <StackPanel Grid.Row='0' Grid.Column='2'>
                                    <TextBlock Text='CARD BUFFER MIN (MB)' Foreground='#B8C4DA' FontSize='10.5' FontWeight='SemiBold' Margin='0,0,0,4'/>
                                    <ComboBox x:Name='OvrCardMinMb' Style='{StaticResource OvrCombo}'/>
                                </StackPanel>
                                <StackPanel Grid.Row='0' Grid.Column='4'>
                                    <TextBlock Text='CARD BUFFER MAX (MB)' Foreground='#B8C4DA' FontSize='10.5' FontWeight='SemiBold' Margin='0,0,0,4'/>
                                    <ComboBox x:Name='OvrCardMaxMb' Style='{StaticResource OvrCombo}'/>
                                </StackPanel>
                                <StackPanel Grid.Row='2' Grid.Column='0'>
                                    <TextBlock Text='TEXTURE BUDGET (MB)' Foreground='#B8C4DA' FontSize='10.5' FontWeight='SemiBold' Margin='0,0,0,4'/>
                                    <ComboBox x:Name='OvrTexBudgetMb' Style='{StaticResource OvrCombo}'/>
                                </StackPanel>
                                <StackPanel Grid.Row='2' Grid.Column='2'>
                                    <TextBlock Text='TEXTURE STAGE TIME (MS)' Foreground='#B8C4DA' FontSize='10.5' FontWeight='SemiBold' Margin='0,0,0,4'/>
                                    <ComboBox x:Name='OvrTexStageMs' Style='{StaticResource OvrCombo}'/>
                                </StackPanel>
                                <StackPanel Grid.Row='2' Grid.Column='4'>
                                    <TextBlock Text='TEXTURE SWEEP MODE' Foreground='#B8C4DA' FontSize='10.5' FontWeight='SemiBold' Margin='0,0,0,4'/>
                                    <ComboBox x:Name='OvrTexSweep' Style='{StaticResource OvrCombo}'/>
                                </StackPanel>
                                <StackPanel Grid.Row='4' Grid.Column='0'>
                                    <TextBlock Text='REBAR GPU UPLOAD' Foreground='#B8C4DA' FontSize='10.5' FontWeight='SemiBold' Margin='0,0,0,4'/>
                                    <ComboBox x:Name='OvrGpuUpload' Style='{StaticResource OvrCombo}'/>
                                </StackPanel>
                                <StackPanel Grid.Row='4' Grid.Column='2'>
                                    <TextBlock Text='DSTORAGE STAGING (MB)' Foreground='#B8C4DA' FontSize='10.5' FontWeight='SemiBold' Margin='0,0,0,4'/>
                                    <ComboBox x:Name='OvrDstorageMb' Style='{StaticResource OvrCombo}'/>
                                </StackPanel>
                                <StackPanel Grid.Row='4' Grid.Column='4'>
                                    <TextBlock Text='CARD WINDOWS (MB)' Foreground='#B8C4DA' FontSize='10.5' FontWeight='SemiBold' Margin='0,0,0,4'/>
                                    <ComboBox x:Name='OvrCardWinMb' Style='{StaticResource OvrCombo}'/>
                                </StackPanel>
                            </Grid>
                            <TextBlock Text='POOLING &amp; RESIDENCY FLAGS' Foreground='#7EE7B8' FontSize='10.5' FontWeight='Bold' Margin='0,14,0,6'/>
                            <WrapPanel>
                                <CheckBox x:Name='OvrCardBuffers' Content='GPU Card Buffers' Foreground='#D5DFEE' Margin='0,0,16,8'/>
                                <CheckBox x:Name='OvrTexNoWait' Content='Texture No-Wait' Foreground='#D5DFEE' Margin='0,0,16,8'/>
                                <CheckBox x:Name='OvrInplace' Content='In-Place Memory' Foreground='#D5DFEE' Margin='0,0,0,8'/>
                            </WrapPanel>
                        </StackPanel>
                    </ScrollViewer>
                </TabItem>
                <TabItem Header='Pipeline &amp; Sync'>
                    <ScrollViewer VerticalScrollBarVisibility='Auto'>
                        <StackPanel Margin='2,4,6,4'>
                            <TextBlock Text='COMMAND QUEUE &amp; SHADER WORKERS' Foreground='#7EE7B8' FontSize='10.5' FontWeight='Bold' Margin='0,0,0,8'/>
                            <Grid>
                                <Grid.ColumnDefinitions>
                                    <ColumnDefinition Width='*'/><ColumnDefinition Width='12'/><ColumnDefinition Width='*'/><ColumnDefinition Width='12'/><ColumnDefinition Width='*'/>
                                </Grid.ColumnDefinitions>
                                <Grid.RowDefinitions>
                                    <RowDefinition Height='Auto'/><RowDefinition Height='10'/>
                                    <RowDefinition Height='Auto'/>
                                </Grid.RowDefinitions>
                                <StackPanel Grid.Row='0' Grid.Column='0'>
                                    <TextBlock Text='GPU RELAY MODE' Foreground='#B8C4DA' FontSize='10.5' FontWeight='SemiBold' Margin='0,0,0,4'/>
                                    <ComboBox x:Name='OvrRelay' Style='{StaticResource OvrCombo}'/>
                                </StackPanel>
                                <StackPanel Grid.Row='0' Grid.Column='2'>
                                    <TextBlock Text='FILL WORKERS' Foreground='#B8C4DA' FontSize='10.5' FontWeight='SemiBold' Margin='0,0,0,4'/>
                                    <ComboBox x:Name='OvrFillWorkers' Style='{StaticResource OvrCombo}'/>
                                </StackPanel>
                                <StackPanel Grid.Row='0' Grid.Column='4'>
                                    <TextBlock Text='PIPELINE WAIT (MS)' Foreground='#B8C4DA' FontSize='10.5' FontWeight='SemiBold' Margin='0,0,0,4'/>
                                    <ComboBox x:Name='OvrPipeWait' Style='{StaticResource OvrCombo}'/>
                                </StackPanel>
                                <StackPanel Grid.Row='2' Grid.Column='0'>
                                    <TextBlock Text='PIPELINE WORKERS' Foreground='#B8C4DA' FontSize='10.5' FontWeight='SemiBold' Margin='0,0,0,4'/>
                                    <ComboBox x:Name='OvrPipeWorkers' Style='{StaticResource OvrCombo}'/>
                                </StackPanel>
                                <StackPanel Grid.Row='2' Grid.Column='2'>
                                    <TextBlock Text='EXCLUDED SHADERS' Foreground='#B8C4DA' FontSize='10.5' FontWeight='SemiBold' Margin='0,0,0,4'/>
                                    <ComboBox x:Name='OvrLeaveOut' Style='{StaticResource OvrCombo}'/>
                                </StackPanel>
                            </Grid>
                            <TextBlock Text='EXECUTION &amp; OPTIMIZATION FLAGS' Foreground='#7EE7B8' FontSize='10.5' FontWeight='Bold' Margin='0,14,0,6'/>
                            <WrapPanel>
                                <CheckBox x:Name='OvrAsyncSubmit' Content='Async Submit Queue' Foreground='#D5DFEE' Margin='0,0,16,8'/>
                                <CheckBox x:Name='OvrSyncGpu' Content='Strict Sync GPU' Foreground='#D5DFEE' Margin='0,0,16,8'/>
                                <CheckBox x:Name='OvrSweep' Content='Background Copy Sweep' Foreground='#D5DFEE' Margin='0,0,16,8'/>
                                <CheckBox x:Name='OvrShaderOpt' Content='Shader IR Optimizer' Foreground='#D5DFEE' Margin='0,0,0,8'/>
                            </WrapPanel>
                        </StackPanel>
                    </ScrollViewer>
                </TabItem>
            </TabControl>
            <StackPanel Grid.Row='2' Orientation='Horizontal' HorizontalAlignment='Right' Margin='0,12,0,0'>
                <Button x:Name='BtnOvrOpenLauncher' Content='OPEN FULL LAUNCHER' Padding='12,8' Margin='0,0,10,0' Background='#1A2233' Foreground='#EEF3FC' BorderBrush='#384664' Cursor='Hand'/>
                <Button x:Name='BtnOvrSaveOnly' Content='SAVE' Padding='14,8' Margin='0,0,10,0' Background='#1A2233' Foreground='#EEF3FC' BorderBrush='#384664' Cursor='Hand'/>
                <Button x:Name='BtnOvrApplyRestart' Content='SAVE &amp; RESTART GAME' Padding='16,8' Margin='0,0,10,0' Background='#00E5A3' Foreground='#0B0E14' FontWeight='Bold' BorderThickness='0' Cursor='Hand'/>
                <Button x:Name='BtnOvrResume' Content='RESUME (F1)' Padding='16,8' Background='#EEF3FC' Foreground='#0B0E14' FontWeight='Bold' BorderThickness='0' Cursor='Hand'/>
            </StackPanel>
        </Grid>
    </Border>
</Window>";

            var win = (Window)XamlReader.Parse(xaml);
            win.Left = left;
            win.Top = top;
            var txtSdk = (TextBlock)win.FindName("OvrSdkStatus");
            var btnSdk = (Button)win.FindName("BtnOvrSdk");
            var cbOvrConsole = (ComboBox)win.FindName("OvrConsole");
            var cbOvrRes = (ComboBox)win.FindName("OvrOutputRes");
            var cbOvrDisp = (ComboBox)win.FindName("OvrDisplayMode");
            var cbOvrFps = (ComboBox)win.FindName("OvrFps");
            var cbOvrDlss = (ComboBox)win.FindName("OvrDlss");
            var cbOvrSharp = (ComboBox)win.FindName("OvrSharpness");
            var cbOvrFg = (ComboBox)win.FindName("OvrFrameGen");
            var ckOvrFs = (CheckBox)win.FindName("OvrFullscreen");
            var ckOvrFsOpt = (CheckBox)win.FindName("OvrFullscreenOpt");
            var ckOvrHud = (CheckBox)win.FindName("OvrDebugHud");
            var ckOvrMouse = (CheckBox)win.FindName("OvrMouseCapture");
            var ckOvrBink = (CheckBox)win.FindName("OvrSkipBink");

            var cbOvrAmb = (ComboBox)win.FindName("OvrAmbient");
            var cbOvrAir = (ComboBox)win.FindName("OvrAmbientAir");
            var cbOvrSpec = (ComboBox)win.FindName("OvrAmbientSpecular");
            var cbOvrShade = (ComboBox)win.FindName("OvrAmbientShade");
            var ckOvrSsr = (CheckBox)win.FindName("OvrSsrEnabled");
            var ckOvrAmbOnce = (CheckBox)win.FindName("OvrAmbientOnce");
            var ckOvrSpecAlpha = (CheckBox)win.FindName("OvrSpecAlpha");
            var ckOvrRays = (CheckBox)win.FindName("OvrRays");
            var ckOvrWl = (CheckBox)win.FindName("OvrWaterLight");
            var ckOvrEd = (CheckBox)win.FindName("OvrEarlyDepth");

            var cbOvrRoom = (ComboBox)win.FindName("OvrRoomPct");
            var cbOvrCardMin = (ComboBox)win.FindName("OvrCardMinMb");
            var cbOvrCardMax = (ComboBox)win.FindName("OvrCardMaxMb");
            var cbOvrTexBud = (ComboBox)win.FindName("OvrTexBudgetMb");
            var cbOvrTexStMs = (ComboBox)win.FindName("OvrTexStageMs");
            var cbOvrSweepMode = (ComboBox)win.FindName("OvrTexSweep");
            var cbOvrGpuUp = (ComboBox)win.FindName("OvrGpuUpload");
            var cbOvrDstorage = (ComboBox)win.FindName("OvrDstorageMb");
            var cbOvrCardWin = (ComboBox)win.FindName("OvrCardWinMb");
            var ckOvrCardBuf = (CheckBox)win.FindName("OvrCardBuffers");
            var ckOvrNoWait = (CheckBox)win.FindName("OvrTexNoWait");
            var ckOvrInplace = (CheckBox)win.FindName("OvrInplace");

            var cbOvrRelay = (ComboBox)win.FindName("OvrRelay");
            var cbOvrFill = (ComboBox)win.FindName("OvrFillWorkers");
            var cbOvrPipeWait = (ComboBox)win.FindName("OvrPipeWait");
            var cbOvrPipeW = (ComboBox)win.FindName("OvrPipeWorkers");
            var cbOvrLeave = (ComboBox)win.FindName("OvrLeaveOut");
            var ckOvrAsync = (CheckBox)win.FindName("OvrAsyncSubmit");
            var ckOvrSync = (CheckBox)win.FindName("OvrSyncGpu");
            var ckOvrSweepEn = (CheckBox)win.FindName("OvrSweep");
            var ckOvrOpt = (CheckBox)win.FindName("OvrShaderOpt");

            InitCombo(cbOvrConsole, PresetsConsole);
            InitCombo(cbOvrRes, PresetsOutputRes);
            InitCombo(cbOvrDisp, PresetsDisplayMode);
            InitCombo(cbOvrFps, PresetsFps);
            InitCombo(cbOvrDlss, PresetsDlss);
            InitCombo(cbOvrSharp, PresetsSharpness);
            InitCombo(cbOvrFg, PresetsFrameGen);
            InitCombo(cbOvrAmb, PresetsAmbientLevel);
            InitCombo(cbOvrAir, PresetsAmbientAir);
            InitCombo(cbOvrSpec, PresetsAmbientSpecular);
            cbOvrSpec.IsEnabled = false;
            InitCombo(cbOvrShade, PresetsAmbientShade);
            InitCombo(cbOvrRoom, PresetsTexRoomPct);
            InitCombo(cbOvrCardMin, PresetsCardMinMb);
            InitCombo(cbOvrCardMax, PresetsCardMaxMb);
            InitCombo(cbOvrTexBud, PresetsTexBudgetMb);
            InitCombo(cbOvrTexStMs, PresetsTexStageMs);
            InitCombo(cbOvrSweepMode, PresetsTexSweep);
            InitCombo(cbOvrGpuUp, PresetsGpuUpload);
            InitCombo(cbOvrDstorage, PresetsDstorageMb);
            InitCombo(cbOvrCardWin, PresetsCardWinMb);
            InitCombo(cbOvrRelay, PresetsRelay);
            InitCombo(cbOvrFill, PresetsFillWorkers);
            InitCombo(cbOvrPipeWait, PresetsPipeWaitMs);
            InitCombo(cbOvrPipeW, PresetsThreadCounts);
            InitCombo(cbOvrLeave, PresetsLeaveOut);

            SetComboValue(cbOvrConsole, g.ConsoleProfile);
            SetComboValue(cbOvrRes, g.OutputRes);
            SetComboValue(cbOvrDisp, g.DisplayMode);
            SetComboValue(cbOvrFps, g.Fps);
            SetComboValue(cbOvrDlss, g.DlssMode);
            SetComboValue(cbOvrSharp, g.DlssSharpness);
            SetComboValue(cbOvrFg, g.FrameGen);
            ckOvrFs.IsChecked = g.Fullscreen;
            ckOvrFsOpt.IsChecked = g.FullscreenOpt;
            ckOvrHud.IsChecked = g.DebugHud;
            ckOvrMouse.IsChecked = g.MouseCapture;
            ckOvrBink.IsChecked = g.SkipBink;

            SetComboValue(cbOvrAmb, g.AmbientLevel);
            SetComboValue(cbOvrAir, g.AmbientAir);
            SetComboValue(cbOvrSpec, g.AmbientSpecular);
            SetComboValue(cbOvrShade, g.AmbientShade);
            ckOvrSsr.IsChecked = g.SsrEnabled;
            ckOvrAmbOnce.IsChecked = g.AmbientOnce;
            ckOvrSpecAlpha.IsChecked = g.AmbientSpecularAlpha;
            ckOvrRays.IsChecked = g.EnableRays;
            ckOvrWl.IsChecked = g.WaterLight;
            ckOvrEd.IsChecked = g.EarlyDepth;

            SetComboValue(cbOvrRoom, g.TextureRoomPercent);
            SetComboValue(cbOvrCardMin, g.CardBuffersMinMb);
            SetComboValue(cbOvrCardMax, g.CardBuffersMb);
            SetComboValue(cbOvrTexBud, g.TextureBudgetMb, "auto");
            SetComboValue(cbOvrTexStMs, g.TextureStageMs);
            SetComboValue(cbOvrSweepMode, g.TextureSweep);
            SetComboValue(cbOvrGpuUp, g.GpuUpload);
            SetComboValue(cbOvrDstorage, g.DstorageStagingMb);
            SetComboValue(cbOvrCardWin, g.CardWindowsMb);
            ckOvrCardBuf.IsChecked = g.CardBuffers;
            ckOvrNoWait.IsChecked = g.TextureNoWait;
            ckOvrInplace.IsChecked = g.InplaceMode;

            SetComboValue(cbOvrRelay, g.RelayMode);
            SetComboValue(cbOvrFill, g.FillWorkers);
            SetComboValue(cbOvrPipeWait, g.PipelineWaitMs, "default");
            SetComboValue(cbOvrPipeW, g.PipelineWorkers, "auto");
            SetComboValue(cbOvrLeave, g.LeaveOut, "none");
            ckOvrAsync.IsChecked = g.AsyncSubmit;
            ckOvrSync.IsChecked = g.SyncGpu;
            ckOvrSweepEn.IsChecked = g.SweepEnabled;
            ckOvrOpt.IsChecked = g.ShaderOpt;

            Action updateOvrSdk = () =>
            {
                bool ok = HasStreamlineSdk();
                txtSdk.Text = ok ? "NVIDIA Streamline SDK: Installed" : "NVIDIA Streamline SDK: Missing (~70 MB)";
                btnSdk.Content = ok ? "RE-DOWNLOAD SDK (~70 MB)" : "DOWNLOAD SDK (~70 MB)";
            };
            updateOvrSdk();

            Action commitOvr = () =>
            {
                g.ConsoleProfile = GetComboValue(cbOvrConsole, null, "series-s");
                g.OutputRes = GetComboValue(cbOvrRes, null, "2560x1440");
                g.DisplayMode = GetComboValue(cbOvrDisp, null, "auto");
                g.Fps = GetComboValue(cbOvrFps, null, "0");
                g.DlssMode = GetComboValue(cbOvrDlss, null, "quality");
                g.DlssSharpness = GetComboValue(cbOvrSharp, null, "0.45");
                g.FrameGen = GetComboValue(cbOvrFg, null, "off");
                g.Fullscreen = ckOvrFs.IsChecked == true;
                g.FullscreenOpt = ckOvrFsOpt.IsChecked == true;
                g.DebugHud = ckOvrHud.IsChecked == true;
                g.MouseCapture = ckOvrMouse.IsChecked == true;
                g.SkipBink = ckOvrBink.IsChecked == true;

                g.AmbientLevel = GetComboValue(cbOvrAmb, null, "0.8");
                g.AmbientAir = GetComboValue(cbOvrAir, null, "1.5");
                g.AmbientSpecular = GetComboValue(cbOvrSpec, null, "off");
                g.AmbientShade = GetComboValue(cbOvrShade, null, "1.0,0.6");
                g.SsrEnabled = ckOvrSsr.IsChecked == true;
                g.AmbientOnce = ckOvrAmbOnce.IsChecked == true;
                g.AmbientSpecularAlpha = ckOvrSpecAlpha.IsChecked == true;
                g.EnableRays = ckOvrRays.IsChecked == true;
                g.WaterLight = ckOvrWl.IsChecked == true;
                g.EarlyDepth = ckOvrEd.IsChecked == true;

                g.TextureRoomPercent = GetComboValue(cbOvrRoom, null, "72");
                g.CardBuffersMinMb = GetComboValue(cbOvrCardMin, null, "1");
                g.CardBuffersMb = GetComboValue(cbOvrCardMax, null, "1024");
                g.TextureBudgetMb = GetComboValue(cbOvrTexBud, "auto", "");
                g.TextureStageMs = GetComboValue(cbOvrTexStMs, null, "16");
                g.TextureSweep = GetComboValue(cbOvrSweepMode, null, "2");
                g.GpuUpload = GetComboValue(cbOvrGpuUp, null, "1");
                g.DstorageStagingMb = GetComboValue(cbOvrDstorage, null, "256");
                g.CardWindowsMb = GetComboValue(cbOvrCardWin, null, "1024");
                g.CardBuffers = ckOvrCardBuf.IsChecked == true;
                g.TextureNoWait = ckOvrNoWait.IsChecked == true;
                g.InplaceMode = ckOvrInplace.IsChecked == true;

                g.RelayMode = GetComboValue(cbOvrRelay, null, "2");
                g.FillWorkers = GetComboValue(cbOvrFill, null, "12");
                g.PipelineWaitMs = GetComboValue(cbOvrPipeWait, "default", "");
                g.PipelineWorkers = GetComboValue(cbOvrPipeW, "auto", "");
                g.LeaveOut = GetComboValue(cbOvrLeave, "none", "");
                g.AsyncSubmit = ckOvrAsync.IsChecked == true;
                g.SyncGpu = ckOvrSync.IsChecked == true;
                g.SweepEnabled = ckOvrSweepEn.IsChecked == true;
                g.ShaderOpt = ckOvrOpt.IsChecked == true;

                SaveStore();
                BindSettingsFromActive();
                ApplyActiveGameToHome();
            };

            btnSdk.Click += (s, e) =>
            {
                RunDownloadSdkAsync();
                win.Close();
            };
            ((Button)win.FindName("BtnOvrOpenLauncher")).Click += (s, e) =>
            {
                commitOvr();
                CloseInGameOverlay();
                BindSettingsFromActive();
                ShowPage(1);
                MainWin.Activate();
            };
            ((Button)win.FindName("BtnOvrSaveOnly")).Click += (s, e) => commitOvr();
            ((Button)win.FindName("BtnOvrApplyRestart")).Click += (s, e) =>
            {
                commitOvr();
                RestartRequested = true;
                CloseInGameOverlay();
                try { if (!proc.HasExited) proc.Kill(); } catch { }
            };
            ((Button)win.FindName("BtnOvrResume")).Click += (s, e) => CloseInGameOverlay();

            win.KeyDown += (s, e) =>
            {
                if (e.Key == Key.F1 || e.Key == Key.Escape)
                {
                    e.Handled = true;
                    CloseInGameOverlay();
                }
            };
            win.Closed += (s, e) =>
            {
                OverlayWin = null;
                try { menuOpenEvent.Reset(); } catch { }
            };
            OverlayWin = win;
            win.Show();
            win.Activate();
        }
    }
}
