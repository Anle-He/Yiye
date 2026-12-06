using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using Yiye.Data;

namespace Yiye.Views;

public partial class SettingsView : UserControl
{
    private McpAccess? _access;
    private string _codexCommand = string.Empty;

    public SettingsView() => InitializeComponent();

    public void ShowLibrarySettings(string databasePath)
    {
        _access = new McpAccess(databasePath);
        RefreshMcpSettings(_access);
        SettingsStatus.Visibility = Visibility.Collapsed;
        CopyCommandStatus.Visibility = Visibility.Collapsed;

        _codexCommand = BuildCodexCommand(databasePath);
        CodexCommandBox.Text = _codexCommand;
        DatabasePathText.Text = $"当前资料库：{Path.GetFullPath(databasePath)}";
    }

    private void McpSettings_Click(object sender, RoutedEventArgs e)
    {
        if (_access is null) return;
        try
        {
            if (sender == McpBackgroundCheckBox)
            {
                _access.SetAllowsBackground(McpBackgroundCheckBox.IsChecked == true);
            }
            else
            {
                _access.SetEnabled(McpEnabledCheckBox.IsChecked == true);
            }
            SettingsStatus.Visibility = Visibility.Collapsed;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            SettingsStatus.Text = "设置未保存，请重试。";
            SettingsStatus.Visibility = Visibility.Visible;
        }
        RefreshMcpSettings(_access);
    }

    private void CopyCommand_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrEmpty(_codexCommand)) return;
        try
        {
            Clipboard.SetText(_codexCommand);
            CopyCommandStatus.Text = "已复制命令。";
        }
        catch (ExternalException)
        {
            CopyCommandStatus.Text = "复制失败，请手动选中命令复制。";
        }
        CopyCommandStatus.Visibility = Visibility.Visible;
    }

    private void RefreshMcpSettings(McpAccess access)
    {
        McpEnabledCheckBox.IsChecked = access.IsEnabled;
        McpBackgroundCheckBox.IsChecked = access.AllowsBackground;
        McpBackgroundCheckBox.IsEnabled = access.IsEnabled;
    }

    private static string BuildCodexCommand(string databasePath)
    {
        var launcherPath = Path.Combine(AppContext.BaseDirectory, "mcp", "launch-mcp.cmd");
        var command = $"codex mcp add yiye -- cmd.exe /d /s /c call '{EscapePowerShellSingleQuoted(launcherPath)}'";

        var fullDatabasePath = Path.GetFullPath(databasePath);
        var defaultDatabasePath = Path.GetFullPath(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Yiye", "records.db"));
        if (!string.Equals(fullDatabasePath, defaultDatabasePath, StringComparison.OrdinalIgnoreCase))
        {
            command += $" --database '{EscapePowerShellSingleQuoted(fullDatabasePath)}'";
        }
        return command;
    }

    private static string EscapePowerShellSingleQuoted(string value) => value.Replace("'", "''");
}
