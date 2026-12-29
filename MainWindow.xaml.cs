using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Input;
using System.Management;
using MessageBox = System.Windows.MessageBox;
using Forms = System.Windows.Forms;

namespace ARMY;

public partial class MainWindow : Window
{
    private readonly string _dataDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ARMY");
    private AppSettings _settings = new();
    private string SettingsFile => Path.Combine(_dataDirectory, "settings.json");

    public MainWindow() { InitializeComponent(); LoadSettings(); }

    private void Window_Loaded(object sender, RoutedEventArgs e)
    {
        RefreshPaths();
        if (!string.IsNullOrWhiteSpace(_settings.GameDirectory) && Directory.Exists(_settings.GameDirectory))
        {
            var found = FindGameExecutable(_settings.GameDirectory);
            GameStatusText.Text = found is null
                ? "Папка сохранена. Не удалось автоматически распознать исполняемый файл игры."
                : "Игра обнаружена: " + Path.GetFileName(found);
        }
        WriteLog("ARMY started.");
        _ = RefreshSystemRecommendationsAsync();
    }

    private async Task RefreshSystemRecommendationsAsync()
    {
        RecommendationTitleText.Text = "Анализируем компьютер…";
        RecommendationDetailsText.Text = "Считываем характеристики системы. Это может занять несколько секунд.";
        try
        {
            var width = (int)Math.Round(SystemParameters.PrimaryScreenWidth);
            var height = (int)Math.Round(SystemParameters.PrimaryScreenHeight);
            var snapshot = await Task.Run(() => ReadSystemSnapshot(width, height));
            SystemCpuText.Text = snapshot.Cpu;
            SystemGpuText.Text = snapshot.Gpu;
            SystemRamText.Text = snapshot.Ram;
            SystemDisplayText.Text = snapshot.Display;
            RecommendationTitleText.Text = snapshot.Profile;
            RecommendationDetailsText.Text = snapshot.Advice;
            WriteLog("System analysis completed: " + snapshot.Profile);
        }
        catch (Exception ex)
        {
            RecommendationTitleText.Text = "Не удалось завершить анализ";
            RecommendationDetailsText.Text = "Проверь доступ к системной информации Windows и нажми «Повторить анализ». " + ex.Message;
            WriteLog("System analysis failed: " + ex);
        }
    }

    private static SystemSnapshot ReadSystemSnapshot(int displayWidth, int displayHeight)
    {
        string cpu = "Не удалось определить";
        string gpu = "Не удалось определить";
        int cores = 0;
        double ramGb = 0;
        double vramGb = 0;

        try
        {
            using var searcher = new ManagementObjectSearcher("SELECT Name, NumberOfCores FROM Win32_Processor");
            foreach (ManagementObject item in searcher.Get())
            {
                cpu = Convert.ToString(item["Name"])?.Trim() ?? cpu;
                cores += Convert.ToInt32(item["NumberOfCores"] ?? 0);
            }
        }
        catch { }

        try
        {
            using var searcher = new ManagementObjectSearcher("SELECT Name, AdapterRAM FROM Win32_VideoController");
            foreach (ManagementObject item in searcher.Get())
            {
                var name = Convert.ToString(item["Name"])?.Trim();
                if (!string.IsNullOrWhiteSpace(name) && gpu == "Не удалось определить") gpu = name;
                try
                {
                    var bytes = Convert.ToUInt64(item["AdapterRAM"] ?? 0);
                    var current = bytes / 1024d / 1024d / 1024d;
                    if (current > vramGb && current < 256) vramGb = current;
                }
                catch { }
            }
        }
        catch { }

        try
        {
            using var searcher = new ManagementObjectSearcher("SELECT TotalPhysicalMemory FROM Win32_ComputerSystem");
            foreach (ManagementObject item in searcher.Get())
            {
                ramGb = Convert.ToDouble(item["TotalPhysicalMemory"] ?? 0) / 1024d / 1024d / 1024d;
                break;
            }
        }
        catch { }

        var display = displayWidth > 0 && displayHeight > 0 ? $"{displayWidth} × {displayHeight}" : "Не удалось определить";
        var ramText = ramGb > 0 ? $"{ramGb:0} ГБ" : "Не удалось определить";
        var gpuText = vramGb >= 1 ? $"{gpu} · около {vramGb:0} ГБ видеопамяти" : gpu + " · объём видеопамяти не определён";

        string profile;
        string advice;
        if ((ramGb > 0 && ramGb < 12) || (vramGb > 0 && vramGb < 6))
        {
            profile = "Профиль: производительность";
            advice = "Начни с 1080p или ниже, низких/средних пресетов, отключённой трассировки лучей и масштабирования Balanced/Performance. Повышай качество по одному параметру, контролируя плавность и использование видеопамяти.";
        }
        else if (ramGb >= 32 && vramGb >= 12 && cores >= 8)
        {
            profile = "Профиль: высокое качество";
            advice = "Система имеет хороший запас по памяти и числу ядер. Для требовательных игр можно начать с 1440p и высокого пресета; трассировку лучей включать постепенно и проверять производительность.";
        }
        else
        {
            profile = "Профиль: сбалансированный";
            advice = vramGb > 0 && vramGb <= 8
                ? "Рекомендуемая отправная точка для требовательных игр: 1080p, средние настройки, текстуры средние или высокие по фактическому расходу VRAM, трассировка лучей выключена, DLSS/FSR в режиме Quality или Balanced при необходимости."
                : "Рекомендуемая отправная точка для требовательных игр: 1080p, средне-высокие настройки, трассировка лучей выключена до проверки FPS. Если игра поддерживает DLSS/FSR, начни с Quality и сравни плавность.";
        }

        if (ramGb > 0 && ramGb < 16)
            advice += " Оперативная память ограничена: закрой тяжёлые фоновые приложения перед запуском.";
        else if (ramGb >= 16 && ramGb < 24)
            advice += " Для стабильности оставь запас оперативной памяти и не запускай много тяжёлых приложений одновременно.";

        advice += Environment.NewLine + Environment.NewLine
            + "Это общая оценка железа, а не проверенный профиль GTA VI: официальные PC-настройки и фактическую совместимость ARMY пока не подтверждает. Рекомендации не меняют настройки Windows или игры автоматически.";
        return new SystemSnapshot(cpu, gpuText, ramText, display, profile, advice);
    }

