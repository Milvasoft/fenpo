using System.Text.Json;
using System.Text.Json.Serialization;
using Fenpo.Core.Storage;

namespace Fenpo.Core.Settings;

/// <summary>
/// Settings store backed by a JSON file. A damaged file is replaced by its copy from before the last change; without
/// one, or without a file, the defaults apply.
/// </summary>
public sealed class JsonSettingsStore : ISettingsStore
{
    private static readonly JsonSerializerOptions _options = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly string _path;
    private readonly Lock _lock = new();
    private AppSettings _current;

    /// <summary>
    /// Initializes a new instance of the <see cref="JsonSettingsStore"/> class and loads <paramref name="path"/>.
    /// </summary>
    /// <param name="path">Full path of the settings file.</param>
    public JsonSettingsStore(string path)
    {
        _path = path;
        (var current, State) = SafeFile.Read(path, bytes => JsonSerializer.Deserialize<AppSettings>(bytes, _options));
        _current = current ?? new AppSettings();
    }

    /// <inheritdoc/>
    public event EventHandler<AppSettings>? Changed;

    /// <summary>
    /// Gets how reading the file went at start.
    /// </summary>
    public StoredFileState State { get; }

    /// <inheritdoc/>
    public AppSettings Current
    {
        get
        {
            lock (_lock)
            {
                return _current;
            }
        }
    }

    /// <inheritdoc/>
    public void Update(Func<AppSettings, AppSettings> change)
    {
        AppSettings updated;

        lock (_lock)
        {
            updated = change(_current);

            if (updated == _current)
            {
                return;
            }

            _current = updated;
            SafeFile.Write(_path, JsonSerializer.Serialize(updated, _options));
        }

        Changed?.Invoke(this, updated);
    }
}
