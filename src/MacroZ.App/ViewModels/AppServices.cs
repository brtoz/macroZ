using MacroZ.Core;
using MacroZ.Core.Playback;
using MacroZ.Core.Storage;
using MacroZ.Windows;

namespace MacroZ.App.ViewModels;

public interface IDialogService
{
    bool Confirm(string message, string confirmLabel);
    IReadOnlyList<string> PickFilesToImport();
    string? PickExportPath(string suggestedName);
}

public interface INotifier
{
    void Notify(string message, bool isError = false);
}

/// <summary>Görünüm modellerinin paylaştığı servisler.</summary>
public sealed record AppServices(
    SettingsService Settings, MacroLibrary Library, PlaybackEngine Engine, MacroController Controller,
    GlobalHotkeys Hotkeys, IDialogService Dialogs, INotifier Notifier);
