using SkiaSharp;

namespace CheckingService.Services;

/// <summary>Содержимое сохранённой фотографии и её MIME-тип.</summary>
public record PhotoFile(byte[] Content, string ContentType);

/// <summary>Файл в фотохранилище для периодической сверки с БД.</summary>
public record ListedPhotoFile(string FileName, DateTime LastWriteUtc);

/// <summary>Хранение и проверка фотографий решений: всё общение с файловой системой.</summary>
public interface IPhotoStorage
{
    bool IsValid(byte[] bytes, string extension);
    string Save(byte[] bytes, string extension);
    /// <summary>Читает версию фото; null — файла нет. Физический путь наружу не передаётся.</summary>
    PhotoFile? Open(string? filename);
    void TryDelete(string? filename);
    IReadOnlyList<ListedPhotoFile> ListFiles();
}

public class PhotoStorage(IWebHostEnvironment environment) : IPhotoStorage
{
    private const int MaxSide = 8192;
    private const long MaxPixels = 25_000_000;

    private string PhotoDirectory => Path.Combine(environment.ContentRootPath, "photos");

    /* Проверка изображения до декодирования: заголовок читает SKCodec, размеры берутся из него.
       Так «бомба распаковки» (крошечный файл с гигантскими размерами) отклоняется без выделения памяти. */
    public bool IsValid(byte[] bytes, string extension)
    {
        using var stream = new MemoryStream(bytes);
        using var codec = SKCodec.Create(stream);
        if (codec == null || codec.EncodedFormat != (extension == ".png" ? SKEncodedImageFormat.Png : SKEncodedImageFormat.Jpeg))
            return false;

        var info = codec.Info;
        if (info.Width <= 0 || info.Height <= 0) return false;
        if (info.Width > MaxSide || info.Height > MaxSide) return false;
        if ((long)info.Width * info.Height > MaxPixels) return false;

        using var bitmap = SKBitmap.Decode(bytes);
        return bitmap != null && bitmap.Width > 0 && bitmap.Height > 0
            && bitmap.Width <= MaxSide && bitmap.Height <= MaxSide;
    }

    public string Save(byte[] bytes, string extension)
    {
        Directory.CreateDirectory(PhotoDirectory);
        var filename = $"{Guid.NewGuid():N}{extension}";
        // Сначала временный файл и атомарный Move: аварийное завершение во время записи
        // оставляет только устаревший *.tmp, который периодическая сверка удалит как orphan.
        var temporary = Path.Combine(PhotoDirectory, filename + ".tmp");
        File.WriteAllBytes(temporary, bytes);
        File.Move(temporary, Path.Combine(PhotoDirectory, filename));
        return filename;
    }

    public IReadOnlyList<ListedPhotoFile> ListFiles()
    {
        if (!Directory.Exists(PhotoDirectory)) return Array.Empty<ListedPhotoFile>();
        return Directory.GetFiles(PhotoDirectory)
            .Select(path => new ListedPhotoFile(Path.GetFileName(path), File.GetLastWriteTimeUtc(path)))
            .ToList();
    }

    public PhotoFile? Open(string? filename)
    {
        var path = ExistingPath(filename);
        if (path == null) return null;
        return new PhotoFile(File.ReadAllBytes(path),
            Path.GetExtension(path).ToLowerInvariant() == ".png" ? "image/png" : "image/jpeg");
    }

    private string? ExistingPath(string? filename)
    {
        if (string.IsNullOrEmpty(filename)) return null;
        var path = Path.Combine(PhotoDirectory, Path.GetFileName(filename));
        return File.Exists(path) ? path : null;
    }

    public void TryDelete(string? filename)
    {
        var path = ExistingPath(filename);
        if (path == null) return;
        try { File.Delete(path); } catch { /* устаревший файл можно удалить позднее */ }
    }
}
