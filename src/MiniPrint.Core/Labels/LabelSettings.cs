using System.Globalization;
using MiniPrint.Core.Configuration;
using MiniPrint.Core.Templates;

namespace MiniPrint.Core.Labels;

/// <summary>Modo de papel selecionado na interface.</summary>
public enum PaperMode
{
    /// <summary>Papel térmico comum (texto, imagem, modelos).</summary>
    Convencional,

    /// <summary>Papel térmico adesivo (etiquetas).</summary>
    Adesivo,
}

/// <summary>Como as etiquetas serão preenchidas no lote.</summary>
public enum LabelBatchMode
{
    /// <summary>Todas as etiquetas com o mesmo conteúdo.</summary>
    Iguais,

    /// <summary>Cada linha da lista gera uma etiqueta com o seu conteúdo.</summary>
    Lista,
}

/// <summary>
/// Configurações do modo adesivo, persistidas em <c>settings.json</c>. São
/// apenas parâmetros reais do raster ou do protocolo (energia, velocidade,
/// avanço, limiar e inversão); nada aqui é decorativo.
/// </summary>
public sealed class LabelPrintSettings
{
    /// <summary>Último formato usado, para reabrir na mesma configuração.</summary>
    public Guid? LastFormatId { get; set; }

    /// <summary>Energia térmica do trabalho de etiqueta (comando 0xAF).</summary>
    public ushort Energy { get; set; } = 0x6000;

    /// <summary>Velocidade do comando 0xBD (menor = mais rápido).</summary>
    public byte Speed { get; set; } = 32;

    /// <summary>
    /// Avanço final em pontos (comando 0xA1), somado às linhas já impressas.
    /// Zero usa a configuração global (FeedLines + margem de segurança).
    /// </summary>
    public int FinalFeedPoints { get; set; }

    /// <summary>Limiar de binarização do desenho (texto e traços).</summary>
    public int Threshold { get; set; } = 180;

    public double Brightness { get; set; } = 1.0;

    public double Contrast { get; set; } = 1.0;

    /// <summary>Inverte preto e branco no raster final.</summary>
    public bool Invert { get; set; }

    /// <summary>Guarda os valores preenchidos no histórico quando ligado.</summary>
    public bool StoreDataInHistory { get; set; }

    public LabelPrintSettings Clone() => (LabelPrintSettings)MemberwiseClone();

    /// <summary>Valida os limites físicos aceitos pelo protocolo.</summary>
    public void Normalize()
    {
        Threshold = Math.Clamp(Threshold, 1, 254);
        Brightness = Math.Clamp(Math.Round(Brightness, 2), 0.4, 1.6);
        Contrast = Math.Clamp(Math.Round(Contrast, 2), 0.4, 2.0);
        FinalFeedPoints = Math.Clamp(FinalFeedPoints, 0, 0xFFFF);
        Speed = (byte)Math.Clamp((int)Speed, 1, 255);
    }
}

/// <summary>Uma etiqueta do lote: nome, cópias e os valores dos campos.</summary>
public sealed class LabelBatchEntry
{
    public string Name { get; set; } = string.Empty;

    /// <summary>Cópias desta etiqueta, além da quantidade geral do lote.</summary>
    public int Copies { get; set; } = 1;

    public Dictionary<string, string> Values { get; set; } =
        new(StringComparer.OrdinalIgnoreCase);

    public LabelBatchEntry Clone() => new()
    {
        Name = Name,
        Copies = Copies,
        Values = new Dictionary<string, string>(Values, StringComparer.OrdinalIgnoreCase),
    };

    /// <summary>Resumo curto para a lista da interface.</summary>
    public string Describe(IReadOnlyList<TemplateField> fields)
    {
        if (!string.IsNullOrWhiteSpace(Name))
        {
            return Name;
        }

        var parts = fields
            .Select(f => Values.TryGetValue(f.Key, out var v) ? v : null)
            .Where(v => !string.IsNullOrWhiteSpace(v))
            .Take(2)
            .Select(v => v!)
            .ToList();

        return parts.Count == 0 ? "Etiqueta em branco" : string.Join(" · ", parts);
    }
}

/// <summary>Parâmetros de repetição e numeração do lote.</summary>
public sealed class LabelPrintOptions
{
    /// <summary>Cópias aplicadas a cada etiqueta do lote.</summary>
    public int CopiesPerEntry { get; set; } = 1;

    /// <summary>Substitui um campo por uma numeração sequencial.</summary>
    public bool Sequential { get; set; }

    /// <summary>Chave do campo que recebe o número.</summary>
    public string? SequentialFieldKey { get; set; }

    public int SequentialStart { get; set; } = 1;

    public int SequentialStep { get; set; } = 1;

    /// <summary>Quantidade mínima de dígitos (zeros à esquerda).</summary>
    public int SequentialDigits { get; set; } = 1;

    public string SequentialPrefix { get; set; } = string.Empty;

    public string SequentialSuffix { get; set; } = string.Empty;

    public int NormalizedCopies => Math.Clamp(CopiesPerEntry <= 0 ? 1 : CopiesPerEntry, 1, 100);
}

