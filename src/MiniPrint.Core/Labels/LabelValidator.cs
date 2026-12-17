using System.Text;
using MiniPrint.Core.Templates;

namespace MiniPrint.Core.Labels;

/// <summary>Resultado da checagem de uma etiqueta antes de imprimir.</summary>
public sealed record LabelCheckResult(IReadOnlyList<string> Errors, IReadOnlyList<string> Warnings)
{
    public bool IsValid => Errors.Count == 0;

    public bool HasWarnings => Warnings.Count > 0;

    public string Summary
    {
        get
        {
            if (Errors.Count > 0)
            {
                return string.Join(" ", Errors);
            }

            return Warnings.Count == 0
                ? "Etiqueta pronta para imprimir."
                : string.Join(" ", Warnings);
        }
    }
}

/// <summary>
/// Estimativas de largura de código de barras, em módulos. São usadas para
/// avisar quando o código não cabe na caixa do elemento antes de gerar o
/// raster — nada é "simulado": a renderização real usa a mesma codificação.
/// </summary>
public static class BarcodeMath
{
    /// <summary>Largura aproximada do símbolo em módulos (sem zona de silêncio).</summary>
    public static int EstimateModules(BarcodeSymbology symbology, string? content)
    {
        var text = content ?? string.Empty;
        return symbology switch
        {
            // 3 barras + 7 espaços por caractere = 13 módulos, incluindo o
            // espaço entre caracteres. Start/stop: 12 módulos cada.
            BarcodeSymbology.Code39 => 24 + (Math.Max(1, text.Length) * 13),

            // Código de 3 caracteres (start, dados, checksum, stop): ~11 por
            // caractere de dados mais os fixos. Estimativa conservadora.
            BarcodeSymbology.Code128 => 35 + (Math.Max(1, text.Length) * 11),

            // EAN-13: 95 módulos fixos; EAN-8: 67 módulos fixos.
            BarcodeSymbology.Ean13 => 95,
            BarcodeSymbology.Ean8 => 67,
            _ => 95,
        };
    }

    /// <summary>Verdadeiro quando o conteúdo é válido para a simbologia.</summary>
    public static bool IsValidContent(BarcodeSymbology symbology, string? content, out string? error)
    {
        var text = (content ?? string.Empty).Trim();
        error = null;

        switch (symbology)
        {
            case BarcodeSymbology.Ean13:
                if (!IsDigits(text) || text.Length is not (12 or 13))
                {
                    error = "O EAN-13 aceita 12 dígitos (o verificador é calculado) ou 13 com verificador.";
                    return false;
                }

                if (text.Length == 13 && !HasValidCheckDigit(text))
                {
                    error = "O dígito verificador do EAN-13 não confere.";
                    return false;
                }

                return true;

            case BarcodeSymbology.Ean8:
                if (!IsDigits(text) || text.Length is not (7 or 8))
                {
                    error = "O EAN-8 aceita 7 dígitos (o verificador é calculado) ou 8 com verificador.";
                    return false;
                }

                if (text.Length == 8 && !HasValidCheckDigit(text))
                {
                    error = "O dígito verificador do EAN-8 não confere.";
                    return false;
                }

                return true;

            case BarcodeSymbology.Code39:
                if (text.Length == 0)
                {
                    error = "Informe o conteúdo do código de barras.";
                    return false;
                }

                foreach (var c in text)
                {
                    if (c < 32 || c > 126)
                    {
                        error = "O Code 39 aceita apenas caracteres ASCII imprimíveis.";
                        return false;
                    }
                }

                return true;

            case BarcodeSymbology.Code128:
                if (text.Length == 0)
                {
                    error = "Informe o conteúdo do código de barras.";
                    return false;
                }

                foreach (var c in text)
                {
                    if (c < 32 || c > 126)
                    {
                        error = "O Code 128 aceita apenas caracteres ASCII imprimíveis.";
                        return false;
                    }
                }

                return true;

            default:
                return true;
        }
    }

    /// <summary>Calcula o dígito verificador de EAN (GTIN-13/GTIN-8).</summary>
    public static int ComputeCheckDigit(string digitsWithoutCheck)
    {
        var sum = 0;
        var weight = 3;
        for (var i = digitsWithoutCheck.Length - 1; i >= 0; i--)
        {
            var digit = digitsWithoutCheck[i] - '0';
            if (digit is < 0 or > 9)
            {
                return -1;
            }

            sum += digit * weight;
            weight = weight == 3 ? 1 : 3;
        }

        return (10 - (sum % 10)) % 10;
    }

    private static bool HasValidCheckDigit(string digits)
    {
        var body = digits[..^1];
        var check = digits[^1] - '0';
        return ComputeCheckDigit(body) == check;
    }

    private static bool IsDigits(string text) => text.Length > 0 && text.All(char.IsAsciiDigit);
}

/// <summary>
/// Verificações de uma etiqueta antes de imprimir: limites físicos, margens
/// de segurança, legibilidade e coerência dos códigos. É a mesma checagem
/// usada pelo editor e pela tela de impressão.
/// </summary>
public static class LabelValidator
{
    /// <summary>Fonte mínima considerada legível em impressão térmica (pontos).</summary>
    public const double MinimumFontSize = 6.0;

    /// <summary>Espessura mínima de traço confiável (pontos).</summary>
    public const int MinimumStrokeThickness = 2;