    private sealed record SystemSnapshot(string Cpu, string Gpu, string Ram, string Display, string Profile, string Advice);

    private void LoadSettings()
    {
        try
        {
            Directory.CreateDirectory(_dataDirectory);
            if (File.Exists(SettingsFile))
                _settings = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(SettingsFile)) ?? new();
            // Migrate the previous preview's EXE selection to its containing game folder.
            if (string.IsNullOrWhiteSpace(_settings.GameDirectory) && !string.IsNullOrWhiteSpace(_settings.GameExecutable))
                _settings.GameDirectory = Path.GetDirectoryName(_settings.GameExecutable);

            // ARMY owns a default save workspace. It is created on first launch
            // and can be changed by the user at any time from the Saves page.
            if (string.IsNullOrWhiteSpace(_settings.SaveDirectory))
                _settings.SaveDirectory = Path.Combine(_dataDirectory, "Saves");
            Directory.CreateDirectory(_settings.SaveDirectory);
        }
        catch (Exception ex) { WriteLog("Settings load failed: " + ex.Message); }
    }

    private void SaveSettings()
    {
        try
        {
            Directory.CreateDirectory(_dataDirectory);
            File.WriteAllText(SettingsFile, JsonSerializer.Serialize(_settings, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception ex) { MessageBox.Show("Не удалось сохранить настройки: " + ex.Message, "ARMY", MessageBoxButton.OK, MessageBoxImage.Error); }
        RefreshPaths();
    }

    private void RefreshPaths()
    {
        GamePathText.Text = string.IsNullOrWhiteSpace(_settings.GameDirectory) ? "Папка игры не выбрана" : _settings.GameDirectory;
        SavePathText.Text = string.IsNullOrWhiteSpace(_settings.SaveDirectory) ? "Папка сохранений не выбрана" : _settings.SaveDirectory;
        SettingsGamePath.Text = string.IsNullOrWhiteSpace(_settings.GameDirectory) ? "Не выбрана" : _settings.GameDirectory;
        SettingsSavePath.Text = string.IsNullOrWhiteSpace(_settings.SaveDirectory) ? "Не выбрана" : _settings.SaveDirectory;
    }

    private void SelectGame_Click(object sender, RoutedEventArgs e)
    {
        using var dialog = new Forms.FolderBrowserDialog
        {
            Description = "Выбери главную папку, в которую установлена игра",
            UseDescriptionForTitle = true,
            ShowNewFolderButton = false
        };
        if (!string.IsNullOrWhiteSpace(_settings.GameDirectory) && Directory.Exists(_settings.GameDirectory))
            dialog.SelectedPath = _settings.GameDirectory;
        if (dialog.ShowDialog() != Forms.DialogResult.OK) return;

        _settings.GameDirectory = dialog.SelectedPath;
        SaveSettings();
        var executable = FindGameExecutable(_settings.GameDirectory);
        GameStatusText.Text = executable is null
            ? "Папка выбрана, но ARMY пока не распознал файл запуска игры. Проверь, что это папка установленной игры."
            : "Игра обнаружена: " + Path.GetFileName(executable);
        WriteLog("Game directory selected: " + _settings.GameDirectory);
    }

    private static string? FindGameExecutable(string gameDirectory)
    {
        if (!Directory.Exists(gameDirectory)) return null;
        try
        {
            // Search the selected installation for likely GTA game executables,
            // excluding uninstallers, crash reporters and setup utilities.
            var candidates = Directory.EnumerateFiles(gameDirectory, "*.exe", SearchOption.AllDirectories)
                .Where(path =>
                {
                    var name = Path.GetFileNameWithoutExtension(path).ToLowerInvariant();
                    return (name.Contains("gta") || name.Contains("grandtheftauto") || name.Contains("grand_theft_auto"))
                        && !name.Contains("uninstall") && !name.Contains("crash") && !name.Contains("setup")
                        && !name.Contains("redist") && !name.Contains("benchmark");
                })
                .OrderBy(path => Path.GetFileName(path).Equals("GTA6.exe", StringComparison.OrdinalIgnoreCase) ? 0
                    : Path.GetFileName(path).Equals("GTAVI.exe", StringComparison.OrdinalIgnoreCase) ? 1
                    : Path.GetFileName(path).Equals("GTA5.exe", StringComparison.OrdinalIgnoreCase) ? 2 : 3)
                .ThenBy(path => path.Length)
                .ToList();
            return candidates.FirstOrDefault();
        }
        catch (Exception) { return null; }
    }

    private void Play_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_settings.GameDirectory) || !Directory.Exists(_settings.GameDirectory))
        {
            MessageBox.Show("Сначала выбери папку установленной игры.", "ARMY", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        var executable = FindGameExecutable(_settings.GameDirectory);
        if (executable is null)
        {
            MessageBox.Show("В выбранной папке не найден распознаваемый EXE-файл GTA. Убедись, что выбрана именно папка установленной игры.", "ARMY", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        try
        {
            Process.Start(new ProcessStartInfo(executable)
            {
                WorkingDirectory = Path.GetDirectoryName(executable)!,
                UseShellExecute = true
            });
            GameStatusText.Text = "Найден файл " + Path.GetFileName(executable) + ". Команда запуска передана Windows.";
            WriteLog("Launch requested: " + executable);
        }
        catch (Exception ex)
        {
            GameStatusText.Text = "Не удалось запустить игру.";
            MessageBox.Show("Ошибка запуска: " + ex.Message, "ARMY", MessageBoxButton.OK, MessageBoxImage.Error);
            WriteLog("Launch failed: " + ex);
        }
    }

    private void SelectSaves_Click(object sender, RoutedEventArgs e)
    {
        using var dialog = new Forms.FolderBrowserDialog { Description = "Выбери папку с сохранениями игры", UseDescriptionForTitle = true };
        if (!string.IsNullOrWhiteSpace(_settings.SaveDirectory) && Directory.Exists(_settings.SaveDirectory)) dialog.SelectedPath = _settings.SaveDirectory;
        if (dialog.ShowDialog() != Forms.DialogResult.OK) return;
        _settings.SaveDirectory = dialog.SelectedPath; SaveSettings(); StatusText.Text = "Папка сохранений сохранена."; WriteLog("Save directory selected.");
    }

    private void OpenSaves_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_settings.SaveDirectory))
            _settings.SaveDirectory = Path.Combine(_dataDirectory, "Saves");
        Directory.CreateDirectory(_settings.SaveDirectory);
        Process.Start(new ProcessStartInfo("explorer.exe", _settings.SaveDirectory) { UseShellExecute = true });
    }

    private void ImportSave_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_settings.SaveDirectory))
            _settings.SaveDirectory = Path.Combine(_dataDirectory, "Saves");
        Directory.CreateDirectory(_settings.SaveDirectory);
        var dialog = new Microsoft.Win32.OpenFileDialog { Title = "Выбери файл сохранения для импорта", Filter = "Все файлы (*.*)|*.*", CheckFileExists = true };
        if (dialog.ShowDialog() != true) return;
        var destination = Path.Combine(_settings.SaveDirectory, Path.GetFileName(dialog.FileName));
        if (string.Equals(Path.GetFullPath(dialog.FileName), Path.GetFullPath(destination), StringComparison.OrdinalIgnoreCase))
        { MessageBox.Show("Этот файл уже находится в выбранной папке.", "ARMY", MessageBoxButton.OK, MessageBoxImage.Information); return; }
        try
        {
            var backupDirectory = Path.Combine(_dataDirectory, "backups", DateTime.Now.ToString("yyyyMMdd-HHmmss"));
            Directory.CreateDirectory(backupDirectory);
            if (File.Exists(destination)) File.Copy(destination, Path.Combine(backupDirectory, Path.GetFileName(destination)), true);
            File.Copy(dialog.FileName, destination, true);
            StatusText.Text = File.Exists(Path.Combine(backupDirectory, Path.GetFileName(destination))) ? "Сохранение заменено. Резервная копия создана." : "Сохранение импортировано.";
            MessageBox.Show(StatusText.Text, "ARMY", MessageBoxButton.OK, MessageBoxImage.Information);
            WriteLog("Save imported: " + Path.GetFileName(destination));
        }
        catch (Exception ex) { MessageBox.Show("Не удалось импортировать сохранение: " + ex.Message, "ARMY", MessageBoxButton.OK, MessageBoxImage.Error); WriteLog("Save import failed: " + ex); }
    }

    private void ShowView(string view)
    {
        HomeView.Visibility = view == "home" ? Visibility.Visible : Visibility.Collapsed;
        SavesView.Visibility = view == "saves" ? Visibility.Visible : Visibility.Collapsed;
        SettingsView.Visibility = view == "settings" ? Visibility.Visible : Visibility.Collapsed;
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
    private sealed class AppSettings { public string? GameDirectory { get; set; } public string? GameExecutable { get; set; } public string? SaveDirectory { get; set; } }
}