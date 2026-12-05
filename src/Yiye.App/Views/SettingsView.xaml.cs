using System.IO;
using System.Windows;
using System.Windows.Controls;
using Yiye.Data;

namespace Yiye.Views;

public partial class SettingsView : UserControl
{
    private McpAccess? _access;

    public SettingsView() => InitializeComponent();

    public void ShowLibrarySettings(string databasePath)
    {
        _access = new McpAccess(databasePath);
        RefreshMcpSettings(_access);
        SettingsStatus.Visibility = Visibility.Collapsed;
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

    private void RefreshMcpSettings(McpAccess access)
    {
        McpEnabledCheckBox.IsChecked = access.IsEnabled;
        McpBackgroundCheckBox.IsChecked = access.AllowsBackground;
        McpBackgroundCheckBox.IsEnabled = access.IsEnabled;
    }
}