    /// <summary>Densidade mínima de módulos por ponto para código de barras legível.</summary>
    public const double MinimumDotsPerModule = 1.5;

    public static LabelCheckResult Check(
        DocumentTemplate template,
        LabelGeometry geometry,
        bool warnUnresolvedFields = false)
    {
        var errors = new List<string>();
        var warnings = new List<string>();

        var layout = template.Layout;
        if (layout is null)
        {
            errors.Add("A etiqueta não tem layout visual.");
            return new LabelCheckResult(errors, warnings);
        }

        if (layout.Width != geometry.WidthPoints || layout.Height != geometry.HeightPoints)
        {
            warnings.Add(
                $"O desenho foi feito para {layout.Width}×{layout.Height} pontos e a área da " +
                $"etiqueta é {geometry.WidthPoints}×{geometry.HeightPoints} pontos.");
        }

        if (layout.Elements.Count == 0)
        {
            errors.Add("A etiqueta está vazia: adicione ao menos um elemento.");
        }

        var contentLeft = geometry.MarginLeftPoints;
        var contentTop = geometry.MarginTopPoints;
        var contentRight = geometry.WidthPoints - geometry.MarginRightPoints;
        var contentBottom = geometry.HeightPoints - geometry.MarginBottomPoints;

        foreach (var element in layout.Elements)
        {
            if (!element.Visible)
            {
                continue;
            }

            if (element.X < 0 || element.Y < 0 ||
                element.Right > geometry.WidthPoints || element.Bottom > geometry.HeightPoints)
            {
                errors.Add(
                    $"\"{element.Name}\" passa da área da etiqueta " +
                    $"({element.Right}×{element.Bottom} > {geometry.WidthPoints}×{geometry.HeightPoints} pontos).");
            }
            else if (element.X < contentLeft || element.Y < contentTop ||
                     element.Right > contentRight || element.Bottom > contentBottom)
            {
                warnings.Add($"\"{element.Name}\" invade a margem de segurança da etiqueta.");
            }

            if (element.ShowsText && element.FontSize < MinimumFontSize && !string.IsNullOrWhiteSpace(element.Text))
            {
                warnings.Add(
                    $"\"{element.Name}\" usa fonte de {element.FontSize:0.#} pt; " +
                    $"abaixo de {MinimumFontSize:0.#} pt o texto pode não sair legível.");
            }

            if ((element.IsLine || element.IsRectangle) && element.Thickness < MinimumStrokeThickness)
            {
                warnings.Add(
                    $"\"{element.Name}\" tem traço de {element.Thickness} ponto(s); " +
                    "traços muito finos podem falhar na impressão térmica.");
            }

            if (!element.IsCode)
            {
                continue;
            }

            CheckCode(element, errors, warnings, warnUnresolvedFields);
        }

        return new LabelCheckResult(errors, warnings);
    }

    private static void CheckCode(
        LayoutElement element,
        List<string> errors,
        List<string> warnings,
        bool warnUnresolvedFields)
    {
        if (string.IsNullOrWhiteSpace(element.BarcodeContent))
        {
            errors.Add($"\"{element.Name}\" está sem conteúdo.");
            return;
        }

        // Campos ainda não resolvidos são esperados: no editor eles são apenas
        // avisados; na impressão os valores já estão preenchidos e validados.
        if (element.BarcodeContent.Contains("{{", StringComparison.Ordinal))
        {
            if (warnUnresolvedFields)
            {
                warnings.Add($"\"{element.Name}\" usa campo dinâmico; o código só existe depois de preencher.");
            }

            return;
        }

        if (element.IsQrCode)
        {
            var side = Math.Min(element.Width, element.Height);
            if (side < 42)
            {
                warnings.Add(
                    $"\"{element.Name}\" tem {side} pontos de lado; abaixo de 42 pontos " +
                    "(21 módulos com 2 pontos cada) o QR Code fica difícil de ler.");
            }

            if (!string.IsNullOrEmpty(element.BarcodeContent) &&
                Encoding.UTF8.GetByteCount(element.BarcodeContent) > 1273)
            {
                errors.Add($"\"{element.Name}\": o conteúdo passa do limite de um QR Code.");
            }

            return;
        }

        if (!BarcodeMath.IsValidContent(element.BarcodeSymbology, element.BarcodeContent, out var contentError))
        {
            errors.Add($"\"{element.Name}\": {contentError}");
            return;
        }

        var modules = BarcodeMath.EstimateModules(element.BarcodeSymbology, element.BarcodeContent);
        var usable = element.Width - (element.BarcodeMargin * 2);
        if (usable <= 0)
        {
            errors.Add($"\"{element.Name}\" não tem largura útil para as barras.");
            return;
        }

        var dotsPerModule = usable / (double)modules;
        if (dotsPerModule < 1.0)
        {
            errors.Add(
                $"\"{element.Name}\": as barras não cabem em {element.Width} pontos " +
                $"({modules} módulos). Aumente a largura ou reduza o conteúdo.");
        }
        else if (dotsPerModule < MinimumDotsPerModule)
        {
            warnings.Add(
                $"\"{element.Name}\": cerca de {dotsPerModule:0.0} ponto(s) por módulo. " +
                "Na impressão térmica, use ao menos 2 pontos por módulo.");
        }

        if (element.Height < 24)
        {
            warnings.Add($"\"{element.Name}\" tem apenas {element.Height} pontos de altura; " +
                         "o leitor pode não enxergar as barras.");
        }
    }
}
