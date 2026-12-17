using MiniPrint.Core.Labels;
using MiniPrint.Core.Models;
using MiniPrint.Core.Templates;
using MiniPrint.Protocol;

namespace MiniPrint.Imaging;

/// <summary>
/// Renderiza uma etiqueta exatamente no tamanho da área física do formato.
///
/// O desenho usado é o mesmo do editor visual (<see cref="VisualTemplateRenderer"/>),
/// então a pré-visualização e o papel saem do mesmo código. O resultado é um
/// bitmap de 1 bit do tamanho da etiqueta, que o compositor da tira posiciona
/// no cabeçote.
/// </summary>
public static class LabelRenderer
{
    public static MonochromeBitmap Render(
        DocumentTemplate template,
        IReadOnlyDictionary<string, string> values,
        LabelGeometry geometry,
        LabelRenderOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(template);
        ArgumentNullException.ThrowIfNull(values);
        ArgumentNullException.ThrowIfNull(geometry);

        if (geometry.WidthPoints <= 0 || geometry.HeightPoints <= 0)
        {
            throw new ArgumentException("A geometria da etiqueta precisa de dimensões positivas.", nameof(geometry));
        }

        var copy = template.Clone();
        copy.Layout ??= new DocumentLayout();
        copy.Layout.Width = geometry.WidthPoints;
        copy.Layout.Height = geometry.HeightPoints;
        copy.Layout.AutoHeight = false;
        copy.Layout.MarginLeft = geometry.MarginLeftPoints;
        copy.Layout.MarginRight = geometry.MarginRightPoints;
        copy.Layout.MarginTop = geometry.MarginTopPoints;
        copy.Layout.MarginBottom = geometry.MarginBottomPoints;
        copy.PaperWidth = geometry.WidthPoints;

        var effective = options ?? LabelRenderOptions.Default;
        var visualOptions = new VisualRenderOptions
        {
            Threshold = effective.Threshold,
            Brightness = effective.Brightness,
            Contrast = effective.Contrast,
            Invert = effective.Invert,
        };

        var rendered = VisualTemplateRenderer.Render(copy, values, visualOptions);
        return Normalize(rendered, geometry.WidthPoints, geometry.HeightPoints);
    }

    /// <summary>Padroniza o bitmap para exatamente a área da etiqueta (recorta/preenche).</summary>
    public static MonochromeBitmap Normalize(MonochromeBitmap source, int width, int height)
    {
        if (source.Width == width && source.Height == height)
        {
            return source;
        }

        var stride = CatPrinterRaster.Stride(width);
        var bits = new byte[stride * height];
        var copyWidth = Math.Min(source.Width, width);
        var copyHeight = Math.Min(source.Height, height);
        var sourceStride = source.Stride;

        for (var y = 0; y < copyHeight; y++)
        {
            for (var x = 0; x < copyWidth; x++)
            {
                var sourceByte = source.Bits[(y * sourceStride) + (x >> 3)];
                if (((sourceByte >> (7 - (x & 7))) & 1) == 0)
                {
                    continue;
                }

                bits[(y * stride) + (x >> 3)] |= (byte)(0x80 >> (x & 7));
            }
        }

        return new MonochromeBitmap(width, height, bits);
    }
}
