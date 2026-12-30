using System.Data;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using DataHawk.Models;
using DataHawk.Services;

namespace DataHawk.Views.Editors;

/// <summary>The files in one Attachment field of one record: add, open, save a copy, remove.</summary>
public static class AttachmentsDialog
{
    public static void Show(TableData data, DataRow row, string field)
    {
        var list = new StackPanel { MinWidth = 400 };
        void Fill()
        {
            list.Children.Clear();
            var files = data.Attachments(field, data.RowIdOf(row));
            if (files.Count == 0) list.Children.Add(Ui.Text("No files yet.", muted: true).Also(t => t.Margin = new Thickness(0, 4, 0, 8)));
            foreach (var a in files)
            {
                var dock = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
                var buttons = new StackPanel { Orientation = Orientation.Horizontal };
                buttons.Children.Add(Ui.IconAction(Ic.Eye, "Open", () => DocumentEditor.Guard(() => Open(data, a)), 13));
                buttons.Children.Add(Ui.IconAction(Ic.Download, "Save a copy", () => DocumentEditor.Guard(() => SaveCopy(data, a)), 13));
                buttons.Children.Add(Ui.IconAction(Ic.Delete, "Remove", () => DocumentEditor.Guard(() => { data.RemoveAttachment(row, field, a.Id); Fill(); }), 13));
                DockPanel.SetDock(buttons, Dock.Right);
                dock.Children.Add(buttons);
                dock.Children.Add(Ui.Icon(Ic.Attach, 15, "Brush.Accent").Also(i => { i.Margin = new Thickness(0, 0, 10, 0); DockPanel.SetDock(i, Dock.Left); }));
                var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                texts.Children.Add(Ui.Text(a.FileName, size: 13).Also(t => t.TextTrimming = TextTrimming.CharacterEllipsis));
                texts.Children.Add(Ui.Text($"{ToolText.Size(a.Size)} · added {When.Ago(a.Added).ToLowerInvariant()}", muted: true, size: 11.5));
                dock.Children.Add(texts);
                list.Children.Add(dock);
            }
            list.Children.Add(Ui.LabeledButton("Add files…", Ic.Add, () => DocumentEditor.Guard(() =>
            {
                foreach (var path in FileActions.PickFiles("All files (*.*)|*.*", true, "Add files")) data.AddAttachment(row, field, path);
                Fill();
            }), "GhostButton").Also(b => { b.HorizontalAlignment = HorizontalAlignment.Left; b.Margin = new Thickness(0, 10, 0, 0); }));
        }
        Fill();
        HawkDialog.Form($"Attachments: {field}", "Files kept with this record, inside the database.", list, "Done", Ic.Attach, cancel: "Close");
    }

    private static string TempCopy(TableData data, AttachmentInfo a)
    {
        string folder = Path.Combine(Path.GetTempPath(), "DataHawk", Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(folder);
        string path = Path.Combine(folder, a.FileName);
        File.WriteAllBytes(path, data.AttachmentData(a.Id));
        return path;
    }

    private static void Open(TableData data, AttachmentInfo a)
    {
        string path = TempCopy(data, a);
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true });
    }

    private static void SaveCopy(TableData data, AttachmentInfo a)
    {
        string? path = FileActions.PickSavePath(a.FileName, "All files (*.*)|*.*", "Save a copy");
        if (path == null) return;
        File.WriteAllBytes(path, data.AttachmentData(a.Id));
        Toaster.Show($"Saved {Path.GetFileName(path)}.");
    }
}
