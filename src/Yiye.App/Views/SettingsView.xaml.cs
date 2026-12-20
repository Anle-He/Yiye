using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Yiye.Controls;
using Yiye.Data;
using Yiye.Models;

namespace Yiye.Views;

public partial class SettingsView : UserControl
{
    private McpAccess? _access;
    private string _codexCommand = string.Empty;
    private IReadOnlyList<TagSummary> _tags = [];
    private WorkTag? _editingTag;
    private WorkTag? _mergingTag;
    public event Action<WorkTag, string, TagSeal>? TagRenameRequested;
    public event Action<WorkTag, int>? TagMoveRequested;
    public event Action<WorkTag, WorkTag>? TagMergeRequested;
    public event Action<WorkTag>? TagDeleteRequested;
    public event Action? UnusedTagsCleanupRequested;

    public SettingsView() => InitializeComponent();

    public void RenderTags(IReadOnlyList<TagSummary> tags)
    {
        CloseTagEditor();
        _tags = tags;
        var siblings = tags.GroupBy(item => (item.Tag.Kind, item.Tag.ParentId))
            .ToDictionary(group => group.Key, group => (First: group.First(), Last: group.Last()));
        var rows = tags.Select(item =>
        {
            var bounds = siblings[(item.Tag.Kind, item.Tag.ParentId)];
            return new
            {
                item.Tag, item.WorkCount,
                CanMoveUp = bounds.First != item,
                CanMoveDown = bounds.Last != item,
                HasChildren = siblings.ContainsKey((item.Tag.Kind, item.Tag.Id))
            };
        }).ToArray();
        var bookTags = rows.Where(item => item.Tag.Kind == "book").ToArray();
        var screenTags = rows.Where(item => item.Tag.Kind == "screen").ToArray();
        var unusedCount = tags.Count(item => item.WorkCount == 0);
        SettingsBookTags.ItemsSource = bookTags;
        SettingsScreenTags.ItemsSource = screenTags;
        BookTagsPanel.Visibility = bookTags.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        ScreenTagsPanel.Visibility = screenTags.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        NoTagsMessage.Visibility = tags.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        TagHelp.Visibility = tags.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        CleanUnusedTagsButton.Content = $"清理空标签（{unusedCount}）";
        CleanUnusedTagsButton.Visibility = unusedCount > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void MoveTag_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: WorkTag tag } button)
            TagMoveRequested?.Invoke(tag, button.Name == "MoveTagUp" ? -1 : 1);
    }

    public void FocusMovedTag(WorkTag tag, int offset)
    {
        var list = tag.Kind == "book" ? SettingsBookTags : SettingsScreenTags;
        list.UpdateLayout();
        Button? Arrow(string name) => VisualTreeSearch.Find<Button>(list, button =>
            button.Name == name && button.Tag is WorkTag current && current.Id == tag.Id && button.IsEnabled);
        var target = Arrow(offset < 0 ? "MoveTagUp" : "MoveTagDown") ?? Arrow(offset < 0 ? "MoveTagDown" : "MoveTagUp");
        target?.BringIntoView();
        target?.Focus();
    }

    private void CloseTagEditor()
    {
        _editingTag = null;
        TagRenameEditor.Visibility = Visibility.Collapsed;
        _mergingTag = null;
        TagMergeEditor.Visibility = Visibility.Collapsed;
        TagMergeTargetPicker.ItemsSource = null;
    }

    private void RenameTag_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: WorkTag tag }) return;
        CloseTagEditor();
        _editingTag = tag;
        TagRenameEditor.Visibility = Visibility.Visible;
        TagRenameLabel.Text = $"编辑{(tag.Kind == "book" ? "书籍" : "影视")}标签「{tag.Name}」";
        TagRenameParent.SetChoices(_tags, tag.Kind, tag);
        TagRenameInput.Text = tag.Label;
        TagRenameSeal.SelectedSeal = tag.Seal;
        TagRenameEditor.BringIntoView();
        TagRenameInput.Focus();
        TagRenameInput.SelectAll();
    }

    private void MergeTag_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: WorkTag tag }) return;
        var targets = _tags.Select(item => item.Tag)
            .Where(candidate => candidate.Kind == tag.Kind && candidate.Id != tag.Id)
            .ToArray();
        if (targets.Length == 0)
        {
            MessageBox.Show(Window.GetWindow(this), $"当前没有其他{(tag.Kind == "book" ? "书籍" : "影视")}标签可供合并。",
                "无法合并标签", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        CloseTagEditor();
        _mergingTag = tag;
        TagMergeTargetPicker.ItemsSource = targets;
        TagMergeTargetPicker.SelectedIndex = 0;
        TagMergeLabel.Text = $"将{(tag.Kind == "book" ? "书籍" : "影视")}标签「{tag.Name}」合并到（重叠作品自动去重，原标签将删除）：";
        TagMergeEditor.Visibility = Visibility.Visible;
        TagMergeEditor.BringIntoView();
        TagMergeTargetPicker.Focus();
    }

    private void DeleteTag_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: WorkTag tag }) TagDeleteRequested?.Invoke(tag);
    }

    private void CleanUnusedTags_Click(object sender, RoutedEventArgs e) => UnusedTagsCleanupRequested?.Invoke();

    private void ConfirmTagMerge_Click(object sender, RoutedEventArgs e)
    {
        if (_mergingTag is { } source && TagMergeTargetPicker.SelectedItem is WorkTag target)
            TagMergeRequested?.Invoke(source, target);
    }

    private void TagEditor_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (TagRenameParent.IsDropDownOpen || TagMergeTargetPicker.IsDropDownOpen) return;
        if (e.Key == Key.Escape) CloseTagEditor();
        else if (e.Key == Key.Enter && TagRenameInput.IsKeyboardFocusWithin) SaveTagName();
        else return;
        e.Handled = true;
    }

    private void CancelTagEdit_Click(object sender, RoutedEventArgs e) => CloseTagEditor();
    private void SaveTagName_Click(object sender, RoutedEventArgs e) => SaveTagName();

    private void SaveTagName()
    {
        if (_editingTag is { } tag)
            TagRenameRequested?.Invoke(tag, TagRenameParent.FullName(TagRenameInput.Text), TagRenameSeal.SelectedSeal);
    }

    public void ShowLibrarySettings(string databasePath)
    {
        CloseTagEditor();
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