/// <summary>Resultado da expansão do lote (valores finais, um por etiqueta impressa).</summary>
public sealed class LabelBatchExpansion
{
    public required IReadOnlyList<IReadOnlyDictionary<string, string>> Labels { get; init; }

    public required IReadOnlyList<string> Errors { get; init; }

    public bool IsValid => Errors.Count == 0 && Labels.Count > 0;
}

/// <summary>
/// Expande o lote: aplica cópias, numeração sequencial e valida os campos
/// obrigatórios. Toda a lógica fica testável fora da interface.
/// </summary>
public static class LabelBatchPlanner
{
    /// <summary>
    /// Limite por trabalho. Acima disso o envio fica longo demais e o rolo pode
    /// sair do alinhamento; a interface orienta dividir em lotes.
    /// </summary>
    public const int MaxLabelsPerJob = 250;

    public static LabelBatchExpansion Expand(
        DocumentTemplate template,
        IReadOnlyList<LabelBatchEntry> entries,
        LabelPrintOptions options)
    {
        ArgumentNullException.ThrowIfNull(template);
        ArgumentNullException.ThrowIfNull(entries);
        ArgumentNullException.ThrowIfNull(options);

        var errors = new List<string>();
        var result = new List<IReadOnlyDictionary<string, string>>();

        if (entries.Count == 0)
        {
            errors.Add("Adicione ao menos uma etiqueta ao lote.");
            return new LabelBatchExpansion { Labels = result, Errors = errors };
        }

        if (entries.Count > MaxLabelsPerJob)
        {
            errors.Add($"O lote tem {entries.Count} etiquetas; o máximo por trabalho é " +
                       $"{MaxLabelsPerJob}. Divida em lotes menores.");
        }

        TemplateField? sequentialField = null;
        if (options.Sequential)
        {
            if (string.IsNullOrWhiteSpace(options.SequentialFieldKey))
            {
                errors.Add("Escolha o campo que recebe a numeração sequencial.");
            }
            else
            {
                sequentialField = template.FindField(options.SequentialFieldKey);
                if (sequentialField is null)
                {
                    errors.Add($"O campo \"{options.SequentialFieldKey}\" não existe no modelo.");
                }
            }
        }

        var copies = options.NormalizedCopies;
        var printed = 0;

        foreach (var entry in entries)
        {
            var entryCopies = Math.Max(1, entry.Copies);
            var total = entryCopies * copies;

            if (printed + total > MaxLabelsPerJob)
            {
                errors.Add(
                    $"O lote passa do máximo de {MaxLabelsPerJob} etiquetas. " +
                    "Reduza a quantidade ou divida em lotes menores.");
                break;
            }

            // Valida os valores antes de enviar qualquer coisa ao hardware.
            foreach (var field in template.Fields)
            {
                entry.Values.TryGetValue(field.Key, out var raw);
                var error = TemplateFieldFormatter.Validate(field, raw);
                if (error is not null)
                {
                    errors.Add(
                        $"Etiqueta \"{entry.Describe(template.Fields)}\": campo " +
                        $"\"{(string.IsNullOrWhiteSpace(field.Label) ? field.Key : field.Label)}\" — {error}");
                    break;
                }
            }

            if (errors.Count > 0)
            {
                break;
            }

            for (var copy = 0; copy < total; copy++)
            {
                var values = new Dictionary<string, string>(
                    entry.Values,
                    StringComparer.OrdinalIgnoreCase);

                if (sequentialField is not null)
                {
                    values[sequentialField.Key] = FormatNumber(
                        options.SequentialStart + (printed * options.SequentialStep),
                        options.SequentialDigits,
                        options.SequentialPrefix,
                        options.SequentialSuffix);
                }

                result.Add(values);
                printed++;
            }
        }

        return new LabelBatchExpansion { Labels = result, Errors = errors };
    }

    /// <summary>Formata o número sequencial com zeros à esquerda e prefixo/sufixo.</summary>
    public static string FormatNumber(int value, int digits, string prefix, string suffix)
    {
        var width = Math.Clamp(digits, 1, 12);
        var number = value.ToString("D" + width, CultureInfo.InvariantCulture);
        return (prefix ?? string.Empty) + number + (suffix ?? string.Empty);
    }

    /// <summary>Valores de uma etiqueta pronta para exibir no resumo da lista.</summary>
    public static string DescribeValues(
        DocumentTemplate template,
        IReadOnlyDictionary<string, string> values,
        int maxLength = 70)
    {
        var parts = new List<string>();
        foreach (var field in template.Fields)
        {
            if (!values.TryGetValue(field.Key, out var raw) || string.IsNullOrWhiteSpace(raw))
            {
                continue;
            }

            var formatted = TemplateFieldFormatter.Format(field, raw);
            if (!string.IsNullOrWhiteSpace(formatted))
            {
                parts.Add(formatted);
            }

            if (parts.Count == 2)
            {
                break;
            }
        }

        var text = parts.Count == 0 ? "Sem valores" : string.Join(" · ", parts);
        return text.Length <= maxLength ? text : text[..maxLength] + "…";
    }
}
