using MacroZ.Core.Models;

namespace MacroZ.Core.Storage;

/// <summary>Ayarların tek kaynağı. <see cref="Current"/> değişmez bir anlık görüntüdür ve her iş parçacığından okunabilir.</summary>
public sealed class SettingsService : IDisposable
{
    private readonly string _path;
    private readonly DebouncedSaver _saver;
    private readonly Lock _gate = new();
    private volatile AppSettings _current;
    private bool _unreadFileExists; // dosya var ama okunamadı: üzerine yazmadan önce yedeklenmeli

    public event Action? Changed;
    public event Action<Exception>? SaveFailed;

    public SettingsService(string path)
    {
        _path = path;
        _current = Load(path);
        _saver = new DebouncedSaver(Save, TimeSpan.FromMilliseconds(400));
        _saver.Failed += ex => SaveFailed?.Invoke(ex);
    }

    public AppSettings Current => _current;

    public void Update(Func<AppSettings, AppSettings> change)
    {
        lock (_gate)
        {
            var next = change(_current).Normalize();
            if (next == _current) return;
            _current = next;
        }
        _saver.MarkDirty();
        Changed?.Invoke();
    }

    public bool Flush() => _saver.Flush();

    public void Dispose() => _saver.Dispose();

    private void Save()
    {
        if (_unreadFileExists)
        {
            if (File.Exists(_path)) File.Copy(_path, _path + ".bad", overwrite: true);
            _unreadFileExists = false;
        }
        JsonFile.WriteAtomic(_path, _current);
    }

    private AppSettings Load(string path)
    {
        for (var attempt = 0; File.Exists(path); attempt++)
        {
            try
            {
                return JsonFile.Read<AppSettings>(path).Normalize();
            }
            catch (InvalidDataException)
            {
                JsonFile.Quarantine(path);
                break;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Virüs tarayıcı veya eşitleme aracı dosyayı kısa süre kilitlemiş olabilir.
                if (attempt < 10)
                {
                    Thread.Sleep(100);
                    continue;
                }
                _unreadFileExists = true;
                break;
            }
        }
        return new AppSettings().Normalize();
    }
}
