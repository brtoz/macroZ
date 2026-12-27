namespace MacroZ.Core.Storage;

/// <summary>Uygulamanın eski adıyla (MacroX) kaydedilmiş makro ve ayarları ilk açılışta devralır.</summary>
public static class LegacyData
{
    public const string FolderName = "MacroX";

    /// <summary>Yeni klasör zaten varsa hiçbir şey yapmaz. Eski klasör olduğu gibi kalır.</summary>
    /// <returns>Veri kopyalandıysa <c>true</c>.</returns>
    public static bool Adopt(string oldFolder, string newFolder)
    {
        if (Directory.Exists(newFolder) || !Directory.Exists(oldFolder)) return false;

        var staging = $"{newFolder}.{Guid.NewGuid():N}.tmp";
        try
        {
            Directory.CreateDirectory(Path.Combine(staging, "macros"));
            var settings = Path.Combine(oldFolder, "settings.json");
            if (File.Exists(settings)) File.Copy(settings, Path.Combine(staging, "settings.json"));
            var macros = Path.Combine(oldFolder, "macros");
            if (Directory.Exists(macros))
                foreach (var file in Directory.EnumerateFiles(macros, "*.json"))
                    File.Copy(file, Path.Combine(staging, "macros", Path.GetFileName(file)));
            Directory.Move(staging, newFolder); // yarım kopya hiçbir zaman gerçek klasör olarak görünmez
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            try { if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true); }
            catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException) { }
            return false;
        }
    }
}
