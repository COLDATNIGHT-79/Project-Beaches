using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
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
        public string ConsoleProfile = "series-x";
        public string UnimplementedMode = "trap";
        public bool StrictImports = false;
        public string CacheDir = "";
        public string DataDir = "";
        public int ConfigVersion = 2;
        public bool ClearPipelines = false;
        public bool Precompile = false;
        public string WarmJobs = "";
        public bool WarmNoPipelines = false;

        // Legacy compatibility field for migrating older launcher-games.json
        public string Preset = "";

        // Display, Upscaling & Frame Rate
        public string OutputRes = "1920x1080";
        public string DisplayMode = "auto";
        public string DlssMode = "quality";
        public string DlssSharpness = "0.45";
        public string FrameGen = "off";
        public string Fps = "30";
        public bool DebugHud = false;

        // Lighting, Ambient, AO & Ray Tracing
        public string AmbientLevel = "0.6";
        public string AmbientSky = "auto";
        public string AmbientReflect = "0.5";
        public string AmbientShade = "1.0,0.6,0.1,0.45";
        public string AmbientTint = "1.0,0.98,0.94";
        public bool EnableRays = false;
        public bool BvhQuarantine = false;

        // Memory, VRAM & Textures
        public string PcMemoryGb = "28";
        public bool CardBuffers = false;
        public string CardBuffersMinMb = "32";
        public string CardBuffersMb = "512";
        public string CardWindowsMb = "0";
        public string TextureBudgetMb = "";
        public string TextureRoomPercent = "86";
        public string TextureStageMb = "512";
        public string TextureStageMs = "500";
        public string TextureGateS = "120";
        public string EarlyTexturesMs = "24";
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
        public bool AsyncSubmit = false;
        public bool SyncGpu = false;
        public bool SweepEnabled = true;
        public string PipelineWaitMs = "500";
        public string PipelineGateS = "120";
        public string PipelineWorkers = "";
        public string DstorageStagingMb = "256";
        public bool ShaderOpt = true;
        public bool WaveWhy = true;

        // Diagnostics & Extra Environment Overrides
        public string LogFilter = "info";
        public bool MemProfile = true;
        public bool D3d12Debug = false;
        public bool D3d12Gbv = false;
        public bool D3d12Dred = false;
        public bool D3d12Warp = false;
        public bool GpuTiming = false;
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
        private static TextBox TxtInlineRename;
        private static Button BtnPlay, BtnLocateHome, BtnWarmHome, BtnDeleteGame, BtnRenameHome;

        // Settings controls: Identity & Execution
        private static TextBox TxtSetName, TxtSetSubtitle, TxtSetExe, TxtSetTitleArgs, TxtSetBg, TxtSetLogo, TxtSetCacheDir, TxtSetDataDir, TxtSetWarmJobs;
        private static ComboBox CbConsole, CbUnimpl;
        private static CheckBox ChkStrict, ChkClear, ChkWarm, ChkWarmNoPipelines;

        // Settings controls: Display & Upscaling
        private static TextBox TxtOutputRes, TxtDisplayMode, TxtDlssSharpness, TxtFps;
        private static ComboBox CbDlss, CbFrameGen;
        private static CheckBox ChkDebugHud;

        // Settings controls: Lighting & RT
        private static TextBox TxtAmbientLevel, TxtAmbientSky, TxtAmbientReflect, TxtAmbientShade, TxtAmbientTint;
        private static CheckBox ChkRays, ChkBvhQuarantine;

        // Settings controls: Memory & Textures
        private static TextBox TxtPcMemGb, TxtCardMinMb, TxtCardMb, TxtCardWinMb, TxtTexBudgetMb, TxtTexRoomPct, TxtTexStageMb, TxtTexStageMs, TxtTexGateS, TxtEarlyTexMs;
        private static ComboBox CbTexSweep, CbGpuUpload;
        private static CheckBox ChkCardBuffers, ChkTexNoWait, ChkInplace;

        // Settings controls: Pipeline & Synchronization
        private static TextBox TxtFillWorkers, TxtWorkers, TxtLateWaitLists, TxtPipeWaitMs, TxtPipeGateS, TxtPipeWorkers, TxtDstorageStagingMb;
        private static ComboBox CbRelay;
        private static CheckBox ChkParallelPreludes, ChkWideMerge, ChkWideRefresh, ChkIndirectWindow, ChkBindCache, ChkDeclareOnce, ChkCardRehashRuns, ChkJoinCopies, ChkAsyncSubmit, ChkSyncGpu, ChkSweepEnabled, ChkShaderOpt, ChkWaveWhy;

        // Settings controls: Diagnostics & Custom Env
        private static TextBox TxtLogFilter, TxtSkipPipelines, TxtCustomEnv;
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
            if (g.ConfigVersion < 2)
            {
                // Upgrade v1 tuning defaults that starved VRAM/ReBAR, stalled
                // card readbacks, blocked cutscene pipelines, or isolated saves.
                bool isPrimary = Store.Games.Count > 0 && object.ReferenceEquals(g, Store.Games[0]);
                if (isPrimary)
                {
                    string oldId = g.Id;
                    g.Id = "default";
                    if (string.Equals(Store.SelectedId, oldId, StringComparison.OrdinalIgnoreCase) || Store.Games.Count == 1)
                    {
                        Store.SelectedId = "default";
                    }
                }
                if (string.Equals(g.Id, "default", StringComparison.OrdinalIgnoreCase))
                {
                    g.CacheDir = GetDefaultCacheDir(g);
                    g.DataDir = GetDefaultDataDir(g);
                }
                g.CardBuffers = false;
                g.CardBuffersMinMb = "32";
                g.CardBuffersMb = "512";
                g.TextureRoomPercent = "86";
                g.RelayMode = "2";
                g.PipelineWaitMs = "500";
                g.DstorageStagingMb = "256";
                g.ConfigVersion = 2;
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
            if (string.IsNullOrWhiteSpace(g.OutputRes)) g.OutputRes = "1920x1080";
            if (string.IsNullOrWhiteSpace(g.DisplayMode)) g.DisplayMode = "auto";
            if (string.IsNullOrWhiteSpace(g.DlssMode)) g.DlssMode = "quality";
            if (string.IsNullOrWhiteSpace(g.DlssSharpness)) g.DlssSharpness = "0.45";
            if (string.IsNullOrWhiteSpace(g.FrameGen)) g.FrameGen = "off";
            if (string.IsNullOrWhiteSpace(g.Fps)) g.Fps = "30";
            if (string.IsNullOrWhiteSpace(g.AmbientLevel)) g.AmbientLevel = "0.6";
            if (string.IsNullOrWhiteSpace(g.AmbientSky)) g.AmbientSky = "auto";
            if (string.IsNullOrWhiteSpace(g.AmbientReflect)) g.AmbientReflect = "0.5";
            if (string.IsNullOrWhiteSpace(g.AmbientShade)) g.AmbientShade = "1.0,0.6,0.1,0.45";
            if (string.IsNullOrWhiteSpace(g.AmbientTint)) g.AmbientTint = "1.0,0.98,0.94";
            if (string.IsNullOrWhiteSpace(g.PcMemoryGb)) g.PcMemoryGb = "28";
            if (string.IsNullOrWhiteSpace(g.CardBuffersMinMb)) g.CardBuffersMinMb = "1";
            if (string.IsNullOrWhiteSpace(g.CardBuffersMb)) g.CardBuffersMb = "1024";
            if (string.IsNullOrWhiteSpace(g.CardWindowsMb)) g.CardWindowsMb = "0";
            if (string.IsNullOrWhiteSpace(g.TextureRoomPercent)) g.TextureRoomPercent = "86";
            if (string.IsNullOrWhiteSpace(g.TextureStageMb)) g.TextureStageMb = "512";
            if (string.IsNullOrWhiteSpace(g.TextureStageMs)) g.TextureStageMs = "500";
            if (string.IsNullOrWhiteSpace(g.TextureGateS)) g.TextureGateS = "120";
            if (string.IsNullOrWhiteSpace(g.EarlyTexturesMs)) g.EarlyTexturesMs = "24";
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
                        <Button x:Name='BtnWarmHome' Style='{StaticResource GlassBtn}' Height='38' Padding='14,0' Content='WARM SHADERS' FontSize='12'/>
                    </StackPanel>

                    <StackPanel VerticalAlignment='Bottom' HorizontalAlignment='Right' Width='250'>
                        <Button x:Name='BtnPlay' Style='{StaticResource PlayPillBtn}' Height='52' Content='PLAY' FontSize='20' Padding='20,0'/>
                        <TextBlock x:Name='TxtHomeStatus' Text='Ready to launch' FontFamily='{StaticResource BodyFont}' FontSize='11.5'
                                   Foreground='#C5D1E6' HorizontalAlignment='Right' Margin='0,8,4,0' TextTrimming='CharacterEllipsis'/>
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
                                <Button x:Name='BtnPresetBalanced' Style='{StaticResource GlassBtn}' Height='28' Padding='12,0' Content='Balanced 1080p (Quality)' FontSize='11' Margin='0,0,8,0'/>
                                <Button x:Name='BtnPresetPerf' Style='{StaticResource GlassBtn}' Height='28' Padding='12,0' Content='High FPS / DLSS Perf' FontSize='11' Margin='0,0,8,0'/>
                                <Button x:Name='BtnPreset1440' Style='{StaticResource GlassBtn}' Height='28' Padding='12,0' Content='1440p Sharp' FontSize='11'/>
                            </StackPanel>

                            <!-- 1. Game Profile, Paths & Execution -->
                            <Border Background='#131824' BorderBrush='#252E42' BorderThickness='1' CornerRadius='12' Padding='18' Margin='0,0,0,14'>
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
                                            <TextBlock Style='{StaticResource FieldLabel}' Text='WARM JOBS (--jobs, blank=auto)'/>
                                            <TextBox x:Name='TxtSetWarmJobs' Style='{StaticResource DarkTextBox}'/>
                                        </StackPanel>
                                    </Grid>
                                    <WrapPanel Margin='0,12,0,0'>
                                        <CheckBox x:Name='ChkStrict' Style='{StaticResource ToggleSwitch}' Content='Strict Imports (--strict)' Margin='0,0,18,6'/>
                                        <CheckBox x:Name='ChkClear' Style='{StaticResource ToggleSwitch}' Content='Clear Pipeline Cache on Launch' Margin='0,0,18,6'/>
                                        <CheckBox x:Name='ChkWarm' Style='{StaticResource ToggleSwitch}' Content='Force Warm Shaders on Launch' Margin='0,0,18,6'/>
                                        <CheckBox x:Name='ChkWarmNoPipelines' Style='{StaticResource ToggleSwitch}' Content='Warm Translate-Only (--no-pipelines)' Margin='0,0,0,6'/>
                                    </WrapPanel>
                                </StackPanel>
                            </Border>

                            <!-- 2. Display, DLSS & FrameGen -->
                            <Border Background='#131824' BorderBrush='#252E42' BorderThickness='1' CornerRadius='12' Padding='18' Margin='0,0,0,14'>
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
                                            <TextBlock Style='{StaticResource FieldLabel}' Text='OUTPUT RESOLUTION (VICTORY_OUTPUT_RES)'/>
                                            <TextBox x:Name='TxtOutputRes' Style='{StaticResource DarkTextBox}'/>
                                        </StackPanel>
                                        <StackPanel Grid.Row='0' Grid.Column='2'>
                                            <TextBlock Style='{StaticResource FieldLabel}' Text='RENDER MODE (auto or WxH)'/>
                                            <TextBox x:Name='TxtDisplayMode' Style='{StaticResource DarkTextBox}'/>
                                        </StackPanel>
                                        <StackPanel Grid.Row='0' Grid.Column='4'>
                                            <TextBlock Style='{StaticResource FieldLabel}' Text='FRAME CAP FPS (0=uncapped)'/>
                                            <TextBox x:Name='TxtFps' Style='{StaticResource DarkTextBox}'/>
                                        </StackPanel>

                                        <StackPanel Grid.Row='2' Grid.Column='0'>
                                            <TextBlock Style='{StaticResource FieldLabel}' Text='DLSS SUPER RESOLUTION'/>
                                            <ComboBox x:Name='CbDlss' Style='{StaticResource DarkCombo}'/>
                                        </StackPanel>
                                        <StackPanel Grid.Row='2' Grid.Column='2'>
                                            <TextBlock Style='{StaticResource FieldLabel}' Text='DLSS SHARPNESS (0.0 - 1.0)'/>
                                            <TextBox x:Name='TxtDlssSharpness' Style='{StaticResource DarkTextBox}'/>
                                        </StackPanel>
                                        <StackPanel Grid.Row='2' Grid.Column='4'>
                                            <TextBlock Style='{StaticResource FieldLabel}' Text='DLSS FRAME GENERATION'/>
                                            <ComboBox x:Name='CbFrameGen' Style='{StaticResource DarkCombo}'/>
                                        </StackPanel>
                                    </Grid>
                                    <CheckBox x:Name='ChkDebugHud' Style='{StaticResource ToggleSwitch}' Content='Show Title FPS / Debug HUD (VICTORY_DEBUG_HUD)' Margin='0,12,0,0'/>
                                </StackPanel>
                            </Border>

                            <!-- 3. Lighting, Ambient & Ray Tracing -->
                            <Border Background='#131824' BorderBrush='#252E42' BorderThickness='1' CornerRadius='12' Padding='18' Margin='0,0,0,14'>
                                <StackPanel>
                                    <TextBlock Style='{StaticResource SectionTitle}' Text='LIGHTING, AMBIENT, AO &amp; RAY TRACING'/>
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
                                            <TextBlock Style='{StaticResource FieldLabel}' Text='AMBIENT LEVEL (e.g. 0.6 or off)'/>
                                            <TextBox x:Name='TxtAmbientLevel' Style='{StaticResource DarkTextBox}'/>
                                        </StackPanel>
                                        <StackPanel Grid.Row='0' Grid.Column='2'>
                                            <TextBlock Style='{StaticResource FieldLabel}' Text='SKY TRACKING (auto, off, gain,least,pow)'/>
                                            <TextBox x:Name='TxtAmbientSky' Style='{StaticResource DarkTextBox}'/>
                                        </StackPanel>
                                        <StackPanel Grid.Row='0' Grid.Column='4'>
                                            <TextBlock Style='{StaticResource FieldLabel}' Text='REFLECTION CLAMP (VICTORY_AMBIENT_REFLECT)'/>
                                            <TextBox x:Name='TxtAmbientReflect' Style='{StaticResource DarkTextBox}'/>
                                        </StackPanel>

                                        <StackPanel Grid.Row='2' Grid.Column='0' Grid.ColumnSpan='3'>
                                            <TextBlock Style='{StaticResource FieldLabel}' Text='DEPTH AO SHADE (strength,radius,near,tan_y)'/>
                                            <TextBox x:Name='TxtAmbientShade' Style='{StaticResource DarkTextBox}'/>
                                        </StackPanel>
                                        <StackPanel Grid.Row='2' Grid.Column='4'>
                                            <TextBlock Style='{StaticResource FieldLabel}' Text='AMBIENT TINT (r,g,b)'/>
                                            <TextBox x:Name='TxtAmbientTint' Style='{StaticResource DarkTextBox}'/>
                                        </StackPanel>
                                    </Grid>
                                    <WrapPanel Margin='0,12,0,0'>
                                        <CheckBox x:Name='ChkRays' Style='{StaticResource ToggleSwitch}' Content='Enable Ray Tracing (BVH + ActivateRays + RT Resolve)' Margin='0,0,18,0'/>
                                        <CheckBox x:Name='ChkBvhQuarantine' Style='{StaticResource ToggleSwitch}' Content='BVH Quarantine (VICTORY_BVH_QUARANTINE)' Margin='0'/>
                                    </WrapPanel>
                                </StackPanel>
                            </Border>

                            <!-- 4. Memory, VRAM & Textures -->
                            <Border Background='#131824' BorderBrush='#252E42' BorderThickness='1' CornerRadius='12' Padding='18' Margin='0,0,0,14'>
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
                                            <TextBlock Style='{StaticResource FieldLabel}' Text='PC MEMORY BUDGET GB (0=default)'/>
                                            <TextBox x:Name='TxtPcMemGb' Style='{StaticResource DarkTextBox}'/>
                                        </StackPanel>
                                        <StackPanel Grid.Row='0' Grid.Column='2'>
                                            <TextBlock Style='{StaticResource FieldLabel}' Text='CARD BUFFER MIN (MB)'/>
                                            <TextBox x:Name='TxtCardMinMb' Style='{StaticResource DarkTextBox}'/>
                                        </StackPanel>
                                        <StackPanel Grid.Row='0' Grid.Column='4'>
                                            <TextBlock Style='{StaticResource FieldLabel}' Text='CARD BUFFER MAX POOL (MB)'/>
                                            <TextBox x:Name='TxtCardMb' Style='{StaticResource DarkTextBox}'/>
                                        </StackPanel>

                                        <StackPanel Grid.Row='2' Grid.Column='0'>
                                            <TextBlock Style='{StaticResource FieldLabel}' Text='CARD WINDOWS (MB)'/>
                                            <TextBox x:Name='TxtCardWinMb' Style='{StaticResource DarkTextBox}'/>
                                        </StackPanel>
                                        <StackPanel Grid.Row='2' Grid.Column='2'>
                                            <TextBlock Style='{StaticResource FieldLabel}' Text='TEXTURE BUDGET MB (blank=auto)'/>
                                            <TextBox x:Name='TxtTexBudgetMb' Style='{StaticResource DarkTextBox}'/>
                                        </StackPanel>
                                        <StackPanel Grid.Row='2' Grid.Column='4'>
                                            <TextBlock Style='{StaticResource FieldLabel}' Text='TEXTURE ROOM PERCENT (50-97)'/>
                                            <TextBox x:Name='TxtTexRoomPct' Style='{StaticResource DarkTextBox}'/>
                                        </StackPanel>

                                        <StackPanel Grid.Row='4' Grid.Column='0'>
                                            <TextBlock Style='{StaticResource FieldLabel}' Text='TEXTURE STAGE BUDGET (MB)'/>
                                            <TextBox x:Name='TxtTexStageMb' Style='{StaticResource DarkTextBox}'/>
                                        </StackPanel>
                                        <StackPanel Grid.Row='4' Grid.Column='2'>
                                            <TextBlock Style='{StaticResource FieldLabel}' Text='TEXTURE STAGE BUDGET (MS)'/>
                                            <TextBox x:Name='TxtTexStageMs' Style='{StaticResource DarkTextBox}'/>
                                        </StackPanel>
                                        <StackPanel Grid.Row='4' Grid.Column='4'>
                                            <TextBlock Style='{StaticResource FieldLabel}' Text='EARLY TEXTURES WINDOW (MS)'/>
                                            <TextBox x:Name='TxtEarlyTexMs' Style='{StaticResource DarkTextBox}'/>
                                        </StackPanel>

                                        <StackPanel Grid.Row='6' Grid.Column='0'>
                                            <TextBlock Style='{StaticResource FieldLabel}' Text='TEXTURE GATE TIMEOUT (S)'/>
                                            <TextBox x:Name='TxtTexGateS' Style='{StaticResource DarkTextBox}'/>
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

                            <!-- 5. Runtime Workers, Pipelines & Sync -->
                            <Border Background='#131824' BorderBrush='#252E42' BorderThickness='1' CornerRadius='12' Padding='18' Margin='0,0,0,14'>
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
                                            <TextBox x:Name='TxtFillWorkers' Style='{StaticResource DarkTextBox}'/>
                                        </StackPanel>
                                        <StackPanel Grid.Row='0' Grid.Column='2'>
                                            <TextBlock Style='{StaticResource FieldLabel}' Text='PARALLEL WORKERS (blank=auto)'/>
                                            <TextBox x:Name='TxtWorkers' Style='{StaticResource DarkTextBox}'/>
                                        </StackPanel>
                                        <StackPanel Grid.Row='0' Grid.Column='4'>
                                            <TextBlock Style='{StaticResource FieldLabel}' Text='LATE WAIT LISTS'/>
                                            <TextBox x:Name='TxtLateWaitLists' Style='{StaticResource DarkTextBox}'/>
                                        </StackPanel>

                                        <StackPanel Grid.Row='2' Grid.Column='0'>
                                            <TextBlock Style='{StaticResource FieldLabel}' Text='PIPELINE WAIT MS (blank=default)'/>
                                            <TextBox x:Name='TxtPipeWaitMs' Style='{StaticResource DarkTextBox}'/>
                                        </StackPanel>
                                        <StackPanel Grid.Row='2' Grid.Column='2'>
                                            <TextBlock Style='{StaticResource FieldLabel}' Text='PIPELINE GATE (S)'/>
                                            <TextBox x:Name='TxtPipeGateS' Style='{StaticResource DarkTextBox}'/>
                                        </StackPanel>
                                        <StackPanel Grid.Row='2' Grid.Column='4'>
                                            <TextBlock Style='{StaticResource FieldLabel}' Text='PIPELINE WORKERS (blank=auto)'/>
                                            <TextBox x:Name='TxtPipeWorkers' Style='{StaticResource DarkTextBox}'/>
                                        </StackPanel>

                                        <StackPanel Grid.Row='4' Grid.Column='0'>
                                            <TextBlock Style='{StaticResource FieldLabel}' Text='GPU RELAY MODE'/>
                                            <ComboBox x:Name='CbRelay' Style='{StaticResource DarkCombo}'/>
                                        </StackPanel>
                                        <StackPanel Grid.Row='4' Grid.Column='2'>
                                            <TextBlock Style='{StaticResource FieldLabel}' Text='DSTORAGE STAGING FLOOR (MB)'/>
                                            <TextBox x:Name='TxtDstorageStagingMb' Style='{StaticResource DarkTextBox}'/>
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
                                        <CheckBox x:Name='ChkWaveWhy' Style='{StaticResource ToggleSwitch}' Content='Log Wave64 Diagnostics' Margin='0,0,0,6'/>
                                    </WrapPanel>
                                </StackPanel>
                            </Border>

                            <!-- 6. Diagnostics & Custom Environment Overrides -->
                            <Border Background='#131824' BorderBrush='#252E42' BorderThickness='1' CornerRadius='12' Padding='18' Margin='0,0,0,12'>
                                <StackPanel>
                                    <TextBlock Style='{StaticResource SectionTitle}' Text='DIAGNOSTICS &amp; CUSTOM ENVIRONMENT OVERRIDES'/>
                                    <Grid>
                                        <Grid.ColumnDefinitions>
                                            <ColumnDefinition Width='*'/>
                                            <ColumnDefinition Width='14'/>
                                            <ColumnDefinition Width='2*'/>
                                        </Grid.ColumnDefinitions>
                                        <StackPanel Grid.Column='0'>
                                            <TextBlock Style='{StaticResource FieldLabel}' Text='LOG FILTER (VICTORY_LOG)'/>
                                            <TextBox x:Name='TxtLogFilter' Style='{StaticResource DarkTextBox}'/>
                                        </StackPanel>
                                        <StackPanel Grid.Column='2'>
                                            <TextBlock Style='{StaticResource FieldLabel}' Text='SKIP PIPELINE HASHES (comma-separated)'/>
                                            <TextBox x:Name='TxtSkipPipelines' Style='{StaticResource DarkTextBox}'/>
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
            BtnDeleteGame = (Button)win.FindName("BtnDeleteGame");
            BtnRenameHome = (Button)win.FindName("BtnRenameHome");

            // Settings refs
            TxtSetName = (TextBox)win.FindName("TxtSetName");
            TxtSetSubtitle = (TextBox)win.FindName("TxtSetSubtitle");
            TxtSetExe = (TextBox)win.FindName("TxtSetExe");
            TxtSetTitleArgs = (TextBox)win.FindName("TxtSetTitleArgs");
            TxtSetBg = (TextBox)win.FindName("TxtSetBg");
            TxtSetLogo = (TextBox)win.FindName("TxtSetLogo");
            TxtSetCacheDir = (TextBox)win.FindName("TxtSetCacheDir");
            TxtSetDataDir = (TextBox)win.FindName("TxtSetDataDir");
            TxtSetWarmJobs = (TextBox)win.FindName("TxtSetWarmJobs");
            CbConsole = (ComboBox)win.FindName("CbConsole");
            CbUnimpl = (ComboBox)win.FindName("CbUnimpl");
            ChkStrict = (CheckBox)win.FindName("ChkStrict");
            ChkClear = (CheckBox)win.FindName("ChkClear");
            ChkWarm = (CheckBox)win.FindName("ChkWarm");
            ChkWarmNoPipelines = (CheckBox)win.FindName("ChkWarmNoPipelines");

            TxtOutputRes = (TextBox)win.FindName("TxtOutputRes");
            TxtDisplayMode = (TextBox)win.FindName("TxtDisplayMode");
            TxtDlssSharpness = (TextBox)win.FindName("TxtDlssSharpness");
            TxtFps = (TextBox)win.FindName("TxtFps");
            CbDlss = (ComboBox)win.FindName("CbDlss");
            CbFrameGen = (ComboBox)win.FindName("CbFrameGen");
            ChkDebugHud = (CheckBox)win.FindName("ChkDebugHud");

            TxtAmbientLevel = (TextBox)win.FindName("TxtAmbientLevel");
            TxtAmbientSky = (TextBox)win.FindName("TxtAmbientSky");
            TxtAmbientReflect = (TextBox)win.FindName("TxtAmbientReflect");
            TxtAmbientShade = (TextBox)win.FindName("TxtAmbientShade");
            TxtAmbientTint = (TextBox)win.FindName("TxtAmbientTint");
            ChkRays = (CheckBox)win.FindName("ChkRays");
            ChkBvhQuarantine = (CheckBox)win.FindName("ChkBvhQuarantine");

            TxtPcMemGb = (TextBox)win.FindName("TxtPcMemGb");
            TxtCardMinMb = (TextBox)win.FindName("TxtCardMinMb");
            TxtCardMb = (TextBox)win.FindName("TxtCardMb");
            TxtCardWinMb = (TextBox)win.FindName("TxtCardWinMb");
            TxtTexBudgetMb = (TextBox)win.FindName("TxtTexBudgetMb");
            TxtTexRoomPct = (TextBox)win.FindName("TxtTexRoomPct");
            TxtTexStageMb = (TextBox)win.FindName("TxtTexStageMb");
            TxtTexStageMs = (TextBox)win.FindName("TxtTexStageMs");
            TxtTexGateS = (TextBox)win.FindName("TxtTexGateS");
            TxtEarlyTexMs = (TextBox)win.FindName("TxtEarlyTexMs");
            CbTexSweep = (ComboBox)win.FindName("CbTexSweep");
            CbGpuUpload = (ComboBox)win.FindName("CbGpuUpload");
            ChkCardBuffers = (CheckBox)win.FindName("ChkCardBuffers");
            ChkTexNoWait = (CheckBox)win.FindName("ChkTexNoWait");
            ChkInplace = (CheckBox)win.FindName("ChkInplace");

            TxtFillWorkers = (TextBox)win.FindName("TxtFillWorkers");
            TxtWorkers = (TextBox)win.FindName("TxtWorkers");
            TxtLateWaitLists = (TextBox)win.FindName("TxtLateWaitLists");
            TxtPipeWaitMs = (TextBox)win.FindName("TxtPipeWaitMs");
            TxtPipeGateS = (TextBox)win.FindName("TxtPipeGateS");
            TxtPipeWorkers = (TextBox)win.FindName("TxtPipeWorkers");
            TxtDstorageStagingMb = (TextBox)win.FindName("TxtDstorageStagingMb");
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

            TxtLogFilter = (TextBox)win.FindName("TxtLogFilter");
            TxtSkipPipelines = (TextBox)win.FindName("TxtSkipPipelines");
            TxtCustomEnv = (TextBox)win.FindName("TxtCustomEnv");
            ChkMemProfile = (CheckBox)win.FindName("ChkMemProfile");
            ChkD3dDebug = (CheckBox)win.FindName("ChkD3dDebug");
            ChkD3dGbv = (CheckBox)win.FindName("ChkD3dGbv");
            ChkD3dDred = (CheckBox)win.FindName("ChkD3dDred");
            ChkD3dWarp = (CheckBox)win.FindName("ChkD3dWarp");
            ChkGpuTiming = (CheckBox)win.FindName("ChkGpuTiming");

            foreach (var x in new[] { "series-x", "series-s" }) CbConsole.Items.Add(x);
            foreach (var x in new[] { "trap", "zero" }) CbUnimpl.Items.Add(x);
            foreach (var x in new[] { "quality", "balanced", "performance", "ultra", "dlaa", "auto", "off" }) CbDlss.Items.Add(x);
            foreach (var x in new[] { "off", "auto", "2x", "3x", "4x" }) CbFrameGen.Items.Add(x);
            foreach (var x in new[] { "2", "count", "0" }) CbTexSweep.Items.Add(x);
            foreach (var x in new[] { "auto", "1", "0" }) CbGpuUpload.Items.Add(x);
            foreach (var x in new[] { "1", "0", "2" }) CbRelay.Items.Add(x);

            // Add game refs
            TxtAddName = (TextBox)win.FindName("TxtAddName");
            TxtAddSubtitle = (TextBox)win.FindName("TxtAddSubtitle");
            TxtAddExe = (TextBox)win.FindName("TxtAddExe");
            TxtAddBg = (TextBox)win.FindName("TxtAddBg");
            TxtAddLogo = (TextBox)win.FindName("TxtAddLogo");
            CbAddConsole = (ComboBox)win.FindName("CbAddConsole");
            foreach (var x in new[] { "series-x", "series-s" }) CbAddConsole.Items.Add(x);

            // Rail & Home wiring
            ((Button)win.FindName("BtnAddGameRail")).Click += (s, e) =>
            {
                TxtAddName.Text = "";
                TxtAddSubtitle.Text = "NATIVE D3D12 COMPATIBILITY LAYER";
                TxtAddExe.Text = "";
                TxtAddBg.Text = "";
                TxtAddLogo.Text = "";
                SelectCombo(CbAddConsole, "series-x");
                ShowPage(2);
            };
            ((Button)win.FindName("BtnLocateRail")).Click += (s, e) => LocateGameExeForActive();
            BtnLocateHome.Click += (s, e) => LocateGameExeForActive();
            ((Button)win.FindName("BtnSettingsRail")).Click += (s, e) => { BindSettingsFromActive(); ShowPage(1); };
            ((Button)win.FindName("BtnCustomizeHome")).Click += (s, e) => { BindSettingsFromActive(); ShowPage(1); };
            ((Button)win.FindName("BtnLogsRail")).Click += (s, e) => { RefreshLogPreview(); ShowPage(3); };

            BtnWarmHome.Click += (s, e) => StartLaunch(true);
            BtnPlay.Click += (s, e) => StartLaunch(false);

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
                TxtOutputRes.Text = "1920x1080";
                TxtDisplayMode.Text = "auto";
                SelectCombo(CbDlss, "quality");
                TxtDlssSharpness.Text = "0.45";
                SelectCombo(CbFrameGen, "off");
                TxtFps.Text = "30";
                TxtAmbientLevel.Text = "0.6";
                TxtAmbientReflect.Text = "0.5";
            };
            ((Button)win.FindName("BtnPresetPerf")).Click += (s, e) =>
            {
                TxtOutputRes.Text = "1920x1080";
                TxtDisplayMode.Text = "auto";
                SelectCombo(CbDlss, "performance");
                TxtDlssSharpness.Text = "0.50";
                SelectCombo(CbFrameGen, "off");
                TxtFps.Text = "60";
                TxtAmbientLevel.Text = "0.6";
                TxtAmbientReflect.Text = "0.5";
            };
            ((Button)win.FindName("BtnPreset1440")).Click += (s, e) =>
            {
                TxtOutputRes.Text = "2560x1440";
                TxtDisplayMode.Text = "auto";
                SelectCombo(CbDlss, "quality");
                TxtDlssSharpness.Text = "0.45";
                SelectCombo(CbFrameGen, "off");
                TxtFps.Text = "30";
                TxtAmbientLevel.Text = "0.6";
                TxtAmbientReflect.Text = "0.5";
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
            string shaderDir = Path.Combine(GetEffectiveCacheDir(g), "shaders");
            int shaderDirs = Directory.Exists(shaderDir) ? Directory.GetDirectories(shaderDir).Length : 0;
            TxtHomeStatus.Text = hasExe
                ? string.Format("Ready · {0} · DLSS {1} · Cache {2} ({3} dirs)",
                    g.OutputRes, g.DlssMode, shaderDirs >= 200 ? "Warm" : "Cold", shaderDirs)
                : "Target executable not set — click Locate Exe";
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

        private static void SelectCombo(ComboBox cb, string val)
        {
            for (int i = 0; i < cb.Items.Count; i++)
            {
                if (string.Equals(cb.Items[i].ToString(), val, StringComparison.OrdinalIgnoreCase))
                {
                    cb.SelectedIndex = i;
                    return;
                }
            }
            if (cb.Items.Count > 0) cb.SelectedIndex = 0;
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
            TxtSetWarmJobs.Text = g.WarmJobs ?? "";
            SelectCombo(CbConsole, g.ConsoleProfile);
            SelectCombo(CbUnimpl, g.UnimplementedMode);
            ChkStrict.IsChecked = g.StrictImports;
            ChkClear.IsChecked = g.ClearPipelines;
            ChkWarm.IsChecked = g.Precompile;
            ChkWarmNoPipelines.IsChecked = g.WarmNoPipelines;

            TxtOutputRes.Text = g.OutputRes;
            TxtDisplayMode.Text = g.DisplayMode;
            TxtDlssSharpness.Text = g.DlssSharpness;
            TxtFps.Text = g.Fps;
            SelectCombo(CbDlss, g.DlssMode);
            SelectCombo(CbFrameGen, g.FrameGen);
            ChkDebugHud.IsChecked = g.DebugHud;

            TxtAmbientLevel.Text = g.AmbientLevel;
            TxtAmbientSky.Text = g.AmbientSky;
            TxtAmbientReflect.Text = g.AmbientReflect;
            TxtAmbientShade.Text = g.AmbientShade;
            TxtAmbientTint.Text = g.AmbientTint;
            ChkRays.IsChecked = g.EnableRays;
            ChkBvhQuarantine.IsChecked = g.BvhQuarantine;

            TxtPcMemGb.Text = g.PcMemoryGb;
            TxtCardMinMb.Text = g.CardBuffersMinMb;
            TxtCardMb.Text = g.CardBuffersMb;
            TxtCardWinMb.Text = g.CardWindowsMb;
            TxtTexBudgetMb.Text = g.TextureBudgetMb ?? "";
            TxtTexRoomPct.Text = g.TextureRoomPercent;
            TxtTexStageMb.Text = g.TextureStageMb;
            TxtTexStageMs.Text = g.TextureStageMs;
            TxtTexGateS.Text = g.TextureGateS;
            TxtEarlyTexMs.Text = g.EarlyTexturesMs;
            SelectCombo(CbTexSweep, g.TextureSweep);
            SelectCombo(CbGpuUpload, g.GpuUpload);
            ChkCardBuffers.IsChecked = g.CardBuffers;
            ChkTexNoWait.IsChecked = g.TextureNoWait;
            ChkInplace.IsChecked = g.InplaceMode;

            TxtFillWorkers.Text = g.FillWorkers;
            TxtWorkers.Text = g.Workers ?? "";
            TxtLateWaitLists.Text = g.LateWaitLists;
            TxtPipeWaitMs.Text = g.PipelineWaitMs ?? "";
            TxtPipeGateS.Text = g.PipelineGateS;
            TxtPipeWorkers.Text = g.PipelineWorkers ?? "";
            TxtDstorageStagingMb.Text = g.DstorageStagingMb;
            SelectCombo(CbRelay, g.RelayMode);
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

            TxtLogFilter.Text = g.LogFilter;
            TxtSkipPipelines.Text = g.SkipPipelines ?? "";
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
            g.WarmJobs = (TxtSetWarmJobs.Text ?? "").Trim();
            if (CbConsole.SelectedItem != null) g.ConsoleProfile = CbConsole.SelectedItem.ToString();
            if (CbUnimpl.SelectedItem != null) g.UnimplementedMode = CbUnimpl.SelectedItem.ToString();
            g.StrictImports = ChkStrict.IsChecked == true;
            g.ClearPipelines = ChkClear.IsChecked == true;
            g.Precompile = ChkWarm.IsChecked == true;
            g.WarmNoPipelines = ChkWarmNoPipelines.IsChecked == true;

            g.OutputRes = ValOr(TxtOutputRes, "1920x1080");
            g.DisplayMode = ValOr(TxtDisplayMode, "auto");
            g.DlssSharpness = ValOr(TxtDlssSharpness, "0.45");
            g.Fps = ValOr(TxtFps, "30");
            if (CbDlss.SelectedItem != null) g.DlssMode = CbDlss.SelectedItem.ToString();
            if (CbFrameGen.SelectedItem != null) g.FrameGen = CbFrameGen.SelectedItem.ToString();
            g.DebugHud = ChkDebugHud.IsChecked == true;

            g.AmbientLevel = ValOr(TxtAmbientLevel, "0.6");
            g.AmbientSky = ValOr(TxtAmbientSky, "auto");
            g.AmbientReflect = ValOr(TxtAmbientReflect, "0.5");
            g.AmbientShade = ValOr(TxtAmbientShade, "1.0,0.6,0.1,0.45");
            g.AmbientTint = ValOr(TxtAmbientTint, "1.0,0.98,0.94");
            g.EnableRays = ChkRays.IsChecked == true;
            g.BvhQuarantine = ChkBvhQuarantine.IsChecked == true;

            g.PcMemoryGb = ValOr(TxtPcMemGb, "28");
            g.CardBuffersMinMb = ValOr(TxtCardMinMb, "32");
            g.CardBuffersMb = ValOr(TxtCardMb, "512");
            g.CardWindowsMb = ValOr(TxtCardWinMb, "0");
            g.TextureBudgetMb = (TxtTexBudgetMb.Text ?? "").Trim();
            g.TextureRoomPercent = ValOr(TxtTexRoomPct, "86");
            g.TextureStageMb = ValOr(TxtTexStageMb, "512");
            g.TextureStageMs = ValOr(TxtTexStageMs, "500");
            g.TextureGateS = ValOr(TxtTexGateS, "120");
            g.EarlyTexturesMs = ValOr(TxtEarlyTexMs, "24");
            if (CbTexSweep.SelectedItem != null) g.TextureSweep = CbTexSweep.SelectedItem.ToString();
            if (CbGpuUpload.SelectedItem != null) g.GpuUpload = CbGpuUpload.SelectedItem.ToString();
            g.CardBuffers = ChkCardBuffers.IsChecked == true;
            g.TextureNoWait = ChkTexNoWait.IsChecked == true;
            g.InplaceMode = ChkInplace.IsChecked == true;

            g.FillWorkers = ValOr(TxtFillWorkers, "12");
            g.Workers = (TxtWorkers.Text ?? "").Trim();
            g.LateWaitLists = ValOr(TxtLateWaitLists, "256");
            g.PipelineWaitMs = (TxtPipeWaitMs.Text ?? "").Trim();
            g.PipelineGateS = ValOr(TxtPipeGateS, "120");
            g.PipelineWorkers = (TxtPipeWorkers.Text ?? "").Trim();
            g.DstorageStagingMb = ValOr(TxtDstorageStagingMb, "256");
            if (CbRelay.SelectedItem != null) g.RelayMode = CbRelay.SelectedItem.ToString();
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

            g.LogFilter = ValOr(TxtLogFilter, "info");
            g.SkipPipelines = (TxtSkipPipelines.Text ?? "").Trim();
            g.CustomEnvVars = TxtCustomEnv.Text ?? "";
            g.MemProfile = ChkMemProfile.IsChecked == true;
            g.D3d12Debug = ChkD3dDebug.IsChecked == true;
            g.D3d12Gbv = ChkD3dGbv.IsChecked == true;
            g.D3d12Dred = ChkD3dDred.IsChecked == true;
            g.D3d12Warp = ChkD3dWarp.IsChecked == true;
            g.GpuTiming = ChkGpuTiming.IsChecked == true;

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
            bool is1440 = string.Equals(cfg.OutputRes, "2560x1440", StringComparison.OrdinalIgnoreCase);
            switch (cfg.DlssMode.ToLowerInvariant())
            {
                case "performance": return is1440 ? "1280x720" : "960x540";
                case "balanced": return is1440 ? "1488x838" : "1116x628";
                case "quality": return is1440 ? "1706x960" : "1280x720";
                case "ultra": return "640x360";
                default: return cfg.OutputRes;
            }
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

            IsLaunching = true;
            BtnPlay.IsEnabled = false;
            BtnWarmHome.IsEnabled = false;
            BtnPlay.Content = warmOnly ? "WARMING..." : "LAUNCHING...";
            TxtHomeStatus.Text = warmOnly ? "Preparing bundled runtime..." : "Preparing standalone runtime...";

            var cfg = g;
            Task.Run(() =>
            {
                try
                {
                    string exe = EnsureBundledBinary("victory.exe");
                    string warmExe = EnsureBundledBinary("victory-warm.exe");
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
                    Directory.CreateDirectory(cacheRoot);
                    Directory.CreateDirectory(dataRoot);
                    Directory.CreateDirectory(Path.Combine(ConfigDir, "logs"));

                    if (cfg.ClearPipelines && Directory.Exists(pipelineDir))
                    {
                        Directory.Delete(pipelineDir, true);
                    }

                    string exeHash;
                    using (var sha = SHA256.Create())
                    using (var fs = File.OpenRead(exe))
                    {
                        exeHash = BitConverter.ToString(sha.ComputeHash(fs)).Replace("-", "");
                    }
                    string expectedStamp = string.Format("{0}|rays={1}|console={2}|opt={3}",
                        exeHash, cfg.EnableRays ? 1 : 0, cfg.ConsoleProfile, cfg.ShaderOpt ? 1 : 0);
                    string currentStamp = File.Exists(stampFile) ? File.ReadAllText(stampFile).Trim() : "";
                    int shaderDirs = Directory.Exists(shaderDir) ? Directory.GetDirectories(shaderDir).Length : 0;
                    bool hasWarm = (currentStamp == expectedStamp) && shaderDirs >= 200;

                    if (warmOnly || cfg.Precompile || !hasWarm)
                    {
                        MainWin.Dispatcher.Invoke(() => TxtHomeStatus.Text = "Warming shaders (" + cfg.Name + ")...");
                        string warmTargetExe = !string.IsNullOrEmpty(warmExe) && File.Exists(warmExe) && string.IsNullOrWhiteSpace(cfg.WarmJobs) && !cfg.WarmNoPipelines
                            ? warmExe
                            : exe;
                        string warmArgs;
                        if (warmTargetExe == warmExe)
                        {
                            warmArgs = "\"" + cfg.ExePath + "\"";
                        }
                        else
                        {
                            string targetDir = Path.GetDirectoryName(cfg.ExePath) ?? cfg.ExePath;
                            warmArgs = "warm \"" + targetDir + "\"";
                            if (!string.IsNullOrWhiteSpace(cfg.WarmJobs)) warmArgs += " --jobs " + cfg.WarmJobs.Trim();
                            if (cfg.WarmNoPipelines) warmArgs += " --no-pipelines";
                        }

                        var wpsi = new ProcessStartInfo(warmTargetExe, warmArgs)
                        {
                            UseShellExecute = false,
                            CreateNoWindow = false,
                            WorkingDirectory = BinDir
                        };
                        wpsi.EnvironmentVariables["VICTORY_CACHE_DIR"] = cacheRoot;
                        wpsi.EnvironmentVariables["VICTORY_DATA_DIR"] = dataRoot;
                        wpsi.EnvironmentVariables["VICTORY_WAVE_WHY"] = cfg.WaveWhy ? "1" : "0";
                        wpsi.EnvironmentVariables["VICTORY_RT_RESOLVE"] = cfg.EnableRays ? "1" : "0";
                        wpsi.EnvironmentVariables["VICTORY_ACTIVATE_RAYS"] = cfg.EnableRays ? "1" : "0";
                        wpsi.EnvironmentVariables["VICTORY_SHADER_OPT"] = cfg.ShaderOpt ? "1" : "0";
                        using (var wp = Process.Start(wpsi))
                        {
                            wp.WaitForExit();
                            if (wp.ExitCode == 0)
                            {
                                Directory.CreateDirectory(shaderDir);
                                File.WriteAllText(stampFile, expectedStamp);
                            }
                        }
                    }

                    if (warmOnly)
                    {
                        MainWin.Dispatcher.Invoke(() => ApplyActiveGameToHome());
                        return;
                    }

                    string displayMode = ResolveDisplayMode(cfg);
                    string cliArgs = string.Format("run --console {0} --unimplemented {1}{2} --execute \"{3}\"",
                        cfg.ConsoleProfile,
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
                    env["VICTORY_DATA_DIR"] = dataRoot;

                    // Display / DLSS / FrameGen
                    env["VICTORY_FPS"] = cfg.Fps;
                    env["VICTORY_DLSS"] = cfg.DlssMode.ToLowerInvariant();
                    env["VICTORY_DLSS_SHARPNESS"] = cfg.DlssSharpness;
                    env["VICTORY_DLSS_FRAMEGEN"] = cfg.FrameGen.ToLowerInvariant();
                    env["VICTORY_OUTPUT_RES"] = cfg.OutputRes;
                    env["VICTORY_DISPLAY_MODE"] = displayMode;
                    env["VICTORY_DEBUG_HUD"] = cfg.DebugHud ? "1" : "0";

                    // Ambient & Ray Tracing
                    env["VICTORY_AMBIENT"] = cfg.AmbientLevel;
                    if (!string.Equals(cfg.AmbientSky, "auto", StringComparison.OrdinalIgnoreCase))
                        env["VICTORY_AMBIENT_SKY"] = cfg.AmbientSky;
                    env["VICTORY_AMBIENT_REFLECT"] = cfg.AmbientReflect;
                    env["VICTORY_AMBIENT_SHADE"] = cfg.AmbientShade;
                    env["VICTORY_AMBIENT_TINT"] = cfg.AmbientTint;
                    env["VICTORY_BVH_BUILDER"] = cfg.EnableRays ? "1" : "0";
                    env["VICTORY_ACTIVATE_RAYS"] = cfg.EnableRays ? "1" : "0";
                    env["VICTORY_RT_RESOLVE"] = cfg.EnableRays ? "1" : "0";
                    env["VICTORY_BVH_QUARANTINE"] = cfg.BvhQuarantine ? "1" : "0";

                    // Memory & Textures
                    if (cfg.PcMemoryGb != "0") env["VICTORY_PC_MEMORY_GB"] = cfg.PcMemoryGb;
                    env["VICTORY_CARD_BUFFERS"] = cfg.CardBuffers ? "1" : "0";
                    if (cfg.CardBuffers)
                    {
                        env["VICTORY_CARD_BUFFERS_MIN_MB"] = cfg.CardBuffersMinMb;
                        env["VICTORY_CARD_BUFFERS_MB"] = cfg.CardBuffersMb;
                    }
                    env["VICTORY_CARD_WINDOWS_MB"] = cfg.CardWindowsMb;
                    if (!string.IsNullOrWhiteSpace(cfg.TextureBudgetMb))
                        env["VICTORY_TEXTURE_BUDGET_MB"] = cfg.TextureBudgetMb.Trim();
                    env["VICTORY_TEXTURE_ROOM_PERCENT"] = cfg.TextureRoomPercent;
                    env["VICTORY_TEXTURE_STAGE_MB"] = cfg.TextureStageMb;
                    env["VICTORY_TEXTURE_STAGE_MS"] = cfg.TextureStageMs;
                    env["VICTORY_TEXTURE_GATE_S"] = cfg.TextureGateS;
                    env["VICTORY_EARLY_TEXTURES_MS"] = cfg.EarlyTexturesMs;
                    env["VICTORY_TEXTURE_NO_WAIT"] = cfg.TextureNoWait ? "1" : "0";
                    env["VICTORY_TEXTURE_SWEEP"] = cfg.TextureSweep;
                    if (!string.Equals(cfg.GpuUpload, "auto", StringComparison.OrdinalIgnoreCase))
                        env["VICTORY_GPU_UPLOAD"] = cfg.GpuUpload;
                    env["VICTORY_INPLACE"] = cfg.InplaceMode ? "1" : "0";

                    // Workers, Pipelines & Sync
                    env["VICTORY_FILL_WORKERS"] = cfg.FillWorkers;
                    if (!string.IsNullOrWhiteSpace(cfg.Workers))
                        env["VICTORY_WORKERS"] = cfg.Workers.Trim();
                    env["VICTORY_LATE_WAIT_LISTS"] = cfg.LateWaitLists;
                    env["VICTORY_PARALLEL_PRELUDES"] = cfg.ParallelPreludes ? "1" : "0";
                    env["VICTORY_WIDE_MERGE"] = cfg.WideMerge ? "1" : "0";
                    env["VICTORY_WIDE_REFRESH"] = cfg.WideRefresh ? "1" : "0";
                    env["VICTORY_INDIRECT_WINDOW"] = cfg.IndirectWindow ? "1" : "0";
                    env["VICTORY_BIND_CACHE"] = cfg.BindCache ? "1" : "0";
                    env["VICTORY_DECLARE_ONCE"] = cfg.DeclareOnce ? "1" : "0";
                    env["VICTORY_CARD_REHASH_RUNS"] = cfg.CardRehashRuns ? "1" : "0";
                    env["VICTORY_JOIN_COPIES"] = cfg.JoinCopies ? "1" : "0";
                    env["VICTORY_RELAY"] = cfg.RelayMode;
                    env["VICTORY_ASYNC_SUBMIT"] = cfg.AsyncSubmit ? "1" : "0";
                    env["VICTORY_SYNC_GPU"] = cfg.SyncGpu ? "1" : "0";
                    env["VICTORY_SWEEP"] = cfg.SweepEnabled ? "1" : "0";
                    if (!string.IsNullOrWhiteSpace(cfg.PipelineWaitMs))
                        env["VICTORY_PIPELINE_WAIT_MS"] = cfg.PipelineWaitMs.Trim();
                    env["VICTORY_PIPELINE_GATE_S"] = cfg.PipelineGateS;
                    if (!string.IsNullOrWhiteSpace(cfg.PipelineWorkers))
                        env["VICTORY_PIPELINE_WORKERS"] = cfg.PipelineWorkers.Trim();
                    env["VICTORY_DSTORAGE_STAGING_MB"] = cfg.DstorageStagingMb;
                    env["VICTORY_SHADER_OPT"] = cfg.ShaderOpt ? "1" : "0";
                    env["VICTORY_WAVE_WHY"] = cfg.WaveWhy ? "1" : "0";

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
                        BtnPlay.Content = "RUNNING";
                        TxtHomeStatus.Text = string.Format("Running {0} ({1} -> {2})", cfg.Name, displayMode, cfg.OutputRes);
                    });

                    using (var proc = Process.Start(psi))
                    using (var logWriter = new StreamWriter(logPath, false, Encoding.UTF8))
                    {
                        object writeLock = new object();
                        proc.OutputDataReceived += (s, ev) => { if (ev.Data != null) lock (writeLock) logWriter.WriteLine(ev.Data); };
                        proc.ErrorDataReceived += (s, ev) => { if (ev.Data != null) lock (writeLock) logWriter.WriteLine(ev.Data); };
                        proc.BeginOutputReadLine();
                        proc.BeginErrorReadLine();
                        proc.WaitForExit();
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
                        IsLaunching = false;
                        BtnPlay.IsEnabled = true;
                        BtnWarmHome.IsEnabled = true;
                        BtnPlay.Content = "PLAY";
                        ApplyActiveGameToHome();
                    });
                }
            });
        }
    }
}
