using MiniPrint.Core.Models;

namespace MiniPrint.Core.Labels;

/// <summary>Posição de uma etiqueta dentro da tira impressa.</summary>
public sealed record LabelPlacement(
    int LabelIndex,
    int X,
    int Y,
    int StartLine,
    int EndLine)
{
    public int Width { get; init; }

    public int Height { get; init; }
}

/// <summary>Resultado da composição da tira: bitmap final e mapa das etiquetas.</summary>
public sealed class LabelSheetPlan
{
    public required MonochromeBitmap Sheet { get; init; }

    public required IReadOnlyList<LabelPlacement> Placements { get; init; }

    public required int LeadOffsetPoints { get; init; }

    public required int GapVerticalPoints { get; init; }

    public required int HeightPoints { get; init; }

    public int LabelCount => Placements.Count;

    /// <summary>
    /// Etiqueta que está sendo impressa em uma determinada linha. Devolve -1
    /// quando a linha cai no espaço entre etiquetas (ou antes da primeira).
    /// </summary>
    public int LabelIndexAtLine(int line)
    {
        foreach (var placement in Placements)
        {
            if (line >= placement.StartLine && line < placement.EndLine)
            {
                return placement.LabelIndex;
            }
        }

        return -1;
    }

    /// <summary>Converte o total de linhas enviadas em progresso por etiqueta.</summary>
    public string DescribeProgress(int linesSent)
    {
        if (Placements.Count == 0)
        {
            return string.Empty;
        }

        var index = LabelIndexAtLine(Math.Clamp(linesSent - 1, 0, int.MaxValue));
        if (index < 0)
        {
            return $"Preparando {(Placements.Count == 1 ? "a etiqueta" : "as etiquetas")} " +
                   $"({linesSent}/{HeightPoints} linhas)";
        }

        return $"Etiqueta {index + 1} de {Placements.Count} ({linesSent}/{HeightPoints} linhas)";
    }
}

/// <summary>
/// Monta a tira de etiquetas: posiciona cada etiqueta já renderizada na tira
/// que será enviada ao cabeçote, respeitando colunas, espaçamentos e o
/// deslocamento inicial do rolo.
///
/// A tira é exatamente um <see cref="MonochromeBitmap"/> de largura igual ao
/// cabeçote: o mesmo tipo usado por texto, imagem e modelos. Não existe um
/// segundo caminho de impressão.
/// </summary>
public static class LabelSheetComposer
{
    /// <summary>Máximo de linhas por trabalho (≈ 3 m de papel a 8 pontos/mm).</summary>
    public const int MaxSheetLines = 24000;

    public static LabelSheetPlan Compose(
        LabelGeometry geometry,
        IReadOnlyList<MonochromeBitmap> labels)
    {
        ArgumentNullException.ThrowIfNull(geometry);
        ArgumentNullException.ThrowIfNull(labels);

        if (labels.Count == 0)
        {
            throw new ArgumentException("Nenhuma etiqueta para compor a tira.", nameof(labels));
        }

        if (geometry.WidthPoints <= 0 || geometry.HeightPoints <= 0)
        {
            throw new ArgumentException("As dimensões da etiqueta precisam ser positivas.", nameof(geometry));
        }

        if (!geometry.FitsHead)
        {
            throw new ArgumentException(
                $"A linha de etiquetas não cabe no cabeçote de {geometry.HeadWidthPoints} pontos.",
                nameof(geometry));
        }

        var height = geometry.SheetHeight(labels.Count);
        if (height > MaxSheetLines)
        {
            throw new ArgumentException(
                $"A tira tem {height} linhas e passa do máximo de {MaxSheetLines} por trabalho. " +
                "Divida a impressão em lotes menores.",
                nameof(labels));
        }

        foreach (var label in labels)
        {
            if (label.Width > geometry.WidthPoints || label.Height > geometry.HeightPoints)
            {
                throw new ArgumentException(
                    $"Uma etiqueta de {label.Width}×{label.Height} pontos não cabe na área de " +
                    $"{geometry.WidthPoints}×{geometry.HeightPoints} pontos.", nameof(labels));
            }
        }

        var stride = (geometry.HeadWidthPoints + 7) / 8;
        var bits = new byte[stride * height];
        var placements = new List<LabelPlacement>(labels.Count);

        for (var index = 0; index < labels.Count; index++)
        {
            var x = geometry.LabelX(index);
            var y = geometry.LabelY(index);

            // A renderização pode devolver uma etiqueta ligeiramente menor que a
            // área (ex.: margens). Ela é desenhada no canto superior esquerdo da
            // área da etiqueta, alinhada à margem esquerda do desenho.
            Blit(labels[index], bits, stride, x, y, geometry.HeadWidthPoints);

            placements.Add(new LabelPlacement(
                index,
                x,
                y,
                y,
                y + geometry.HeightPoints)
            {
                Width = geometry.WidthPoints,
                Height = geometry.HeightPoints,
            });
        }

        return new LabelSheetPlan
        {
            Sheet = new MonochromeBitmap(geometry.HeadWidthPoints, height, bits),
            Placements = placements,
            LeadOffsetPoints = geometry.LeadOffsetPoints,
            GapVerticalPoints = geometry.GapVerticalPoints,
            HeightPoints = height,
        };
    }

    /// <summary>Copia os pontos pretos da etiqueta para a tira, recortando nas bordas.</summary>
    private static void Blit(
        MonochromeBitmap source,
        byte[] destinationBits,
        int destinationStride,
        int offsetX,
        int offsetY,
        int destinationWidth)
    {
        var sourceStride = source.Stride;
        for (var y = 0; y < source.Height; y++)
        {
            var targetRow = y + offsetY;
            var sourceRow = y * sourceStride;

            for (var x = 0; x < source.Width; x++)
            {
                var sourceByte = source.Bits[sourceRow + (x >> 3)];
                if (((sourceByte >> (7 - (x & 7))) & 1) == 0)
                {
                    continue;
                }

                var targetColumn = x + offsetX;
                if (targetColumn < 0 || targetColumn >= destinationWidth)
                {
                    continue;
                }

                destinationBits[(targetRow * destinationStride) + (targetColumn >> 3)] |=
                    (byte)(0x80 >> (targetColumn & 7));
            }
        }
    }
}
