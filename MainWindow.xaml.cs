using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Input;
using System.Management;
using MessageBox = System.Windows.MessageBox;
using Forms = System.Windows.Forms;
using ARMY.Engine;

namespace ARMY;

public partial class MainWindow : Window
{
    private readonly ArmyCore _armyCore = new();
    private readonly string _dataDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ARMY");
    private AppSettings _settings = new();
    private string _consoleProfile = "series-s";
    private string _shaderPrepareMode = "balanced";
    private string SettingsFile => Path.Combine(_dataDirectory, "settings.json");
    private const string RuntimeVersion = "1.1.3";
    private const string RuntimeZipUrl = "https://git.gtahub.st/ClemEsBot1/vodka-continued/releases/download/vodka-continued-1.1.3/vodka-continued-win64.zip";
    private const string RuntimeChecksumsUrl = "https://git.gtahub.st/ClemEsBot1/vodka-continued/releases/download/vodka-continued-1.1.3/SHA256SUMS.txt";
    private string RuntimeRoot => Path.Combine(_dataDirectory, "Runtime", "VodkaContinued-" + RuntimeVersion);
    private static readonly HttpClient RuntimeHttp = new() { Timeout = TimeSpan.FromMinutes(15) };
    private System.Windows.Threading.DispatcherTimer? _gameWatchTimer;
    private string? _launchedGameProcessName;
    private int? _runtimeProcessId;
    private bool _gameWasDetected;
    private bool _changingTheme;
    private readonly HashSet<int> _trackedGameProcessIds = new();

    public MainWindow() { InitializeComponent(); LoadSettings(); }

    private void Window_Loaded(object sender, RoutedEventArgs e)
    {
        ShowView("home");
        RefreshPaths();
        RefreshSettingsControls();
        _changingTheme = true;
        ThemeBox.SelectedValue = NormalizeTheme(_settings.Theme);
        _changingTheme = false;
        ApplyTheme(_settings.Theme);
        SidebarRuntimeText.Text = FindRuntimeFile("vodka-continued-launcher.exe") is null
            ? "Компоненты запуска ещё не установлены"
            : "Компоненты запуска готовы";
        if (!string.IsNullOrWhiteSpace(_settings.GameDirectory) && Directory.Exists(_settings.GameDirectory))
            GameStatusText.Text = "Папка игры сохранена. Среда запуска ARMY подключается отдельно.";
        WriteLog("ARMY started.");
        _ = RefreshSystemRecommendationsAsync();
    }

    private async Task RefreshSystemRecommendationsAsync()
    {
        RecommendationTitleText.Text = "Анализируем компьютер…";
        RecommendationDetailsText.Text = "Считываем характеристики системы.";
        SettingsRecommendationTitleText.Text = "Анализируем компьютер…";
        SettingsRecommendationDetailsText.Text = "Получаем сведения об оборудовании.";
        try
        {
            var bounds = Forms.Screen.PrimaryScreen?.Bounds;
            var snapshot = await Task.Run(() => ReadSystemSnapshot(bounds?.Width ?? 0, bounds?.Height ?? 0));
            var recommendedConsole = ((snapshot.VramGb > 0 && snapshot.VramGb <= 8.5) || (snapshot.RamGb > 0 && snapshot.RamGb <= 16))
                ? "series-s" : "series-x";
            var recommendedShaderMode = (snapshot.RamGb > 0 && snapshot.RamGb < 16) || (snapshot.VramGb > 0 && snapshot.VramGb < 8)
                ? "fast"
                : snapshot.RamGb >= 32 && snapshot.VramGb >= 12 ? "full" : "balanced";
            _consoleProfile = _settings.ConsoleProfile is "series-s" or "series-x" ? _settings.ConsoleProfile : recommendedConsole;
            _shaderPrepareMode = _settings.ShaderPrepareMode is "fast" or "balanced" or "full" ? _settings.ShaderPrepareMode : recommendedShaderMode;
            RefreshSettingsControls();
            SystemCpuText.Text = snapshot.Cpu;
            SystemGpuText.Text = snapshot.Gpu;
            SystemRamText.Text = snapshot.Ram;
            SystemDisplayText.Text = snapshot.Display;
            RecommendationTitleText.Text = snapshot.Profile;
            RecommendationDetailsText.Text = snapshot.ShortAdvice;
            SettingsRecommendationTitleText.Text = snapshot.Profile;
            SettingsRecommendationDetailsText.Text = snapshot.Advice;
            WriteLog("System analysis completed: " + snapshot.Profile + "; GPU=" + snapshot.Gpu);
        }
        catch (Exception ex)
        {
            RecommendationTitleText.Text = "Анализ не завершён";
            RecommendationDetailsText.Text = "Не удалось получить часть данных. Повтори анализ в настройках.";
            SettingsRecommendationTitleText.Text = "Не удалось завершить анализ";
            SettingsRecommendationDetailsText.Text = ex.Message;
            WriteLog("System analysis failed: " + ex);
        }
    }

    private static SystemSnapshot ReadSystemSnapshot(int displayWidth, int displayHeight)
    {
        string cpu = "Не удалось определить";
        int cores = Environment.ProcessorCount;
        double ramGb = 0;
        string gpuName = "Не удалось определить";
        double vramGb = 0;
        bool vramKnown = false;

        try
        {
            using var searcher = new ManagementObjectSearcher("SELECT Name, NumberOfCores FROM Win32_Processor");
            foreach (ManagementObject item in searcher.Get())
            {
                var name = Convert.ToString(item["Name"])?.Trim();
                if (!string.IsNullOrWhiteSpace(name)) cpu = name;
                var physical = Convert.ToInt32(item["NumberOfCores"] ?? 0);
                if (physical > 0) cores = physical;
                break;
            }
        }
        catch { }

        // DXGI returns a 64-bit dedicated-memory value. WMI AdapterRAM is 32-bit
        // and can report a false 4 GB for cards with larger VRAM.
        try
        {
            var adapter = ReadBestDxgiAdapter();
            if (adapter is not null)
            {
                gpuName = adapter.Value.Name;
                if (adapter.Value.DedicatedBytes > 0)
                {
                    vramGb = adapter.Value.DedicatedBytes / 1024d / 1024d / 1024d;
                    vramKnown = true;
                }
            }
        }
        catch (Exception ex) { WriteStaticLog("DXGI adapter enumeration failed: " + ex.Message); }

        try
        {
            using var searcher = new ManagementObjectSearcher("SELECT TotalPhysicalMemory FROM Win32_ComputerSystem");
            foreach (ManagementObject item in searcher.Get())
            {
                var bytes = Convert.ToUInt64(item["TotalPhysicalMemory"] ?? 0UL);
                if (bytes > 0) ramGb = bytes / 1024d / 1024d / 1024d;
                break;
            }
        }
        catch { }

        var display = displayWidth > 0 && displayHeight > 0 ? $"{displayWidth} × {displayHeight}" : "Не удалось определить";
        var ramText = ramGb > 0 ? $"{ramGb:0.0} ГБ" : "Не удалось определить";
        var gpuText = vramKnown ? $"{gpuName} · {vramGb:0.0} ГБ выделенной VRAM" : $"{gpuName} · объём выделенной VRAM не определён";
        var nativeGpuStatus = NativeGpuInterop.RunSelfTest();
        gpuText += Environment.NewLine + "ARMY Native: " + nativeGpuStatus;
        WriteStaticLog("Native GPU self-test: " + nativeGpuStatus);

        string profile;
        string advice;
        if ((ramGb > 0 && ramGb < 12) || (vramKnown && vramGb < 6))
        {
            profile = "Профиль: производительность";
            advice = "Начни с 1080p, низких или средних настроек, отключённой трассировки лучей и DLSS/FSR Balanced. Повышай качество постепенно, следя за загрузкой GPU и VRAM.";
        }
        else if (ramGb >= 32 && vramKnown && vramGb >= 12 && cores >= 8)
        {
            profile = "Профиль: высокое качество";
            advice = "Есть хороший запас по ОЗУ, видеопамяти и ядрам. Для поддерживаемых игр начни с 1440p и высокого пресета; трассировку лучей проверяй постепенно.";
        }
        else if (ramGb > 0 && vramKnown)
        {
            profile = "Профиль: сбалансированный";
            advice = vramGb <= 8
                ? "Отправная точка: 1080p, средние настройки, текстуры под фактический расход VRAM, RT выключен. При необходимости используй DLSS/FSR Quality или Balanced."
                : "Отправная точка: 1080p или 1440p, средне-высокие настройки, RT включать после проверки плавности. При необходимости используй DLSS/FSR Quality.";
        }
        else
        {
            profile = "Профиль: предварительный";
            advice = "Часть характеристик не удалось достоверно определить. ARMY не будет угадывать объём видеопамяти: проверь драйвер видеокарты и повтори анализ. Пока используй средние настройки.";
        }

        if (ramGb > 0 && ramGb < 16) advice += " ОЗУ немного: закрой тяжёлые фоновые приложения перед запуском.";
        else if (ramGb >= 16 && ramGb < 24) advice += " Оставляй запас оперативной памяти для игры и фоновых задач.";

        var shortAdvice = advice.Length > 210 ? advice[..207] + "…" : advice;
        advice += Environment.NewLine + Environment.NewLine + "Это общая оценка оборудования, а не подтверждённый профиль GTA VI. ARMY пока не меняет параметры Windows или игры автоматически.";
        return new SystemSnapshot(cpu, gpuText, ramText, display, profile, shortAdvice, advice, vramGb, ramGb);
    }

