using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Input;
using Microsoft.Win32;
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
        if (!string.IsNullOrWhiteSpace(_settings.GameExecutable) && File.Exists(_settings.GameExecutable))
            GameStatusText.Text = "Игра выбрана. Можно попробовать запустить её из ARMY.";
        WriteLog("ARMY started.");
    }

    private void LoadSettings()
    {
        try { Directory.CreateDirectory(_dataDirectory); if (File.Exists(SettingsFile)) _settings = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(SettingsFile)) ?? new(); }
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
        GamePathText.Text = string.IsNullOrWhiteSpace(_settings.GameExecutable) ? "Папка игры не выбрана" : _settings.GameExecutable;
        SavePathText.Text = string.IsNullOrWhiteSpace(_settings.SaveDirectory) ? "Папка сохранений не выбрана" : _settings.SaveDirectory;
        SettingsGamePath.Text = string.IsNullOrWhiteSpace(_settings.GameExecutable) ? "Не выбран" : _settings.GameExecutable;
        SettingsSavePath.Text = string.IsNullOrWhiteSpace(_settings.SaveDirectory) ? "Не выбрана" : _settings.SaveDirectory;
    }

    private void SelectGame_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = "Выбери исполняемый файл игры", Filter = "Исполняемые файлы (*.exe)|*.exe|Все файлы (*.*)|*.*", CheckFileExists = true };
        if (dialog.ShowDialog() != true) return;
        _settings.GameExecutable = dialog.FileName; SaveSettings();
        GameStatusText.Text = "Путь к игре сохранён. ARMY запустит выбранный EXE напрямую.";
        WriteLog("Game executable selected.");
    }

    private void Play_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_settings.GameExecutable) || !File.Exists(_settings.GameExecutable))
        { MessageBox.Show("Сначала выбери существующий EXE-файл игры.", "ARMY", MessageBoxButton.OK, MessageBoxImage.Information); return; }
        try
        {
            Process.Start(new ProcessStartInfo(_settings.GameExecutable) { WorkingDirectory = Path.GetDirectoryName(_settings.GameExecutable)!, UseShellExecute = true });
            GameStatusText.Text = "Команда запуска передана Windows. Дальнейшая загрузка зависит от игры и установленных компонентов.";
            WriteLog("Launch requested.");
        }
        catch (Exception ex) { GameStatusText.Text = "Не удалось запустить игру."; MessageBox.Show("Ошибка запуска: " + ex.Message, "ARMY", MessageBoxButton.OK, MessageBoxImage.Error); WriteLog("Launch failed: " + ex); }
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
        if (string.IsNullOrWhiteSpace(_settings.SaveDirectory) || !Directory.Exists(_settings.SaveDirectory))
        { MessageBox.Show("Сначала выбери существующую папку сохранений.", "ARMY", MessageBoxButton.OK, MessageBoxImage.Information); return; }
        Process.Start(new ProcessStartInfo("explorer.exe", _settings.SaveDirectory) { UseShellExecute = true });
    }

    private void ImportSave_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_settings.SaveDirectory) || !Directory.Exists(_settings.SaveDirectory))
        { MessageBox.Show("Сначала выбери папку сохранений.", "ARMY", MessageBoxButton.OK, MessageBoxImage.Information); return; }
        var dialog = new OpenFileDialog { Title = "Выбери файл сохранения для импорта", Filter = "Все файлы (*.*)|*.*", CheckFileExists = true };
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
    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e) { if (e.ButtonState == MouseButtonState.Pressed) DragMove(); }
    private void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void Maximize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void WriteLog(string message)
    {
        try { Directory.CreateDirectory(Path.Combine(_dataDirectory, "logs")); File.AppendAllText(Path.Combine(_dataDirectory, "logs", "army.log"), $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {message}{Environment.NewLine}"); } catch { }
    }
    private sealed class AppSettings { public string? GameExecutable { get; set; } public string? SaveDirectory { get; set; } }
}