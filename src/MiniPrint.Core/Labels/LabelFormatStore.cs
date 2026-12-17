using System.Text.Json;
using System.Text.Json.Serialization;
using MiniPrint.Core.Configuration;

namespace MiniPrint.Core.Labels;

/// <summary>Persistência dos formatos de papel adesivo.</summary>
public interface ILabelFormatStore
{
    IReadOnlyList<LabelPaperFormat> Load();

    void Save(IReadOnlyList<LabelPaperFormat> formats);
}

/// <summary>
/// Armazenamento em JSON, com gravação atômica, no mesmo padrão dos modelos e
/// das configurações. Na primeira execução os formatos predefinidos são
/// semeados como cópias editáveis.
/// </summary>
public sealed class JsonLabelFormatStore : ILabelFormatStore
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly string _path;
    private readonly object _gate = new();

    public JsonLabelFormatStore(string? path = null)
    {
        _path = path ?? AppPaths.LabelFormatsFile;
    }

    public IReadOnlyList<LabelPaperFormat> Load()
    {
        lock (_gate)
        {
            try
            {
                if (!File.Exists(_path))
                {
                    return Array.Empty<LabelPaperFormat>();
                }

                var json = File.ReadAllText(_path);
                return JsonSerializer.Deserialize<List<LabelPaperFormat>>(json, Options)
                       ?? new List<LabelPaperFormat>();
            }
            catch (Exception)
            {
                // Arquivo corrompido não pode impedir o aplicativo de abrir.
                return Array.Empty<LabelPaperFormat>();
            }
        }
    }

    public void Save(IReadOnlyList<LabelPaperFormat> formats)
    {
        lock (_gate)
        {
            var directory = Path.GetDirectoryName(_path);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var json = JsonSerializer.Serialize(formats, Options);
            var temp = _path + ".tmp";
            File.WriteAllText(temp, json);
            File.Move(temp, _path, overwrite: true);
        }
    }
}