    private static AdapterInfo? ReadBestDxgiAdapter()
    {
        IDXGIFactory1? factory = null;
        AdapterInfo? best = null;
        try
        {
            var iid = typeof(IDXGIFactory1).GUID;
            var hr = CreateDXGIFactory1(ref iid, out factory);
            if (hr < 0) Marshal.ThrowExceptionForHR(hr);
            var activeFactory = factory ?? throw new InvalidOperationException("DXGI factory was not created.");
            for (uint index = 0; index < 32; index++)
            {
                IDXGIAdapter1? adapter = null;
                try
                {
                    hr = activeFactory.EnumAdapters1(index, out adapter);
                    if (hr == unchecked((int)0x887A0002)) break;
                    if (hr < 0 || adapter is null) continue;
                    hr = adapter.GetDesc1(out var desc);
                    if (hr < 0 || (desc.Flags & 2) != 0) continue;
                    var name = (desc.Description ?? string.Empty).Trim('\0', ' ');
                    if (string.IsNullOrWhiteSpace(name)) continue;
                    var bytes = desc.DedicatedVideoMemory.ToUInt64();
                    if (best is null || bytes > best.Value.DedicatedBytes) best = new AdapterInfo(name, bytes);
                }
                finally { if (adapter is not null && Marshal.IsComObject(adapter)) Marshal.ReleaseComObject(adapter); }
            }
        }
        finally { if (factory is not null && Marshal.IsComObject(factory)) Marshal.ReleaseComObject(factory); }
        return best;
    }

