using Avalonia.Controls;
using Avalonia.Platform.Storage;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace TYW.Desktop.Views;

/// <summary>Avalonia 12 的文件 / 文件夹选择封装（对应 Windows 版 Dialogs.SelectFile/SelectFolder）。</summary>
internal static class FileDialogs
{
    public static async Task<string> PickFolder(Window owner, string title, string startPath = null)
    {
        try
        {
            var top = TopLevel.GetTopLevel(owner) ?? (TopLevel)owner;
            if (top?.StorageProvider is null) return null;
            var options = new FolderPickerOpenOptions { Title = title, AllowMultiple = false };
            if (!string.IsNullOrEmpty(startPath) && System.IO.Directory.Exists(startPath))
            {
                var folder = await top.StorageProvider.TryGetFolderFromPathAsync(startPath);
                if (folder is not null) options.SuggestedStartLocation = folder;
            }
            var picked = await top.StorageProvider.OpenFolderPickerAsync(options);
            return picked.Count > 0 ? picked[0].TryGetLocalPath() : null;
        }
        catch (Exception ex)
        {
            ModLog.Err(ex, "选择文件夹");
            return null;
        }
    }

    public static async Task<List<string>> PickFiles(Window owner, string title, bool allowMultiple,
        params (string Name, string[] Patterns)[] filters)
    {
        try
        {
            var top = TopLevel.GetTopLevel(owner) ?? (TopLevel)owner;
            if (top?.StorageProvider is null) return new List<string>();
            var list = new List<FilePickerFileType>();
            foreach (var (name, patterns) in filters)
            {
                list.Add(new FilePickerFileType(name) { Patterns = patterns.Select(p => "*." + p.TrimStart('.')).ToList() });
            }
            var picked = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = title,
                AllowMultiple = allowMultiple,
                FileTypeFilter = list.Count > 0 ? list : null
            });
            return picked.Select(f => f.TryGetLocalPath()).Where(p => !string.IsNullOrEmpty(p)).ToList();
        }
        catch (Exception ex)
        {
            ModLog.Err(ex, "选择文件");
            return new List<string>();
        }
    }
}
