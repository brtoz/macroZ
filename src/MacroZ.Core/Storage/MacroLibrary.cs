using MacroZ.Core.Models;

namespace MacroZ.Core.Storage;

/// <summary>Makroları bellekte tutar ve her birini kendi JSON dosyasına otomatik kaydeder.</summary>
public sealed class MacroLibrary : IDisposable
{
    private readonly string _folder;
    private readonly DebouncedSaver _saver;
    private readonly Lock _gate = new();
    private readonly Dictionary<Guid, Macro> _macros = [];
    private readonly HashSet<Guid> _dirty = [];
    private readonly HashSet<Guid> _deleted = [];

    public event Action? Changed;
    public event Action<Exception>? SaveFailed;

    public MacroLibrary(string folder)
    {
        _folder = folder;
        _saver = new DebouncedSaver(SavePending, TimeSpan.FromMilliseconds(500));
        _saver.Failed += ex => SaveFailed?.Invoke(ex);
        Load();
    }

    /// <summary>Son değişen önce.</summary>
    public IReadOnlyList<Macro> All
    {
        get { lock (_gate) return [.. _macros.Values.OrderByDescending(m => m.ModifiedAt)]; }
    }

    public Macro? Get(Guid id)
    {
        lock (_gate) return _macros.GetValueOrDefault(id);
    }

    public Macro Create(MacroKind kind, string name, IReadOnlyList<MacroStep>? steps = null) =>
        Add(new Macro { Kind = kind, Name = name, Steps = steps ?? [] });

    public Macro Add(Macro macro)
    {
        lock (_gate)
        {
            if (_macros.ContainsKey(macro.Id)) macro = macro with { Id = Guid.NewGuid() };
            macro = MacroLimits.Normalize(macro) with { ModifiedAt = DateTimeOffset.UtcNow };
            macro = macro with { Name = GetUniqueName(macro.Name) };
            Store(macro);
        }
        Notify();
        return macro;
    }

    /// <summary>Makro silinmişse hiçbir şey yapmaz.</summary>
    public void Update(Guid id, Func<Macro, Macro> change)
    {
        lock (_gate)
        {
            if (!_macros.TryGetValue(id, out var existing)) return;
            var next = change(existing);
            // Adımlar değişmediyse aynı liste korunur: yeniden doğrulama gerekmez, arayüz de listeyi yeniden kurmaz.
            var sameSteps = ReferenceEquals(next.Steps, existing.Steps);
            next = MacroLimits.Normalize(sameSteps ? next with { Steps = [] } : next) with { Id = id, ModifiedAt = DateTimeOffset.UtcNow };
            Store(sameSteps ? next with { Steps = existing.Steps } : next);
        }
        Notify();
    }

    public bool Remove(Guid id)
    {
        lock (_gate)
        {
            if (!_macros.Remove(id)) return false;
            _dirty.Remove(id);
            _deleted.Add(id);
        }
        Notify();
        return true;
    }

    public Macro? Duplicate(Guid id) =>
        Get(id) is { } source ? Add(source with { Id = Guid.NewGuid() }) : null;

    /// <exception cref="InvalidDataException">Dosya geçerli bir MacroZ makrosu değilse.</exception>
    /// <exception cref="IOException">Dosya okunamazsa.</exception>
    public Macro Import(string path)
    {
        if (new FileInfo(path).Length > MacroLimits.MaxFileBytes) throw new InvalidDataException("File is too large.");
        return Add(JsonFile.Read<Macro>(path) with { Id = Guid.NewGuid() });
    }

    public void Export(Guid id, string path)
    {
        if (Get(id) is { } macro) JsonFile.WriteAtomic(path, macro);
    }

    public bool Flush() => _saver.Flush();

    public void Dispose() => _saver.Dispose();

    private void Store(Macro macro)
    {
        _macros[macro.Id] = macro;
        _dirty.Add(macro.Id);
    }

    private void Notify()
    {
        _saver.MarkDirty();
        Changed?.Invoke();
    }

    private string GetUniqueName(string name)
    {
        bool Taken(string n) => _macros.Values.Any(m => string.Equals(m.Name, n, StringComparison.CurrentCultureIgnoreCase));
        if (!Taken(name)) return name;
        for (var i = 2; ; i++)
            if (!Taken($"{name} ({i})")) return $"{name} ({i})";
    }

    private string GetPath(Guid id) => Path.Combine(_folder, $"{id:N}.json");

    private void SavePending()
    {
        Macro[] save;
        Guid[] delete;
        lock (_gate)
        {
            save = [.. _dirty.Select(id => _macros[id])];
            delete = [.. _deleted];
        }

        // Tek bir yazılamayan dosya diğer makroların kaydedilmesini veya silinmesini engellememeli.
        Exception? error = null;
        void Try(Action action)
        {
            try { action(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { error ??= ex; }
        }

        // Bir makro yalnızca diske gerçekten yazıldıktan sonra temiz sayılır.
        foreach (var macro in save) Try(() =>
        {
            JsonFile.WriteAtomic(GetPath(macro.Id), macro);
            lock (_gate)
                if (_macros.TryGetValue(macro.Id, out var current) && ReferenceEquals(current, macro)) _dirty.Remove(macro.Id);
        });
        foreach (var id in delete) Try(() =>
        {
            File.Delete(GetPath(id));
            lock (_gate) _deleted.Remove(id);
        });
        if (error is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(error);
    }

    private void Load()
    {
        if (!Directory.Exists(_folder)) return;
        foreach (var path in Directory.EnumerateFiles(_folder, "*.json").ToArray())
        {
            try
            {
                var macro = MacroLimits.Normalize(JsonFile.Read<Macro>(path));
                // Kimlik dosya adından gelir; elle kopyalanan dosyalar birbirini ezmesin.
                if (!Guid.TryParseExact(Path.GetFileNameWithoutExtension(path), "N", out var id))
                {
                    id = Guid.NewGuid();
                    File.Move(path, GetPath(id)); // yoksa düzenleme ve silme bu dosyayı bulamaz
                }
                _macros[id] = macro with { Id = id };
            }
            catch (InvalidDataException) { JsonFile.Quarantine(path); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }
}