    private readonly record struct AdapterInfo(string Name, ulong DedicatedBytes);
    private sealed record SystemSnapshot(string Cpu, string Gpu, string Ram, string Display, string Profile, string ShortAdvice, string Advice, double VramGb, double RamGb);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DXGI_ADAPTER_DESC1
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Description;
        public uint VendorId;
        public uint DeviceId;
        public uint SubSysId;
        public uint Revision;
        public UIntPtr DedicatedVideoMemory;
        public UIntPtr DedicatedSystemMemory;
        public UIntPtr SharedSystemMemory;
        public long AdapterLuid;
        public uint Flags;
    }

    [ComImport, Guid("770aae78-f26f-4dba-a829-253c83d1b387"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDXGIFactory1
    {
        [PreserveSig] int SetPrivateData(ref Guid name, uint size, IntPtr data);
        [PreserveSig] int SetPrivateDataInterface(ref Guid name, IntPtr unknown);
        [PreserveSig] int GetPrivateData(ref Guid name, ref uint size, IntPtr data);
        [PreserveSig] int GetParent(ref Guid riid, out IntPtr parent);
        [PreserveSig] int EnumAdapters(uint index, out IntPtr adapter);
        [PreserveSig] int MakeWindowAssociation(IntPtr window, uint flags);
        [PreserveSig] int GetWindowAssociation(out IntPtr window);
        [PreserveSig] int CreateSwapChain(IntPtr device, IntPtr desc, out IntPtr swapChain);
        [PreserveSig] int CreateSoftwareAdapter(IntPtr module, out IntPtr adapter);
        [PreserveSig] int EnumAdapters1(uint index, out IDXGIAdapter1 adapter);
        [PreserveSig] int IsCurrent();
    }

    [ComImport, Guid("29038f61-3839-4626-91fd-086879011a05"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDXGIAdapter1
    {
        [PreserveSig] int SetPrivateData(ref Guid name, uint size, IntPtr data);
        [PreserveSig] int SetPrivateDataInterface(ref Guid name, IntPtr unknown);
        [PreserveSig] int GetPrivateData(ref Guid name, ref uint size, IntPtr data);
        [PreserveSig] int GetParent(ref Guid riid, out IntPtr parent);
        [PreserveSig] int EnumOutputs(uint index, out IntPtr output);
        [PreserveSig] int GetDesc(out IntPtr desc);
        [PreserveSig] int CheckInterfaceSupport(ref Guid interfaceName, out long version);
        [PreserveSig] int GetDesc1(out DXGI_ADAPTER_DESC1 desc);
    }

    [DllImport("dxgi.dll", ExactSpelling = true)]
    private static extern int CreateDXGIFactory1(ref Guid riid, out IDXGIFactory1 factory);

    private static void WriteStaticLog(string message)
    {
        try
        {
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ARMY", "logs");
            Directory.CreateDirectory(dir);
            File.AppendAllText(Path.Combine(dir, "army.log"), $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {message}{Environment.NewLine}");
        }
        catch { }
    }

    private void LoadSettings()
    {
        try
        {
            Directory.CreateDirectory(_dataDirectory);
            if (File.Exists(SettingsFile)) _settings = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(SettingsFile)) ?? new();
            if (string.IsNullOrWhiteSpace(_settings.GameDirectory) && !string.IsNullOrWhiteSpace(_settings.GameExecutable))
                _settings.GameDirectory = Path.GetDirectoryName(_settings.GameExecutable);
            if (string.IsNullOrWhiteSpace(_settings.SaveDirectory)) _settings.SaveDirectory = Path.Combine(_dataDirectory, "Saves");
            Directory.CreateDirectory(_settings.SaveDirectory);
        }
        catch (Exception ex) { WriteLog("Settings load failed: " + ex.Message); }
    }

    private void SaveSettings()
    {
        try { Directory.CreateDirectory(_dataDirectory); File.WriteAllText(SettingsFile, JsonSerializer.Serialize(_settings, new JsonSerializerOptions { WriteIndented = true })); }
        catch (Exception ex) { MessageBox.Show("Не удалось сохранить настройки: " + ex.Message, "ARMY", MessageBoxButton.OK, MessageBoxImage.Error); }
        RefreshPaths();
    }

    private void RefreshPaths()
    {
        GamePathText.Text = string.IsNullOrWhiteSpace(_settings.GameDirectory) ? "Папка игры не выбрана" : _settings.GameDirectory;
        SettingsGamePath.Text = string.IsNullOrWhiteSpace(_settings.GameDirectory) ? "Не выбрана" : _settings.GameDirectory;
        SettingsSavePath.Text = string.IsNullOrWhiteSpace(_settings.SaveDirectory) ? "Не выбрана" : _settings.SaveDirectory;
        RefreshSaveProfiles();
        var activeSaves = GetActiveProfileSavesDirectory();
        SavePathText.Text = "Активный профиль: " + _settings.ActiveSaveProfile + Environment.NewLine + activeSaves;
    }

    private string SaveProfilesRoot => Path.Combine(
        string.IsNullOrWhiteSpace(_settings.SaveDirectory) ? Path.Combine(_dataDirectory, "Saves") : _settings.SaveDirectory,
        "Profiles");

    private string GetActiveProfileDataDirectory()
    {
        var safeName = Regex.Replace(_settings.ActiveSaveProfile ?? "Основное", @"[^\p{L}\p{N} _.-]", "_").Trim();
        if (string.IsNullOrWhiteSpace(safeName)) safeName = "Основное";
        return Path.Combine(SaveProfilesRoot, safeName, "data");
    }

    private string GetActiveProfileSavesDirectory() =>
        Path.Combine(GetActiveProfileDataDirectory(), "7952987A", "saves");

    private void RefreshSaveProfiles()
    {
        if (SaveProfileBox is null) return;
        Directory.CreateDirectory(SaveProfilesRoot);
        var profiles = Directory.Exists(SaveProfilesRoot)
            ? Directory.GetDirectories(SaveProfilesRoot).Select(Path.GetFileName).Where(name => !string.IsNullOrWhiteSpace(name)).Cast<string>().OrderBy(name => name).ToList()
            : new List<string>();
        if (profiles.Count == 0) profiles.Add("Основное");
        if (!profiles.Contains(_settings.ActiveSaveProfile, StringComparer.OrdinalIgnoreCase))
            _settings.ActiveSaveProfile = profiles[0];
        SaveProfileBox.Items.Clear();
        foreach (var profile in profiles) SaveProfileBox.Items.Add(profile);
        SaveProfileBox.SelectedItem = _settings.ActiveSaveProfile;
    }

    private static void CopyDirectoryContents(string source, string destination)
    {
        Directory.CreateDirectory(destination);
        foreach (var directory in Directory.EnumerateDirectories(source, "*", SearchOption.AllDirectories))
            Directory.CreateDirectory(Path.Combine(destination, Path.GetRelativePath(source, directory)));
        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(destination, Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target, true);
        }
    }

    private void BackupDirectory(string source, string label)
    {
        if (!Directory.Exists(source) || !Directory.EnumerateFileSystemEntries(source).Any()) return;
        var backup = Path.Combine(_dataDirectory, "backups", label + "-" + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff"));
        CopyDirectoryContents(source, backup);
        WriteLog("Save profile backup created: " + backup);
    }

    private void SelectGame_Click(object sender, RoutedEventArgs e)
    {
        using var dialog = new Forms.FolderBrowserDialog { Description = "Выбери папку с игровыми файлами", UseDescriptionForTitle = true, ShowNewFolderButton = false };
        if (!string.IsNullOrWhiteSpace(_settings.GameDirectory) && Directory.Exists(_settings.GameDirectory)) dialog.SelectedPath = _settings.GameDirectory;
        if (dialog.ShowDialog() != Forms.DialogResult.OK) return;
        _settings.GameDirectory = dialog.SelectedPath;
        SaveSettings();
        GameStatusText.Text = "Папка игры сохранена. ARMY сам установит и откроет игровую среду — выбирать EXE не нужно.";
        WriteLog("Game directory selected: " + _settings.GameDirectory);
    }

    private string? FindRuntimeFile(string fileName)
    {
        if (!Directory.Exists(RuntimeRoot)) return null;
        try { return Directory.EnumerateFiles(RuntimeRoot, fileName, SearchOption.AllDirectories).FirstOrDefault(); }
        catch { return null; }
    }

    private async Task<string> EnsureRuntimeInstalledAsync()
    {
        var launcher = FindRuntimeFile("vodka-continued-launcher.exe");
        var cli = FindRuntimeFile("vodka-continued.exe");
        if (launcher is not null && cli is not null)
        {
            var existingDirectory = Path.GetDirectoryName(cli)!;
            if (!string.Equals(Path.GetDirectoryName(launcher), existingDirectory, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Файлы среды запуска находятся в разных каталогах. Переустанови игровую среду.");
            await EnsureRuntimeDependenciesAsync(existingDirectory);
            return existingDirectory;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(RuntimeRoot)!);
        var downloadDirectory = Path.Combine(_dataDirectory, "Downloads");
        Directory.CreateDirectory(downloadDirectory);
        var zipPath = Path.Combine(downloadDirectory, "vodka-continued-" + RuntimeVersion + ".zip");
        var staging = RuntimeRoot + ".staging";
        if (Directory.Exists(staging)) Directory.Delete(staging, true);

        ShaderStatusText.Text = "Загружаем компоненты запуска…";
        GameStatusText.Text = "Загрузка игровой среды " + RuntimeVersion + "…";
        InstallRuntimeButton.IsEnabled = false;
        PlayButton.IsEnabled = false;
        try
        {
            var checksums = await RuntimeHttp.GetStringAsync(RuntimeChecksumsUrl);
            var expected = FindExpectedSha256(checksums, "vodka-continued-win64.zip");
            if (string.IsNullOrWhiteSpace(expected))
                throw new InvalidDataException("В официальном файле SHA256SUMS.txt не найден хеш архива.");

            using (var response = await RuntimeHttp.GetAsync(RuntimeZipUrl, HttpCompletionOption.ResponseHeadersRead))
            {
                response.EnsureSuccessStatusCode();
                if (response.Content.Headers.ContentLength is long length && (length <= 0 || length > 500L * 1024 * 1024))
                    throw new InvalidDataException("Неожиданный размер архива игровой среды.");
                await using var input = await response.Content.ReadAsStreamAsync();
                await using var output = File.Create(zipPath);
                await input.CopyToAsync(output);
            }

            ShaderStatusText.Text = "Проверяем SHA-256 загруженного архива…";
            await using (var stream = File.OpenRead(zipPath))
            {
                var actual = Convert.ToHexString(await SHA256.HashDataAsync(stream)).ToLowerInvariant();
                if (!CryptographicOperations.FixedTimeEquals(
                    Convert.FromHexString(actual), Convert.FromHexString(expected)))
                    throw new InvalidDataException("Контрольная сумма архива не совпала. Архив не будет распакован.");
            }

            ShaderStatusText.Text = "Устанавливаем компоненты запуска…";
            Directory.CreateDirectory(staging);
            ZipFile.ExtractToDirectory(zipPath, staging, true);
            var extractedLauncher = Directory.EnumerateFiles(staging, "vodka-continued-launcher.exe", SearchOption.AllDirectories).FirstOrDefault();
            var extractedCli = Directory.EnumerateFiles(staging, "vodka-continued.exe", SearchOption.AllDirectories).FirstOrDefault();
            if (extractedLauncher is null || extractedCli is null)
                throw new InvalidDataException("В архиве отсутствуют ожидаемые файлы игровой среды.");

            if (Directory.Exists(RuntimeRoot)) Directory.Delete(RuntimeRoot, true);
            Directory.Move(staging, RuntimeRoot);
            File.Delete(zipPath);
            var installedLauncher = FindRuntimeFile("vodka-continued-launcher.exe");
            if (installedLauncher is null) throw new FileNotFoundException("Не найден установленный лаунчер среды.");
            var installedDirectory = Path.GetDirectoryName(installedLauncher)!;
            await EnsureRuntimeDependenciesAsync(installedDirectory);
            _settings.RuntimeDirectory = installedDirectory;
            SaveSettings();
            SidebarRuntimeText.Text = "Компоненты запуска установлены";
            WriteLog("Installed verified runtime " + RuntimeVersion + " from official release.");
            return Path.GetDirectoryName(installedLauncher)!;
        }
        catch
        {
            if (Directory.Exists(staging)) Directory.Delete(staging, true);
            throw;
        }
        finally
        {
            InstallRuntimeButton.IsEnabled = true;
            PlayButton.IsEnabled = true;
        }
    }

    private async Task EnsureRuntimeDependenciesAsync(string runtimeDirectory)
    {
        // D3D12 and DLSS are the core graphics dependencies. Other upscalers,
        // frame-generation helpers and input libraries are optional: their
        // download must never make the whole runtime unusable.
        const string d3d12Sha256 = "70A6D47D335B4A15180544C01A35B84474522A369DC582D85FE057313A3AEAA0";
        const string dlssSha256 = "D00B5B0AB29C3CA101B70C3A5ECB3A01B7EF33766A3383A28A18623083E6123E";
        var d3d12Path = Path.Combine(runtimeDirectory, "D3D12", "D3D12Core.dll");
        var dlssPath = Path.Combine(runtimeDirectory, "dlss", "nvngx_dlss.dll");
        var runtimeMarker = Path.Combine(runtimeDirectory, ".army-runtimes-ready");
        var optionalAttemptMarker = Path.Combine(runtimeDirectory, ".army-optional-runtimes-attempted");

        var d3d12Ready = await HasExpectedSha256Async(d3d12Path, d3d12Sha256);
        var dlssReady = await HasExpectedSha256Async(dlssPath, dlssSha256);
        var shaderFiles = GetShaderFiles(runtimeDirectory);
        var shadersReady = shaderFiles.Length > 0;
        var script = Path.Combine(runtimeDirectory, "scripts", "get-runtimes.ps1");

        if (!d3d12Ready || !dlssReady)
        {
            if (!File.Exists(script))
                throw new FileNotFoundException("В пакете среды отсутствует официальный скрипт установки графических компонентов.", script);

            ShaderStatusText.Text = "Устанавливаем основные графические компоненты (DirectX 12 и DLSS)…";
            GameStatusText.Text = "Проверяем и устанавливаем обязательные графические библиотеки…";
            await RunRuntimeComponentInstallerAsync(script, runtimeDirectory, new[] { "D3D12", "DLSS" });
        }

        // Shaders are bundled in the checksum-verified runtime archive. They
        // are not a separate component accepted by get-runtimes.ps1.
        if (!shadersReady)
            throw new InvalidDataException("В архиве среды отсутствуют файлы заменённых шейдеров (shaders\\replace). Переустанови архив runtime.");

        d3d12Ready = await HasExpectedSha256Async(d3d12Path, d3d12Sha256);
        dlssReady = await HasExpectedSha256Async(dlssPath, dlssSha256);
        if (!d3d12Ready || !dlssReady)
        {
            var failed = new List<string>();
            if (!d3d12Ready) failed.Add("Direct3D 12 (D3D12Core.dll: SHA-256 не совпал)");
            if (!dlssReady) failed.Add("DLSS (nvngx_dlss.dll: SHA-256 не совпал)");
            throw new InvalidDataException("Не удалось проверить обязательные графические компоненты: " + string.Join(", ", failed));
        }

        var optionalComponents = GraphicsComponentCatalog.Optional
            .Select(component => (
                Name: component.DisplayName,
                InstallerName: component.Id switch
                {
                    "mfg" => "MFG",
                    "streamline" => "Streamline",
                    "fsr" => "FSR",
                    "xess" => "XeSS",
                    "sdl3" => "SDL3",
                    _ => component.Id
                },
                Path: Path.Combine(runtimeDirectory, component.RelativePath)))
            .ToArray();

        var optionalWarnings = new List<string>();
        if (!File.Exists(optionalAttemptMarker) && File.Exists(script))
        {
            foreach (var component in optionalComponents)
            {
                if (File.Exists(component.Path)) continue;
                try
                {
                    ShaderStatusText.Text = "Устанавливаем дополнительный компонент: " + component.Name + "…";
                    await RunRuntimeComponentInstallerAsync(script, runtimeDirectory, new[] { component.InstallerName });
                }
                catch (Exception ex)
                {
                    optionalWarnings.Add(component.Name);
                    WriteLog("Optional graphics component " + component.Name + " was not installed: " + ex);
                }
            }
            File.WriteAllText(optionalAttemptMarker, DateTimeOffset.UtcNow.ToString("O"));
        }

        var missingOptional = optionalComponents
            .Where(component => !File.Exists(component.Path))
            .Select(component => component.Name)
            .ToArray();

        File.WriteAllText(runtimeMarker, "Verified core: Direct3D 12 and DLSS. Optional components are reported separately.");
        SidebarRuntimeText.Text = missingOptional.Length == 0
            ? "Графические компоненты проверены"
            : "Основная графика готова · дополнительные модули частично отсутствуют";
        ShaderStatusText.Text = missingOptional.Length == 0
            ? $"Проверено: DirectX 12, DLSS и шейдеры ({shaderFiles.Length} файлов)."
            : "Основные компоненты готовы. Дополнительные модули не установлены: " + string.Join(", ", missingOptional) +
              ". Основной запуск не блокируется.";
        WriteLog("Graphics core verified: D3D12 SHA-256, DLSS SHA-256, replacement shaders (" +
            shaderFiles.Length + " files). Optional components missing: " +
            (missingOptional.Length == 0 ? "none" : string.Join(", ", missingOptional)) +
            (optionalWarnings.Count == 0 ? string.Empty : ". Installer warnings: " + string.Join(", ", optionalWarnings)));
    }

    private static string[] GetShaderFiles(string runtimeDirectory)
    {
        var shaderDirectory = GetShaderReplacementDirectory(runtimeDirectory);
        return shaderDirectory is null
            ? Array.Empty<string>()
            : Directory.EnumerateFiles(shaderDirectory, "*", SearchOption.AllDirectories).ToArray();
    }

    private async Task RunRuntimeComponentInstallerAsync(string script, string runtimeDirectory, IReadOnlyCollection<string> components)
    {
        static string QuotePowerShell(string value) => "'" + value.Replace("'", "''") + "'";
        var componentList = "@(" + string.Join(",", components.Select(component => QuotePowerShell(component))) + ")";
        var command = "& " + QuotePowerShell(script) + " -Components " + componentList +
            " -Destination " + QuotePowerShell(runtimeDirectory);
        var encodedCommand = Convert.ToBase64String(Encoding.Unicode.GetBytes(command));
        var startInfo = new ProcessStartInfo("powershell.exe")
        {
            WorkingDirectory = runtimeDirectory,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        startInfo.ArgumentList.Add("-NoProfile");
        startInfo.ArgumentList.Add("-NonInteractive");
        startInfo.ArgumentList.Add("-ExecutionPolicy");
        startInfo.ArgumentList.Add("Bypass");
        startInfo.ArgumentList.Add("-EncodedCommand");
        startInfo.ArgumentList.Add(encodedCommand);

        using var process = new Process { StartInfo = startInfo };
        if (!process.Start())
            throw new InvalidOperationException("Не удалось запустить официальный установщик графических компонентов.");
        var stdoutTask = process.StandardOutput.ReadToEndAsync();
        var stderrTask = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        var stdout = await stdoutTask;
        var stderr = await stderrTask;
        WriteLog("Runtime component installer [" + string.Join(", ", components) + "] output:" +
            Environment.NewLine + stdout + Environment.NewLine + stderr);
        if (process.ExitCode != 0)
        {
            var details = (stderr + Environment.NewLine + stdout).Trim();
            if (details.Length > 6000) details = details[^6000..];
            throw new InvalidOperationException("Установщик компонентов " + string.Join(", ", components) +
                " завершился с кодом " + process.ExitCode + "." +
                (string.IsNullOrWhiteSpace(details) ? string.Empty : Environment.NewLine + details));
        }
    }

    private static async Task<bool> HasExpectedSha256Async(string path, string expectedSha256)
    {
        if (!File.Exists(path)) return false;
        await using var stream = File.OpenRead(path);
        var actual = Convert.ToHexString(await SHA256.HashDataAsync(stream));
        return CryptographicOperations.FixedTimeEquals(
            Convert.FromHexString(actual), Convert.FromHexString(expectedSha256));
    }

    private static string? GetShaderReplacementDirectory(string runtimeDirectory)
    {
        var candidates = new[]
        {
            Path.Combine(runtimeDirectory, "shaders", "replace"),
            Path.Combine(runtimeDirectory, "shader-replace")
        };
        return candidates.FirstOrDefault(path => Directory.Exists(path));
    }

    // Resolve a known game entry point without requiring one hard-coded filename.
    // Never launch an arbitrary helper/updater executable found in the selected folder.
    private static string? ResolveRuntimeGameExecutable(string selectedDirectory) =>
        GameInstallationInspector.FindExecutable(selectedDirectory);

    private void ConfigureRuntimeEnvironment(ProcessStartInfo startInfo, string runtimeDirectory)
    {
        // Only pass switches documented by the installed runtime.
        // Graphics libraries are discovered from their standard runtime folders;
        // unsupported path, resolution and frame-rate environment variables are omitted.
        if (!_settings.AliasShare) startInfo.Environment["LARP_ALIAS_SHARE"] = "0";
        if (!_settings.TrimEmptyPages) startInfo.Environment["LARP_TRIM_EMPTY_PAGES"] = "0";
        if (_settings.LogHitchDetail) startInfo.Environment["LARP_LOG_HITCH_DETAIL"] = "1";
        if (_settings.LogThreadCpu) startInfo.Environment["LARP_LOG_THREAD_CPU"] = "1";
        if (_settings.ComputeRun > 0) startInfo.Environment["LARP_COMPUTE_RUN"] = _settings.ComputeRun.ToString();
        foreach (var pair in _settings.CustomEnvironment)
        {
            if (string.Equals(pair.Key, "LARP_FIRST_PERSON", StringComparison.OrdinalIgnoreCase)) continue;
            startInfo.Environment[pair.Key] = pair.Value;
        }

        // Vodka/LARP reads this documented data-root override. Each ARMY profile
        // therefore has its own 7952987A/saves and storage directories.
        var profileData = GetActiveProfileDataDirectory();
        Directory.CreateDirectory(profileData);
        startInfo.Environment["LARP_DATA_DIR"] = profileData;
    }

    private void UpdateFirstPersonFovLabel()
    {
        if (FirstPersonFovText is not null)
            FirstPersonFovText.Text = ((int)Math.Round(FirstPersonFovSlider.Value)).ToString() + "°";
    }

    private void FirstPersonFovSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (FirstPersonFovText is not null)
            FirstPersonFovText.Text = ((int)Math.Round(e.NewValue)).ToString() + "°";
    }

    private void ConfigureRuntimeCameraSettings()
    {
        var dataRoot = GetActiveProfileDataDirectory();
        var titleData = Path.Combine(dataRoot, "7952987A");
        Directory.CreateDirectory(titleData);
        var settingsPath = Path.Combine(titleData, "settings.ini");
        var original = File.Exists(settingsPath) ? File.ReadAllLines(settingsPath).ToList() : new List<string>();
        var lines = new List<string>(original);

        var firstPersonValue = _settings.FirstPersonMode switch
        {
            "on" => "on",
            "off" => "off",
            _ => "default"
        };
        var fovValue = Math.Clamp(_settings.FirstPersonFov, 70, 120).ToString(System.Globalization.CultureInfo.InvariantCulture);
        var sectionStart = lines.FindIndex(line =>
        {
            var value = line.Trim();
            return value.StartsWith("[", StringComparison.Ordinal) &&
                   value.EndsWith("]", StringComparison.Ordinal) &&
                   string.Equals(value[1..^1].Trim(), "picture", StringComparison.OrdinalIgnoreCase);
        });

        if (sectionStart < 0)
        {
            if (lines.Count > 0 && !string.IsNullOrWhiteSpace(lines[^1])) lines.Add(string.Empty);
            lines.Add("[picture]");
            sectionStart = lines.Count - 1;
        }

        var sectionEnd = lines.FindIndex(sectionStart + 1, line =>
        {
            var value = line.Trim();
            return value.StartsWith("[", StringComparison.Ordinal) && value.EndsWith("]", StringComparison.Ordinal);
        });
        if (sectionEnd < 0) sectionEnd = lines.Count;

        void SetIniValue(string key, string value)
        {
            var found = false;
            for (var index = sectionStart + 1; index < sectionEnd; index++)
            {
                var trimmed = lines[index].TrimStart();
                var equals = trimmed.IndexOf('=');
                if (equals <= 0 || !string.Equals(trimmed[..equals].Trim(), key, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (!found)
                {
                    lines[index] = key + " = " + value;
                    found = true;
                }
                else
                {
                    lines.RemoveAt(index);
                    index--;
                    sectionEnd--;
                }
            }
            if (!found)
            {
                lines.Insert(sectionEnd, key + " = " + value);
                sectionEnd++;
            }
        }

        SetIniValue("first_person", firstPersonValue);
        SetIniValue("first_person_fov", fovValue);

        var updated = string.Join(Environment.NewLine, lines) + Environment.NewLine;
        var previous = string.Join(Environment.NewLine, original) + (original.Count > 0 ? Environment.NewLine : string.Empty);
        if (!string.Equals(previous, updated, StringComparison.Ordinal))
        {
            if (File.Exists(settingsPath))
            {
                var backupPath = settingsPath + ".army-backup";
                if (!File.Exists(backupPath)) File.Copy(settingsPath, backupPath);
            }
            var temporaryPath = settingsPath + ".army-tmp";
            File.WriteAllText(temporaryPath, updated, new System.Text.UTF8Encoding(false));
            File.Move(temporaryPath, settingsPath, true);
            WriteLog("Applied camera settings to active profile: first_person=" + firstPersonValue +
                     ", first_person_fov=" + fovValue + ", file=" + settingsPath);
        }
    }

    private void ConfigureRuntimeGamePath(string runtimeDirectory, string gameDirectory)
    {
        // Keep this runtime installation self-contained so its config and cache
        // stay under ARMY rather than changing another VODKA installation.
        var portableMarker = Path.Combine(runtimeDirectory, "vodka-portable.txt");
        if (!File.Exists(portableMarker)) File.WriteAllText(portableMarker, string.Empty);

        var configPath = Path.Combine(runtimeDirectory, "launcher-config.json");
        JsonObject config;
        if (File.Exists(configPath))
        {
            try { config = JsonNode.Parse(File.ReadAllText(configPath)) as JsonObject ?? new JsonObject(); }
            catch
            {
                var backup = configPath + ".backup-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
                File.Copy(configPath, backup, true);
                config = new JsonObject();
            }
        }
        else config = new JsonObject();

        var paths = config["paths"] as JsonObject;
        if (paths is null)
        {
            paths = new JsonObject();
            config["paths"] = paths;
        }
        var normalized = Path.GetFullPath(gameDirectory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (!string.Equals(paths["gameDir"]?.ToString(), normalized, StringComparison.OrdinalIgnoreCase))
        {
            paths["gameDir"] = normalized;
            File.WriteAllText(configPath, config.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
            WriteLog("Configured runtime game directory: " + normalized);
        }
    }

    private static string FindExpectedSha256(string checksums, string fileName)
    {
        foreach (var line in checksums.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var match = Regex.Match(line, @"^\s*([0-9a-fA-F]{64})\s+\*?" + Regex.Escape(fileName) + @"\s*$");
            if (match.Success) return match.Groups[1].Value.ToLowerInvariant();
        }
        return string.Empty;
    }

    private async void InstallRuntime_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            // A manual install request is also the user's retry action for optional
            // graphics components that may have failed because of a temporary network issue.
            var installedCli = FindRuntimeFile("vodka-continued.exe");
            if (installedCli is not null)
            {
                var optionalAttemptMarker = Path.Combine(Path.GetDirectoryName(installedCli)!, ".army-optional-runtimes-attempted");
                if (File.Exists(optionalAttemptMarker)) File.Delete(optionalAttemptMarker);
            }
            var folder = await EnsureRuntimeInstalledAsync();
            GameStatusText.Text = "Компоненты запуска ARMY установлены и готовы.";
            ShaderStatusText.Text = "Можно подготовить шейдеры или запускать игру прямо из ARMY.";
            StatusText.Text = "Игровая среда проверена по SHA-256.";
            WriteLog("Runtime install/check completed: " + folder);
        }
        catch (Exception ex)
        {
            GameStatusText.Text = "Не удалось установить компоненты запуска.";
            ShaderStatusText.Text = ex.Message;
            MessageBox.Show("Не удалось установить компоненты запуска. Проверь подключение к интернету и попробуй ещё раз.\n\n" + ex.Message,
                "ARMY", MessageBoxButton.OK, MessageBoxImage.Error);
            WriteLog("Runtime install failed: " + ex);
        }
    }

    private async void Play_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_settings.GameDirectory) || !Directory.Exists(_settings.GameDirectory))
        {
            MessageBox.Show("Сначала выбери папку игры.", "ARMY", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        try
        {
            var installation = _armyCore.InspectInstallation(_settings.GameDirectory);
            if (!installation.IsValid || installation.ExecutablePath is null)
                throw new InvalidDataException(string.Join(Environment.NewLine, installation.Errors));
            var gameExe = installation.ExecutablePath;
            if (IsProcessRunning(Path.GetFileNameWithoutExtension(gameExe)))
                throw new InvalidOperationException("Этот игровой процесс уже запущен. Закрой его перед новым запуском из ARMY.");

            GameStatusText.Text = "Проверяем игровые файлы…";
            var runtimeDirectory = await EnsureRuntimeInstalledAsync();
            ConfigureRuntimeGamePath(runtimeDirectory, Path.GetDirectoryName(gameExe)!);
            ConfigureRuntimeCameraSettings();
            var launchPlan = _armyCore.CreateLaunchPlan(
                _settings.GameDirectory,
                _consoleProfile,
                runtimeDirectory);
            var startInfo = new ProcessStartInfo(launchPlan.RuntimeExecutable)
            {
                WorkingDirectory = launchPlan.WorkingDirectory,
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden
            };
            ConfigureRuntimeEnvironment(startInfo, runtimeDirectory);
            foreach (var argument in launchPlan.Arguments)
                startInfo.ArgumentList.Add(argument);
            if (_settings.StreamBudgetMb > 0)
            {
                startInfo.ArgumentList.Add("--stream-budget");
                startInfo.ArgumentList.Add(_settings.StreamBudgetMb.ToString());
            }
            if (_settings.CardBudgetMb > 0)
            {
                startInfo.ArgumentList.Add("--card-budget");
                startInfo.ArgumentList.Add(_settings.CardBudgetMb.ToString());
            }
            using var runtimeProcess = Process.Start(startInfo)
                ?? throw new InvalidOperationException("Среда запуска не создала процесс.");
            _launchedGameProcessName = Path.GetFileNameWithoutExtension(gameExe);
            _runtimeProcessId = runtimeProcess.Id;
            _trackedGameProcessIds.Clear();
            _trackedGameProcessIds.Add(runtimeProcess.Id);
            _gameWasDetected = false;
            ExitGameButton.IsEnabled = true;
            GameSessionStatusText.Text = "Среда запуска активна · ожидаем игровой процесс…";
            StartGameWatch();
            WindowState = WindowState.Minimized;
            GameStatusText.Text = "Игра запускается. ARMY свёрнут; открой его через панель задач для управления сессией. Профиль: " + _consoleProfile.ToUpperInvariant() + ".";
            ShaderStatusText.Text = "Во время игры среда будет дополнительно собирать шейдеры, которые понадобятся впервые.";
            WriteLog("Game launch planned by ARMY Core through " + launchPlan.Backend.DisplayName +
                ": " + launchPlan.RuntimeExecutable + " " + string.Join(" ", launchPlan.Arguments));
        }
        catch (Exception ex)
        {
            GameStatusText.Text = "Не удалось запустить игру.";
            MessageBox.Show("Ошибка запуска: " + ex.Message, "ARMY", MessageBoxButton.OK, MessageBoxImage.Error);
            WriteLog("Runtime launch failed: " + ex);
        }
    }


    private void StartGameWatch()
    {
        _gameWatchTimer?.Stop();
        _gameWatchTimer = new System.Windows.Threading.DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(1)
        };
        _gameWatchTimer.Tick += (_, _) =>
        {
            if (string.IsNullOrWhiteSpace(_launchedGameProcessName)) return;

            // Keep the runtime PID and discover its child process tree. Some
            // launchers hand the game off to a child process and then exit.
            try
            {
                var parentByProcessId = new Dictionary<int, int>();
                using (var searcher = new ManagementObjectSearcher(
                    "SELECT ProcessId, ParentProcessId FROM Win32_Process"))
                using (var results = searcher.Get())
                {
                    foreach (ManagementObject item in results)
                    {
                        try
                        {
                            var pid = Convert.ToInt32(item["ProcessId"]);
                            var parent = Convert.ToInt32(item["ParentProcessId"]);
                            parentByProcessId[pid] = parent;
                        }
                        catch { }
                    }
                }

                var known = new HashSet<int>(_trackedGameProcessIds);
                if (_runtimeProcessId is int rootPid) known.Add(rootPid);
                var changed = true;
                while (changed)
                {
                    changed = false;
                    foreach (var pair in parentByProcessId)
                    {
                        if (known.Contains(pair.Value) && known.Add(pair.Key))
                            changed = true;
                    }
                }
                foreach (var pid in known) _trackedGameProcessIds.Add(pid);
            }
            catch (Exception ex)
            {
                WriteLog("Could not inspect runtime process tree: " + ex.Message);
            }

            var gameFound = false;
            foreach (var process in Process.GetProcessesByName(_launchedGameProcessName))
            {
                using (process)
                {
                    try
                    {
                        if (!process.HasExited)
                        {
                            _trackedGameProcessIds.Add(process.Id);
                            gameFound = true;
                        }
                    }
                    catch (InvalidOperationException) { }
                }
            }
            if (gameFound) _gameWasDetected = true;

            foreach (var processId in _trackedGameProcessIds.ToArray())
            {
                try
                {
                    using var process = Process.GetProcessById(processId);
                    if (process.HasExited) _trackedGameProcessIds.Remove(processId);
                }
                catch (ArgumentException) { _trackedGameProcessIds.Remove(processId); }
                catch (InvalidOperationException) { _trackedGameProcessIds.Remove(processId); }
                catch (System.ComponentModel.Win32Exception) { _trackedGameProcessIds.Remove(processId); }
            }

            if (_trackedGameProcessIds.Count > 0)
            {
                ExitGameButton.IsEnabled = true;
                GameSessionStatusText.Text = _gameWasDetected
                    ? "Игра запущена · " + _launchedGameProcessName
                    : "Среда запуска активна · ожидаем игровой процесс…";
                return;
            }

            _gameWatchTimer?.Stop();
            _launchedGameProcessName = null;
            _runtimeProcessId = null;
            _trackedGameProcessIds.Clear();
            ExitGameButton.IsEnabled = false;
            if (_gameWasDetected)
            {
                GameSessionStatusText.Text = "Игровая сессия завершена.";
                GameStatusText.Text = "Игра закрыта. ARMY готов к следующему запуску.";
            }
            else
            {
                GameSessionStatusText.Text = "Процесс запуска завершился до появления игры.";
                GameStatusText.Text = "Игра не запустилась или игровой процесс сразу завершился.";
            }
            _gameWasDetected = false;
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            Show();
            Activate();
        };
        _gameWatchTimer.Start();
    }

    private void ExitGame_Click(object sender, RoutedEventArgs e)
    {
        if (_trackedGameProcessIds.Count == 0)
        {
            ExitGameButton.IsEnabled = false;
            GameSessionStatusText.Text = "Активная игровая сессия не найдена.";
            return;
        }

        var answer = MessageBox.Show(
            "Закрыть игру и связанные с ней процессы? Несохранённый прогресс может быть потерян.",
            "ARMY · Закрыть игру", MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (answer != MessageBoxResult.Yes) return;

        var stopped = 0;
        foreach (var processId in _trackedGameProcessIds.ToArray())
        {
            try
            {
                using var process = Process.GetProcessById(processId);
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                    stopped++;
                }
            }
            catch (ArgumentException) { }
            catch (InvalidOperationException) { }
            catch (System.ComponentModel.Win32Exception ex)
            {
                WriteLog("Could not close process " + processId + ": " + ex.Message);
            }
            catch (Exception ex)
            {
                WriteLog("Could not close tracked process " + processId + ": " + ex.Message);
            }
        }

        GameSessionStatusText.Text = stopped > 0
            ? "Отправлена команда закрытия игры. Проверяем завершение процессов…"
            : "Процессы уже завершаются.";
        ExitGameButton.IsEnabled = false;
        _gameWatchTimer?.Start();
    }

    private void RestoreLauncher_Click(object sender, RoutedEventArgs e)
    {
        WindowState = WindowState.Normal;
        Show();
        Activate();
    }

    private async void PrepareShaders_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_settings.GameDirectory) || !Directory.Exists(_settings.GameDirectory))
        {
            MessageBox.Show("Сначала выбери папку игры.", "ARMY", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        try
        {
            var gameExe = ResolveRuntimeGameExecutable(_settings.GameDirectory);
            if (gameExe is null)
                throw new FileNotFoundException("Не найден поддерживаемый файл запуска игры. Для подготовки шейдеров нужна распакованная совместимая сборка, а не только архивы или отдельные ресурсы.");
            var gameDirectory = Path.GetDirectoryName(gameExe)!;
            var runtimeDirectory = await EnsureRuntimeInstalledAsync();
            ConfigureRuntimeGamePath(runtimeDirectory, gameDirectory);
            var cli = Path.Combine(runtimeDirectory, "vodka-continued.exe");
            if (!File.Exists(cli)) throw new FileNotFoundException("Компонент подготовки шейдеров не найден.", cli);

            ShaderStatusText.Text = "Подготавливаем шейдеры в режиме " + _shaderPrepareMode.ToUpperInvariant() + ". Это может занять время…";
            StatusText.Text = "Идёт предварительная подготовка шейдеров…";
            var startInfo = new ProcessStartInfo(cli)
            {
                WorkingDirectory = runtimeDirectory,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            ConfigureRuntimeEnvironment(startInfo, runtimeDirectory);
            startInfo.ArgumentList.Add("prepare-shaders");
            startInfo.ArgumentList.Add(gameDirectory);
            startInfo.ArgumentList.Add("--console");
            startInfo.ArgumentList.Add(_consoleProfile);
            startInfo.ArgumentList.Add("--prepare-mode");
            startInfo.ArgumentList.Add(_shaderPrepareMode);

            using var process = new Process { StartInfo = startInfo };
            if (!process.Start()) throw new InvalidOperationException("Не удалось запустить подготовку шейдеров.");
            var stdoutTask = process.StandardOutput.ReadToEndAsync();
            var stderrTask = process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync();
            var stdout = await stdoutTask;
            var stderr = await stderrTask;
            if (process.ExitCode != 0)
                throw new InvalidOperationException("Подготовка шейдеров завершилась с кодом " + process.ExitCode + ".\n" + stderr + "\n" + stdout);

            ShaderStatusText.Text = "Предварительная подготовка завершена (" + _shaderPrepareMode.ToUpperInvariant() + "). При первом запуске и во время игры среда дополнительно соберёт шейдеры, которые потребуются динамически.";
            StatusText.Text = "Шейдеры предварительно подготовлены.";
            WriteLog("Shader preparation completed successfully (" + _shaderPrepareMode + "). " + stdout);
            MessageBox.Show("Предварительная подготовка шейдеров завершена. Оставшиеся шейдеры будут собираться по мере необходимости во время игры.",
                "ARMY", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            ShaderStatusText.Text = "Не удалось подготовить шейдеры: " + ex.Message;
            StatusText.Text = "Подготовка шейдеров не завершена.";
            MessageBox.Show("Не удалось подготовить шейдеры.\n\n" + ex.Message, "ARMY", MessageBoxButton.OK, MessageBoxImage.Error);
            WriteLog("Shader preparation failed: " + ex);
        }
    }

    private void ApplyMemoryPreset_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not System.Windows.Controls.Button button || button.Tag is null) return;

        // These are conservative runtime budgets, not a promise that an
        // unsupported 4/6 GB GPU can satisfy the runtime's minimum requirements.
        // Keep 1 GB of the selected VRAM tier uncommitted for the driver/display.
        string preset;
        int cardBudgetMb;
        int streamBudgetMb;
        int consoleIndex;
        int shaderIndex;
        switch (button.Tag.ToString())
        {
            case "4":
                preset = "4 GB · экспериментальный профиль";
                cardBudgetMb = 3072;
                streamBudgetMb = 1024;
                consoleIndex = 1;
                shaderIndex = 1;
                MemoryPresetStatusText.Text = "4 GB · экспериментальный лимит: 3072 MB для GPU и 1024 MB для потоковой памяти. Ниже минимального требования runtime 8 GB VRAM — запуск не гарантируется.";
                break;
            case "6":
                preset = "6 GB · экспериментальный профиль";
                cardBudgetMb = 5120;
                streamBudgetMb = 1536;
                consoleIndex = 1;
                shaderIndex = 1;
                MemoryPresetStatusText.Text = "6 GB · экспериментальный лимит: 5120 MB для GPU и 1536 MB для потоковой памяти. Ниже минимального требования runtime 8 GB VRAM — возможны ошибки памяти.";
                break;
            case "8":
                preset = "8 GB · сбалансированный профиль";
                cardBudgetMb = 7168;
                streamBudgetMb = 2048;
                consoleIndex = 1;
                shaderIndex = 2;
                MemoryPresetStatusText.Text = "8 GB · лимит 7168 MB для GPU и 2048 MB для потоковой памяти; оставлен резерв под драйвер и рабочий стол.";
                break;
            case "12":
                preset = "12+ GB · профиль повышенного качества";
                cardBudgetMb = 11264;
                streamBudgetMb = 3072;
                consoleIndex = 2;
                shaderIndex = 3;
                MemoryPresetStatusText.Text = "12+ GB · лимит 11264 MB для GPU и 3072 MB для потоковой памяти. Полная подготовка шейдеров требует достаточного запаса ОЗУ.";
                break;
            default:
                return;
        }

        ConsoleProfileBox.SelectedIndex = consoleIndex;
        ShaderModeBox.SelectedIndex = shaderIndex;
        CardBudgetBox.Text = cardBudgetMb.ToString();
        StreamBudgetBox.Text = streamBudgetMb.ToString();

        _settings.ConsoleProfile = consoleIndex == 2 ? "series-x" : "series-s";
        _settings.ShaderPrepareMode = shaderIndex switch { 1 => "fast", 2 => "balanced", _ => "full" };
        _settings.CardBudgetMb = cardBudgetMb;
        _settings.StreamBudgetMb = streamBudgetMb;
        SaveSettings();
        _consoleProfile = _settings.ConsoleProfile;
        _shaderPrepareMode = _settings.ShaderPrepareMode;

        StatusText.Text = preset + " применён и сохранён. Лимиты передадутся среде при следующем запуске.";
        WriteLog($"VRAM preset applied: {button.Tag}; card={cardBudgetMb} MB; stream={streamBudgetMb} MB; console={_consoleProfile}; shaders={_shaderPrepareMode}");
    }

    private static string NormalizeTheme(string? theme) =>
        theme is "Cyber Blue" or "Sunset" or "Emerald" ? theme : "Violet Night";

    private void ThemeBox_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        if (_changingTheme || !IsLoaded || ThemeBox.SelectedValue is not string selected) return;
        _settings.Theme = NormalizeTheme(selected);
        ApplyTheme(_settings.Theme);
        SaveSettings();
        WriteLog("Theme changed: " + _settings.Theme);
    }

    private void ApplyTheme(string? theme)
    {
        var palette = NormalizeTheme(theme) switch
        {
            "Cyber Blue" => new[] { "#080D14", "#101824", "#172231", "#2B3C52", "#48A7FF", "#172B42", "#B8D7F2", "#EAF4FF", "#8BA7C3", "#172B42", "#315C82", "#1A2A3D", "#315C82", "#223C56", "#48A7FF", "#112B48", "#121D2C", "#101824", "#48A7FF", "#65D9A5", "#B8D7F2" },
            "Sunset" => new[] { "#100B0A", "#1B1210", "#241815", "#493027", "#FF914D", "#3B241B", "#F2D1BF", "#FFF4EC", "#B99A8B", "#382016", "#744326", "#2D1C16", "#744326", "#472A1F", "#FF914D", "#3A2017", "#211613", "#1B1210", "#FF914D", "#65D9A5", "#D8B9A8" },
            "Emerald" => new[] { "#080F0C", "#101B15", "#16251C", "#2A4435", "#48C78E", "#203B2D", "#B9E4CD", "#ECFFF4", "#8EAD9B", "#1D3428", "#35694E", "#1B3025", "#35694E", "#244334", "#48C78E", "#123324", "#14251C", "#101B15", "#48C78E", "#65D9A5", "#B9E4CD" },
            _ => new[] { "#08070D", "#101018", "#151320", "#2B2738", "#9465F5", "#1C1928", "#D0B9FF", "#F7F4FC", "#9A93A8", "#211A31", "#4A376A", "#211C30", "#39314C", "#302544", "#8D68C9", "#2B1850", "#191426", "#101018", "#8B5CF6", "#65D9A5", "#B8B0C8" }
        };
        SetBrushColor("AppBg", palette[0]);
        SetBrushColor("PanelBg", palette[1]);
        SetBrushColor("CardBg", palette[2]);
        SetBrushColor("Line", palette[3]);
        SetBrushColor("Accent", palette[4]);
        SetBrushColor("InputBg", palette[5]);
        SetBrushColor("AccentText", palette[6]);
        SetBrushColor("TextColor", palette[7]);
        SetBrushColor("Muted", palette[8]);
        SetBrushColor("AccentSoft", palette[9]);
        SetBrushColor("AccentBorder", palette[10]);
        SetBrushColor("ButtonBg", palette[11]);
        SetBrushColor("ButtonBorder", palette[12]);
        SetBrushColor("ButtonHover", palette[13]);
        SetBrushColor("ButtonHoverBorder", palette[14]);
        SetColorResource("HeroStartColor", palette[15]);
        SetColorResource("HeroMidColor", palette[16]);
        SetColorResource("HeroEndColor", palette[17]);
        SetBrushColor("HeroGlow", palette[18]);
        SetBrushColor("StatusGood", palette[19]);
        SetBrushColor("MutedLight", palette[20]);
        Background = (System.Windows.Media.Brush)Resources["AppBg"];
        Foreground = (System.Windows.Media.Brush)Resources["TextColor"];
    }

    private void SetBrushColor(string key, string hex)
    {
        var color = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(hex);
        Resources[key] = new System.Windows.Media.SolidColorBrush(color);
    }

    private void SetColorResource(string key, string hex)
    {
        Resources[key] = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(hex);
    }

    private void RefreshSettingsControls()
    {
        if (ConsoleProfileBox is null) return;
        ConsoleProfileBox.SelectedIndex = _settings.ConsoleProfile switch { "series-s" => 1, "series-x" => 2, _ => 0 };
        ShaderModeBox.SelectedIndex = _settings.ShaderPrepareMode switch { "fast" => 1, "balanced" => 2, "full" => 3, _ => 0 };
        StreamBudgetBox.Text = _settings.StreamBudgetMb.ToString();
        CardBudgetBox.Text = _settings.CardBudgetMb.ToString();
        ComputeRunBox.Text = _settings.ComputeRun.ToString();
        FirstPersonModeBox.SelectedIndex = _settings.FirstPersonMode switch { "off" => 1, "on" => 2, _ => 0 };
        FirstPersonFovSlider.Value = Math.Clamp(_settings.FirstPersonFov, 70, 120);
        UpdateFirstPersonFovLabel();
        CustomEnvironmentBox.Text = string.Join(Environment.NewLine, _settings.CustomEnvironment.Select(pair => pair.Key + "=" + pair.Value));
        AliasShareCheck.IsChecked = _settings.AliasShare;
        TrimPagesCheck.IsChecked = _settings.TrimEmptyPages;
        HitchLogCheck.IsChecked = _settings.LogHitchDetail;
        ThreadCpuCheck.IsChecked = _settings.LogThreadCpu;
    }

    private void SaveAdvancedSettings_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            _settings.ConsoleProfile = ConsoleProfileBox.SelectedIndex switch { 1 => "series-s", 2 => "series-x", _ => "auto" };
            _settings.ShaderPrepareMode = ShaderModeBox.SelectedIndex switch { 1 => "fast", 2 => "balanced", 3 => "full", _ => "auto" };
            _settings.StreamBudgetMb = ParseBoundedInt(StreamBudgetBox.Text, 0, 32768, "лимит потоковой видеопамяти");
            _settings.CardBudgetMb = ParseBoundedInt(CardBudgetBox.Text, 0, 32768, "лимит видеопамяти");
            _settings.ComputeRun = ParseBoundedInt(ComputeRunBox.Text, 0, 256, "интервал Compute");
            _settings.FirstPersonMode = FirstPersonModeBox.SelectedIndex switch { 1 => "off", 2 => "on", _ => "default" };
            _settings.FirstPersonFov = (int)Math.Round(FirstPersonFovSlider.Value);
            _settings.AliasShare = AliasShareCheck.IsChecked == true;
            _settings.TrimEmptyPages = TrimPagesCheck.IsChecked == true;
            _settings.LogHitchDetail = HitchLogCheck.IsChecked == true;
            _settings.LogThreadCpu = ThreadCpuCheck.IsChecked == true;
            var customEnvironment = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var line in CustomEnvironmentBox.Text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var separator = line.IndexOf('=');
                if (separator <= 0) throw new InvalidDataException("Переменные среды указываются в формате LARP_NAME=значение.");
                var key = line[..separator].Trim();
                var value = line[(separator + 1)..].Trim();
                if (!Regex.IsMatch(key, @"^LARP_[A-Z0-9_]+$", RegexOptions.IgnoreCase) || value.Length > 512)
                    throw new InvalidDataException("Разрешены только переменные LARP_* и значения до 512 символов.");
                customEnvironment[key] = value;
            }
            // The camera is controlled by the runtime's documented [picture] settings.
            // Keep LARP_FIRST_PERSON out of custom variables so the selected ARMY profile wins.
            customEnvironment.Remove("LARP_FIRST_PERSON");
            _settings.CustomEnvironment = customEnvironment;
            ConfigureRuntimeCameraSettings();
            SaveSettings();
            _consoleProfile = _settings.ConsoleProfile is "series-s" or "series-x" ? _settings.ConsoleProfile : _consoleProfile;
            _shaderPrepareMode = _settings.ShaderPrepareMode is "fast" or "balanced" or "full" ? _settings.ShaderPrepareMode : _shaderPrepareMode;
            StatusText.Text = "Расширенные настройки сохранены.";
            WriteLog("Advanced runtime settings saved.");
            MessageBox.Show("Настройки сохранены. Они будут применены при следующем запуске или подготовке шейдеров.", "ARMY", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex) { MessageBox.Show("Проверь значения настроек: " + ex.Message, "ARMY", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }

    private static int ParseBoundedInt(string? value, int min, int max, string label)
    {
        if (string.IsNullOrWhiteSpace(value)) return 0;
        if (!int.TryParse(value, out var parsed) || parsed < min || parsed > max)
            throw new ArgumentOutOfRangeException(label, $"Укажи число от {min} до {max}.");
        return parsed;
    }

    private void SelectSaves_Click(object sender, RoutedEventArgs e)
    {
        using var dialog = new Forms.FolderBrowserDialog { Description = "Выбери корневую папку ARMY для профилей сохранений", UseDescriptionForTitle = true };
        if (!string.IsNullOrWhiteSpace(_settings.SaveDirectory) && Directory.Exists(_settings.SaveDirectory)) dialog.SelectedPath = _settings.SaveDirectory;
        if (dialog.ShowDialog() != Forms.DialogResult.OK) return;
        _settings.SaveDirectory = dialog.SelectedPath;
        SaveSettings();
        StatusText.Text = "Расположение профилей сохранений изменено.";
        WriteLog("Save profiles root changed: " + _settings.SaveDirectory);
    }

    private void ActivateSaveProfile_Click(object sender, RoutedEventArgs e)
    {
        if (SaveProfileBox.SelectedItem is not string selected) return;
        _settings.ActiveSaveProfile = selected;
        Directory.CreateDirectory(GetActiveProfileSavesDirectory());
        SaveSettings();
        SaveProfileStatusText.Text = "Активен профиль «" + selected + "». Он будет подключён при следующем запуске игры.";
        WriteLog("Active save profile selected: " + selected);
    }

    private void CreateSaveProfile_Click(object sender, RoutedEventArgs e)
    {
        var name = Regex.Replace(SaveProfileNameBox.Text.Trim(), @"[\\/:*?""<>|]", "_");
        if (string.IsNullOrWhiteSpace(name) || name is "." or "..")
        {
            MessageBox.Show("Укажи название профиля.", "ARMY", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var profileDirectory = Path.Combine(SaveProfilesRoot, name);
        if (Directory.Exists(profileDirectory))
        {
            MessageBox.Show("Профиль с таким названием уже существует.", "ARMY", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        Directory.CreateDirectory(Path.Combine(profileDirectory, "data", "7952987A", "saves"));
        _settings.ActiveSaveProfile = name;
        SaveSettings();
        RefreshPaths();
        SaveProfileStatusText.Text = "Создан и активирован профиль «" + name + "».";
        WriteLog("Save profile created: " + name);
    }

    private void OpenSaves_Click(object sender, RoutedEventArgs e)
    {
        var directory = GetActiveProfileSavesDirectory();
        Directory.CreateDirectory(directory);
        Process.Start(new ProcessStartInfo("explorer.exe", directory) { UseShellExecute = true });
    }

    private static bool IsProcessRunning(string processName)
    {
        var running = false;
        foreach (var process in Process.GetProcessesByName(processName))
        {
            using (process)
            {
                try { running |= !process.HasExited; }
                catch (InvalidOperationException) { }
                catch (System.ComponentModel.Win32Exception) { }
            }
        }
        return running;
    }

    private bool IsGameRunning()
    {
        var gameExe = string.IsNullOrWhiteSpace(_settings.GameDirectory) ? null : ResolveRuntimeGameExecutable(_settings.GameDirectory);
        return gameExe is not null && IsProcessRunning(Path.GetFileNameWithoutExtension(gameExe));
    }

    private static bool PathsOverlap(string first, string second)
    {
        var a = Path.GetFullPath(first).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var b = Path.GetFullPath(second).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return string.Equals(a, b, StringComparison.OrdinalIgnoreCase)
            || a.StartsWith(b + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
            || b.StartsWith(a + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    private void ImportSave_Click(object sender, RoutedEventArgs e)
    {
        if (IsGameRunning())
        {
            MessageBox.Show("Сначала закрой игру, чтобы не повредить активное сохранение.", "ARMY", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        var directory = GetActiveProfileSavesDirectory();
        Directory.CreateDirectory(directory);
        var dialog = new Microsoft.Win32.OpenFileDialog { Title = "Выбери файл сохранения для активного профиля", Filter = "Все файлы (*.*)|*.*", CheckFileExists = true };
        if (dialog.ShowDialog() != true) return;
        var destination = Path.Combine(directory, Path.GetFileName(dialog.FileName));
        try
        {
            if (File.Exists(destination))
            {
                var backup = Path.Combine(_dataDirectory, "backups", "save-file-" + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff"));
                Directory.CreateDirectory(backup);
                File.Copy(destination, Path.Combine(backup, Path.GetFileName(destination)), true);
            }
            File.Copy(dialog.FileName, destination, true);
            SaveProfileStatusText.Text = "Файл импортирован в профиль «" + _settings.ActiveSaveProfile + "».";
            WriteLog("Save imported into active profile: " + Path.GetFileName(destination));
        }
        catch (Exception ex)
        {
            MessageBox.Show("Не удалось импортировать сохранение: " + ex.Message, "ARMY", MessageBoxButton.OK, MessageBoxImage.Error);
            WriteLog("Save import failed: " + ex);
        }
    }

    private void ImportSaveFolder_Click(object sender, RoutedEventArgs e)
    {
        if (IsGameRunning())
        {
            MessageBox.Show("Сначала закрой игру, чтобы не повредить активное сохранение.", "ARMY", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        using var dialog = new Forms.FolderBrowserDialog { Description = "Выбери папку data, 7952987A или saves из другой установки", UseDescriptionForTitle = true, ShowNewFolderButton = false };
        if (dialog.ShowDialog() != Forms.DialogResult.OK) return;
        var source = dialog.SelectedPath;
        var destination = GetActiveProfileDataDirectory();
        var sourceTitleId = Path.Combine(source, "7952987A");
        var sourceSaves = Path.Combine(source, "saves");
        try
        {
            if (PathsOverlap(source, destination))
                throw new InvalidDataException("Выбери отдельную папку: исходный каталог не должен совпадать с папкой профиля или находиться внутри/содержать её.");
            BackupDirectory(destination, "before-import-" + _settings.ActiveSaveProfile);
            if (Directory.Exists(sourceTitleId))
            {
                if (Directory.Exists(destination)) Directory.Delete(destination, true);
                CopyDirectoryContents(source, destination);
            }
            else if (string.Equals(Path.GetFileName(source), "7952987A", StringComparison.OrdinalIgnoreCase))
            {
                var target = Path.Combine(destination, "7952987A");
                if (Directory.Exists(target)) Directory.Delete(target, true);
                CopyDirectoryContents(source, target);
            }
            else if (Directory.Exists(sourceSaves) || string.Equals(Path.GetFileName(source), "saves", StringComparison.OrdinalIgnoreCase))
            {
                var savesSource = Directory.Exists(sourceSaves) ? sourceSaves : source;
                var target = GetActiveProfileSavesDirectory();
                if (Directory.Exists(target)) Directory.Delete(target, true);
                CopyDirectoryContents(savesSource, target);
            }
            else
                throw new InvalidDataException("Выбери папку data с каталогом 7952987A, сам каталог 7952987A или папку saves.");

            SaveProfileStatusText.Text = "Сохранения импортированы в профиль «" + _settings.ActiveSaveProfile + "».";
            WriteLog("Save folder imported into profile: " + source);
        }
        catch (Exception ex)
        {
            MessageBox.Show("Не удалось импортировать папку сохранений: " + ex.Message, "ARMY", MessageBoxButton.OK, MessageBoxImage.Error);
            WriteLog("Save folder import failed: " + ex);
        }
    }

    private void ShowView(string view)
    {
        HomeView.Visibility = view == "home" ? Visibility.Visible : Visibility.Collapsed;
        SavesView.Visibility = view == "saves" ? Visibility.Visible : Visibility.Collapsed;
        SettingsView.Visibility = view == "settings" ? Visibility.Visible : Visibility.Collapsed;

        // Keep the sidebar highlight synchronized with the visible page.
        SetNavigationSelection(HomeNavButton, view == "home");
        SetNavigationSelection(SavesNavButton, view == "saves");
        SetNavigationSelection(SettingsNavButton, view == "settings");
    }

    private void SetNavigationSelection(System.Windows.Controls.Button button, bool selected)
    {
        button.Background = selected
            ? (System.Windows.Media.Brush)FindResource("AccentSoft")
            : System.Windows.Media.Brushes.Transparent;
        button.BorderBrush = selected
            ? (System.Windows.Media.Brush)FindResource("AccentBorder")
            : System.Windows.Media.Brushes.Transparent;
    }
    private void Home_Click(object sender, RoutedEventArgs e) => ShowView("home");
    private void Saves_Click(object sender, RoutedEventArgs e) => ShowView("saves");
    private void Settings_Click(object sender, RoutedEventArgs e) => ShowView("settings");
    private async void RefreshSystem_Click(object sender, RoutedEventArgs e) => await RefreshSystemRecommendationsAsync();
    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e) { if (e.ButtonState == MouseButtonState.Pressed) DragMove(); }
    private void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void Maximize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void WriteLog(string message)
    {
        try { Directory.CreateDirectory(Path.Combine(_dataDirectory, "logs")); File.AppendAllText(Path.Combine(_dataDirectory, "logs", "army.log"), $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {message}{Environment.NewLine}"); } catch { }
    }
    private sealed class AppSettings
    {
        public string? GameDirectory { get; set; }
        public string? GameExecutable { get; set; }
        public string? SaveDirectory { get; set; }
        public string ActiveSaveProfile { get; set; } = "Основное";
        public string? RuntimeDirectory { get; set; }
        public string Theme { get; set; } = "Violet Night";
        public string ConsoleProfile { get; set; } = "auto";
        public string ShaderPrepareMode { get; set; } = "auto";
        public int StreamBudgetMb { get; set; }
        public int CardBudgetMb { get; set; }
        public int ComputeRun { get; set; }
        public string FirstPersonMode { get; set; } = "default";
        public int FirstPersonFov { get; set; } = 100;
        public bool AliasShare { get; set; } = true;
        public bool TrimEmptyPages { get; set; } = true;
        public bool LogHitchDetail { get; set; }
        public bool LogThreadCpu { get; set; }
        public Dictionary<string, string> CustomEnvironment { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }
}