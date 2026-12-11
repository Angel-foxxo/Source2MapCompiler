using System.IO;
using System.Linq;
using System.Runtime.Versioning;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;

namespace Source2MapCompiler;

/// <summary>
/// The look of the app: the theme and the accent over it, changed here and saved to the settings file as they change.
/// </summary>
public partial class SettingsWindow : Window
{
    private AppSettings settings = new();

    /// <summary>Whether the accent picker is being set from the settings, which is not a pick to save.</summary>
    private bool showingAccent;

    private bool showingProton;

    public SettingsWindow()
    {
        InitializeComponent();

        // the path from the user's profile folder on, which is where it differs between users and systems
        FilePath.Text = $"Settings file: {Path.GetRelativePath(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), AppSettings.FilePath)}";

        try
        {
            settings = AppSettings.Load();

            // the choice is shown before its handler is wired to changes, so showing it does not save it
            ThemeBox.SelectedIndex = (int)settings.Theme;
            ShowAccent();

            if (OperatingSystem.IsLinux())
            {
                ShowProton();
            }

            if (settings.SavedByNewerApp)
            {
                Status.Text = $"Saved by version {settings.SavedBy} of the app, newer than this version {AppSettings.AppVersion}, which can not use what that version added.";
            }
        }
        catch (Exception exception)
        {
            // the settings file is hand editable too, so its parser's own errors are reported like the file system's
            Status.Text = exception.Message;
        }
    }

    private void OnThemeChanged(object? sender, SelectionChangedEventArgs e)
    {
        var theme = (AppTheme)ThemeBox.SelectedIndex;

        if (theme == settings.Theme)
        {
            return;
        }

        settings.Theme = theme;
        App.ApplyTheme(theme);
        ShowAccent();
        SaveSettings();
    }

    /// <summary>Shows the accent in force: the one set, or the theme's own.</summary>
    private void ShowAccent()
    {
        showingAccent = true;
        AccentPicker.Color = settings.Accent != null && Color.TryParse(settings.Accent, out var custom) ? custom : App.ThemeAccent(Application.Current!.ActualThemeVariant);
        AccentReset.IsEnabled = settings.Accent != null;
        showingAccent = false;
    }

    private void OnAccentChanged(object? sender, ColorChangedEventArgs e)
    {
        if (showingAccent)
        {
            return;
        }

        settings.Accent = $"#{e.NewColor.R:X2}{e.NewColor.G:X2}{e.NewColor.B:X2}";
        App.ApplyAccent(settings.Accent);
        AccentReset.IsEnabled = true;
        SaveSettings();
    }

    private void OnAccentReset(object? sender, RoutedEventArgs e)
    {
        settings.Accent = null;
        App.ApplyAccent(null);
        ShowAccent();
        SaveSettings();
    }

    // linux only proton settings
    [SupportedOSPlatform("linux")]
    private void ShowProton()
    {
        ProtonCard.IsVisible = true;
        showingProton = true;

        var automatic = Proton.Default() is { } found ? $"Automatic ({found.Name})" : "Automatic (no Proton found)";

        ProtonBox.Items.Add(ProtonItem(automatic, null));

        foreach (var proton in Proton.Installed())
        {
            ProtonBox.Items.Add(ProtonItem(proton.Name, proton.Path));
        }

        ProtonBox.SelectedItem = ListedProton(settings.ProtonPath) ?? (settings.ProtonPath is { } other ? AddProton(other) : ProtonBox.Items[0]);
        PrefixBox.Text = settings.ProtonPrefix;
        EnvironmentBox.Text = settings.ProtonEnvironment ?? Proton.DefaultEnvironment;
        showingProton = false;
    }

    private static ComboBoxItem ProtonItem(string name, string? path)
    {
        var item = new ComboBoxItem { Content = name, Tag = path };

        if (path != null)
        {
            ToolTip.SetTip(item, path);
        }

        return item;
    }

    private ComboBoxItem? ListedProton(string? path)
    {
        return path == null ? null : ProtonBox.Items.OfType<ComboBoxItem>().FirstOrDefault(item => (string?)item.Tag == path);
    }

    private ComboBoxItem AddProton(string path)
    {
        var item = ProtonItem(Path.GetFileName(Path.GetDirectoryName(path)) ?? path, path);

        ProtonBox.Items.Add(item);

        return item;
    }

    private void OnProtonPicked(object? sender, SelectionChangedEventArgs e)
    {
        if (!showingProton)
        {
            OnProtonChanged(sender, e);
        }
    }

    private void OnProtonChanged(object? sender, RoutedEventArgs e)
    {
        var path = (ProtonBox.SelectedItem as ComboBoxItem)?.Tag as string;
        var prefix = Blank(PrefixBox.Text);
        var environment = EnvironmentBox.Text?.Trim() ?? "";

        if (path == settings.ProtonPath && prefix == settings.ProtonPrefix && environment == (settings.ProtonEnvironment ?? Proton.DefaultEnvironment))
        {
            return;
        }

        settings.ProtonPath = path;
        settings.ProtonPrefix = prefix;
        settings.ProtonEnvironment = environment == Proton.DefaultEnvironment ? null : environment;

        SaveSettings();
    }

    private async void OnBrowseProton(object? sender, RoutedEventArgs e)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Select the proton script",
            AllowMultiple = false,
        });

        if (files.Count > 0 && files[0].TryGetLocalPath() is { } file)
        {
            ProtonBox.SelectedItem = ListedProton(file) ?? AddProton(file);
        }
    }

    private async void OnBrowsePrefix(object? sender, RoutedEventArgs e)
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Select the Wine prefix",
            AllowMultiple = false,
        });

        if (folders.Count > 0 && folders[0].TryGetLocalPath() is { } folder)
        {
            PrefixBox.Text = folder;
            OnProtonChanged(sender, e);
        }
    }

    private static string? Blank(string? text)
    {
        return string.IsNullOrWhiteSpace(text) ? null : text.Trim();
    }

    /// <summary>Saves the settings, or says why it could not.</summary>
    private void SaveSettings()
    {
        try
        {
            settings.Save();
            Status.Text = string.Empty;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Status.Text = exception.Message;
        }
    }

    /// <summary>Opens the settings file's folder in the system's file browser, making it when nothing has been saved yet.</summary>
    private async void OnOpenFolder(object? sender, RoutedEventArgs e)
    {
        var folder = Path.GetDirectoryName(AppSettings.FilePath)!;

        try
        {
            Directory.CreateDirectory(folder);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Status.Text = exception.Message;
            return;
        }

        await Launcher.LaunchDirectoryInfoAsync(new DirectoryInfo(folder));
    }
}
