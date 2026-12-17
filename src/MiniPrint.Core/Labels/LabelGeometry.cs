using System.Text.Json.Serialization;

namespace MiniPrint.Core.Labels;

/// <summary>
/// Geometria de impressão das etiquetas, já convertida para pontos. É a única
/// estrutura usada pelo compositor da tira: nada aqui depende de milímetros.
/// </summary>
public sealed record LabelGeometry
{
    /// <summary>Largura física do cabeçote (384 pontos na SC03h).</summary>
    public int HeadWidthPoints { get; init; } = 384;

    public int WidthPoints { get; init; }

    public int HeightPoints { get; init; }

    public int MarginTopPoints { get; init; }

    public int MarginBottomPoints { get; init; }

    public int MarginLeftPoints { get; init; }

    public int MarginRightPoints { get; init; }

    /// <summary>Espaço entre etiquetas vizinhas na mesma linha.</summary>
    public int GapHorizontalPoints { get; init; }

    /// <summary>Espaço entre linhas de etiquetas.</summary>
    public int GapVerticalPoints { get; init; }

    /// <summary>Linhas em branco antes da primeira etiqueta.</summary>
    public int LeadOffsetPoints { get; init; }

    /// <summary>Deslocamento horizontal da primeira etiqueta no cabeçote.</summary>
    public int OffsetXPoints { get; init; }

    /// <summary>Etiquetas lado a lado por linha.</summary>
    public int Columns { get; init; } = 1;

    [JsonIgnore]
    public int ContentWidth => Math.Max(0, WidthPoints - MarginLeftPoints - MarginRightPoints);

    [JsonIgnore]
    public int ContentHeight => Math.Max(0, HeightPoints - MarginTopPoints - MarginBottomPoints);

    /// <summary>Quantidade de linhas de etiquetas necessárias para N etiquetas.</summary>
    public int RowsFor(int labelCount) =>
        labelCount <= 0 ? 0 : (labelCount + Math.Max(1, Columns) - 1) / Math.Max(1, Columns);

    public int LabelX(int index)
    {
        var column = Math.Max(1, Columns) == 1 ? 0 : index % Math.Max(1, Columns);
        return OffsetXPoints + (column * (WidthPoints + GapHorizontalPoints));
    }

    public int LabelY(int index)
    {
        var row = Math.Max(1, Columns) == 1 ? index : index / Math.Max(1, Columns);
        return LeadOffsetPoints + (row * (HeightPoints + GapVerticalPoints));
    }

    /// <summary>Altura total da tira impressa para N etiquetas.</summary>
    public int SheetHeight(int labelCount)
    {
        var rows = RowsFor(labelCount);
        if (rows == 0)
        {
            return LeadOffsetPoints;
        }

        return LeadOffsetPoints + (rows * HeightPoints) + ((rows - 1) * GapVerticalPoints);
    }

    /// <summary>Verdadeiro quando a etiqueta cabe inteira na largura do cabeçote.</summary>
    public bool FitsHead => OffsetXPoints >= 0
                            && WidthPoints > 0
                            && OffsetXPoints + (Columns * WidthPoints) +
                            ((Columns - 1) * GapHorizontalPoints) <= HeadWidthPoints;

    /// <summary>
    /// Uma margem é uma área de segurança: o conteúdo deve ficar dentro dela.
    /// Devolve o retângulo útil em pontos.
    /// </summary>
    [JsonIgnore]
    public (int X, int Y, int Width, int Height) ContentBounds =>
        (MarginLeftPoints, MarginTopPoints, ContentWidth, ContentHeight);
}
