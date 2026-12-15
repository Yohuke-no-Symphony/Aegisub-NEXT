using System.Reflection;
using Avalonia.Platform.Storage;

namespace AegiNext.Desktop.Ui.Tests;

/// <summary>The recording save options and the initial directory are set up. It's also simulated that the files are not selected.</summary>
public class RecordingSaveStorageProvider : DispatchProxy
{
    internal FilePickerSaveOptions? Options { get; private set; }
    internal IStorageFolder? Folder { get; set; }
    internal Uri? RequestedFolderPath { get; private set; }

    /// <inheritdoc />
    protected override object Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        if (targetMethod?.Name == nameof(IStorageProvider.TryGetFolderFromPathAsync))
        {
            RequestedFolderPath = (Uri)args![0]!;
            return Task.FromResult(Folder);
        }
        if (targetMethod?.Name == nameof(IStorageProvider.SaveFilePickerAsync))
        {
            Options = (FilePickerSaveOptions)args![0]!;
            return Task.FromResult<IStorageFile?>(null);
        }
        throw new NotSupportedException(targetMethod?.Name);
    }
}
