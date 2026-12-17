using System.Globalization;

namespace MiniPrint.Core.Labels;

/// <summary>
/// Conversões entre milímetros e pontos de impressão.
///
/// A SC03h tem cabeçote de 384 pontos; 1 ponto = 0,125 mm, portanto
/// 8 pontos = 1 mm. Toda dimensão de etiqueta é configurada em milímetros e
/// convertida para pontos com arredondamento para o ponto mais próximo.
/// </summary>
public static class LabelUnits
{
    /// <summary>Pontos de impressão por milímetro (confirmado: 384 pontos = 48 mm).</summary>
    public const int DotsPerMillimeter = 8;

    /// <summary>Milímetros por ponto de impressão.</summary>
    public const double MillimetersPerDot = 0.125;

    /// <summary>Passo mínimo de configuração em milímetros (meio milímetro = 4 pontos).</summary>
    public const double StepMm = 0.5;

    /// <summary>Menor etiqueta aceita, em milímetros.</summary>
    public const double MinimumSizeMm = 5.0;

    /// <summary>Maior etiqueta aceita, em milímetros (rolo; 300 mm é folgado).</summary>
    public const double MaximumSizeMm = 300.0;

    /// <summary>Maior distância de avanço/entre-etiquetas aceita, em milímetros.</summary>
    public const double MaximumOffsetMm = 500.0;

    public static int MmToDots(double millimeters) =>
        (int)Math.Round(millimeters * DotsPerMillimeter, MidpointRounding.AwayFromZero);

    public static double DotsToMm(int dots) => dots * MillimetersPerDot;

    /// <summary>Converte e arredonda para o meio milímetro (4 pontos).</summary>
    public static double SnapMm(double millimeters) =>
        Math.Round(millimeters / StepMm, MidpointRounding.AwayFromZero) * StepMm;

    /// <summary>Formata milímetros sem casas decimais desnecessárias.</summary>
    public static string FormatMm(double millimeters) =>
        millimeters.ToString("0.##", CultureInfo.GetCultureInfo("pt-BR")) + " mm";

    /// <summary>Formata a dimensão em milímetros seguida dos pontos.</summary>
    public static string DescribeSize(int widthPoints, int heightPoints) =>
        $"{FormatMm(DotsToMm(widthPoints))} × {FormatMm(DotsToMm(heightPoints))} " +
        $"({widthPoints} × {heightPoints} pontos)";
}
