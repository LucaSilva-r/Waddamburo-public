using UniformTypeIdentifiers;
using Waddamburo.App.Sync;

namespace Waddamburo.iOS;

/// <summary>
/// The system's file picker (the Files app's) for one zip, 7z or rar, read where it is: a dump is gigabytes, so it is never
/// copied into the app first. SDL runs the game on the main thread and its events there, so the answer comes between frames.
/// </summary>
internal static class ArchivePicker
{
    private static Answer? _open; // the picker holds its delegate weakly

    public static void Pick(Action<IReadOnlyList<ImportSource>> picked) => UIApplication.SharedApplication.InvokeOnMainThread(() =>
    {
        // .7z and .rar have no type of Apple's own: by their endings, whatever app declares them.
        UTType[] types = [.. new[] { UTTypes.Archive, UTTypes.Zip, UTType.CreateFromExtension("7z"), UTType.CreateFromExtension("rar") }.OfType<UTType>()];
        var picker = new UIDocumentPickerViewController(types, asCopy: false) { AllowsMultipleSelection = false };
        picker.Delegate = _open = new Answer(picked);
        var top = UIApplication.SharedApplication.ConnectedScenes.OfType<UIWindowScene>().SelectMany(static scene => scene.Windows)
            .FirstOrDefault(static window => window.IsKeyWindow)?.RootViewController;
        while (top?.PresentedViewController is { } above)
            top = above;
        if (top is null)
        {
            Console.Error.WriteLine("No window to show the file picker over.");
            picked([]);
            return;
        }
        top.PresentViewController(picker, true, null);
    });

    private sealed class Answer(Action<IReadOnlyList<ImportSource>> picked) : UIDocumentPickerDelegate
    {
        public override void DidPickDocument(UIDocumentPickerViewController controller, NSUrl[] urls)
        {
            _open = null;
            picked([.. urls.Select(source)]);
        }

        public override void WasCancelled(UIDocumentPickerViewController controller)
        {
            _open = null;
            picked([]);
        }
    }

    private static ImportSource source(NSUrl url)
    {
        // The player's permission for this one file. ponytail: held until the app closes, it is read again and again.
        url.StartAccessingSecurityScopedResource();
        var path = url.Path!;
        var file = new FileInfo(path);
        return new ImportSource(url.LastPathComponent ?? file.Name, file.Exists ? file.Length : null, () => open(url))
        {
            Delete = NSFileManager.DefaultManager.IsDeletableFile(path) ? () => delete(url) : null,
        };
    }

    // Coordinated: a file still in iCloud is downloaded first (which blocks; the import opens it off the main thread).
    private static FileStream open(NSUrl url)
    {
        FileStream? stream = null;
        Exception? failure = null;
        using var coordinator = new NSFileCoordinator();
        coordinator.CoordinateRead(url, NSFileCoordinatorReadingOptions.WithoutChanges, out var error, at =>
        {
            try
            {
                stream = File.OpenRead(at.Path!);
            }
            catch (Exception exception) // not through Apple's code: thrown below
            {
                failure = exception;
            }
        });
        return stream ?? throw new IOException(error?.LocalizedDescription ?? failure?.Message ?? $"Cannot open {url.LastPathComponent}", failure);
    }

    private static bool delete(NSUrl url)
    {
        var gone = false;
        using var coordinator = new NSFileCoordinator();
        coordinator.CoordinateWrite(url, NSFileCoordinatorWritingOptions.ForDeleting, out var error, at =>
        {
            gone = NSFileManager.DefaultManager.Remove(at, out var problem);
            if (!gone)
                Console.Error.WriteLine($"The picked file was not deleted: {problem?.LocalizedDescription}");
        });
        if (error is not null)
            Console.Error.WriteLine($"The picked file was not deleted: {error.LocalizedDescription}");
        return gone;
    }
}
