namespace MiniPrint.Core.Labels;

/// <summary>
/// Ajustes de raster aplicados ao desenho da etiqueta antes de virar 1 bit por
/// ponto. Todos têm efeito real no que é enviado à impressora.
/// </summary>
public sealed class LabelRenderOptions
{
    /// <summary>Limiar de binarização (1-254). Padrão 180, o mesmo do modelo.</summary>
    public int Threshold { get; init; } = 180;

    /// <summary>Brilho (1,0 = neutro).</summary>
    public double Brightness { get; init; } = 1.0;

    /// <summary>Contraste (1,0 = neutro).</summary>
    public double Contrast { get; init; } = 1.0;

    /// <summary>Inverte preto e branco no raster final.</summary>
    public bool Invert { get; init; }

    public static LabelRenderOptions Default { get; } = new();
}
