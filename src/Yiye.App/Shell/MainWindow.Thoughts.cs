using System.IO;
using System.Windows;
using Microsoft.Win32;
using Yiye.Export;
using Yiye.Models;
using Yiye.Operations;

namespace Yiye;

public partial class MainWindow
{
    private async void EditOrigin()
    {
        if (WorkThoughtsPage.Work is not { } work) return;
        await MutateAsync(async () =>
        {
            var thoughts = await _library.Thoughts.GetWorkThoughtsAsync(work.Id);
            if (thoughts is null) return;
            var draft = thoughts.Origin;
            await EditDraftAsync("缘起", () =>
            {
                var dialog = new OriginWindow(draft) { Owner = this };
                if (dialog.ShowDialog() != true) return null;
                draft = dialog.Origin;
                return () => _library.SaveOriginAsync(work.Id, draft);
            });
        }, "无法打开缘起", disableWindow: false);
    }

    private async void EditThoughtNote(ThoughtNote? existing)
    {
        if (WorkThoughtsPage.Work is not { } work) return;
        var draft = existing;
        var editing = existing is not null;
        await MutateAsync(() => EditDraftAsync("随记", () =>
        {
            var dialog = new ThoughtNoteWindow(work.Id, draft, editing) { Owner = this };
            if (dialog.ShowDialog() != true) return null;
            draft = dialog.Note ?? draft;
            if (draft is null) return null;
            return dialog.DeleteRequested && editing
                ? () => _library.DeleteThoughtNoteAsync(draft)
                : () => _library.SaveThoughtNoteAsync(draft, editing);
        }), "无法打开随记", disableWindow: false);
    }

    private delegate Task<WorkChange> SaveDraft();

    // Retry only the write. A refresh failure must never resubmit a committed note.
    private async Task EditDraftAsync(string label, Func<SaveDraft?> edit)
    {
        while (edit() is { } save)
        {
            WorkChange change;
            IsEnabled = false;
            try { change = await save(); }
            catch (Exception exception)
            {
                MessageBox.Show(this, $"{exception.Message}\n\n草稿已保留，可以重试。", $"无法保存{label}",
                    MessageBoxButton.OK, MessageBoxImage.Error);
                continue;
            }
            finally { IsEnabled = true; }
            await RunAsync(() => ApplyChangeAsync(change), $"{label}已保存，页面刷新失败");
            return;
        }
    }

    private async void ExportThoughts()
    {
        if (_busy || WorkThoughtsPage.Work is not { } work) return;
        var safeTitle = string.Concat(work.Title.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
        if (safeTitle.Length > 80) safeTitle = safeTitle[..80];
        var dialog = new SaveFileDialog
        {
            Title = "导出思绪", Filter = "Markdown 文件 (*.md)|*.md", DefaultExt = ".md",
            FileName = $"{safeTitle}（思绪）.md", AddExtension = true, OverwritePrompt = true
        };
        if (dialog.ShowDialog(this) != true) return;
        await MutateAsync(async () =>
        {
            var thoughts = await _library.Thoughts.GetWorkThoughtsAsync(work.Id)
                ?? throw new InvalidOperationException("这部作品已不存在。");
            await ThoughtsOkfExporter.ExportAsync(thoughts, dialog.FileName);
            MessageBox.Show(this, $"已导出到：\n{dialog.FileName}", "思绪已导出", MessageBoxButton.OK, MessageBoxImage.Information);
        }, "无法导出思绪");
    }
}
