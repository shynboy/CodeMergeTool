using System.Windows;
using CodeMergeTool.Services;

namespace CodeMergeTool.Platform;

public sealed class ClipboardService : IClipboardService
{
    // The copy stays available after the app closes.
    public void SetText(string text) => Clipboard.SetDataObject(text, copy: true);
}
