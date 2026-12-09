using global::Android.App;
using global::Android.Content;
using Aprillz.MewUI.Platform;

namespace Aprillz.MewUI.Platform.Android;

/// <summary>Reads and writes the Android clipboard; text only.</summary>
internal sealed class AndroidClipboardService(Activity activity) : IClipboardService
{
    public bool TrySetText(string text)
    {
        var manager = activity.GetSystemService(Context.ClipboardService) as ClipboardManager;
        if (manager == null)
        {
            return false;
        }

        manager.PrimaryClip = ClipData.NewPlainText("MewUI", text);
        return true;
    }

    public bool TryGetText(out string text)
    {
        text = string.Empty;
        var manager = activity.GetSystemService(Context.ClipboardService) as ClipboardManager;
        if (manager?.PrimaryClip is not { ItemCount: > 0 } clip)
        {
            return false;
        }

        text = clip.GetItemAt(0)?.Text ?? string.Empty;
        return text.Length > 0;
    }
}

/// <summary>There is no native message box on Android; the framework's managed one is used instead.</summary>
internal sealed class UnsupportedMessageBoxService : IMessageBoxService
{
    public bool IsNativeDialogAvailable() => false;

    public bool? Show(nint owner, string text, string caption, NativeMessageBoxButtons buttons, NativeMessageBoxIcon icon)
        => null;
}

/// <summary>No native file dialogs yet: the managed in-framework dialog answers instead.</summary>
internal sealed class UnsupportedFileDialogService : IFileDialogService
{
    public bool IsNativeDialogAvailable() => false;

    public string[]? OpenFile(OpenFileDialogOptions options) => null;

    public string? SaveFile(SaveFileDialogOptions options) => null;

    public string? SelectFolder(FolderDialogOptions options) => null;
}
