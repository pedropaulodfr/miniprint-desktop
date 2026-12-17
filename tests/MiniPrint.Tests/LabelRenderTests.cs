using MiniPrint.Core.Configuration;
using MiniPrint.Core.Labels;
using MiniPrint.Core.Models;
using MiniPrint.Core.Templates;
using MiniPrint.Imaging;
using Xunit;
using ZXing;
using ZXing.Common;

namespace MiniPrint.Tests;

/// <summary>
/// Codificação de códigos, renderização da etiqueta e leitura de volta do
/// símbolo gerado. O QR Code e o código de barras são decodificados pela
/// própria biblioteca para provar que o símbolo é válido.
/// </summary>
public class LabelRenderTests
{
    private static LabelGeometry Geometry => new LabelPaperFormat
    {
        Name = "40 × 30",
        WidthMm = 40,
        HeightMm = 30,
        MarginLeftMm = 1,
        MarginRightMm = 1,
        MarginTopMm = 1,
        MarginBottomMm = 1,
    }.ToGeometry(384);

    [Theory]
    [InlineData("MiniPrint 01", BarcodeSymbology.Code128, BarcodeFormat.CODE_128)]
    [InlineData("ABC-123", BarcodeSymbology.Code39, BarcodeFormat.CODE_39)]
    [InlineData("7891234567895", BarcodeSymbology.Ean13, BarcodeFormat.EAN_13)]
    [InlineData("78912342", BarcodeSymbology.Ean8, BarcodeFormat.EAN_8)]
    public void EncodedBarcode_ReadsBackTheSameContent(
        string content,
        BarcodeSymbology symbology,
        BarcodeFormat format)
    {
        var matrix = BarcodeRenderer.Encode(content, symbology, 400, 80, 4, QrErrorLevel.Medio);

        var decoded = Decode(matrix, format);

        Assert.Equal(content, decoded);
    }

    [Fact]
    public void EncodedQrCode_ReadsBackTheSameContent()
    {
        const string content = "https://miniprint.local/etiqueta/42";

        var matrix = BarcodeRenderer.Encode(content, BarcodeSymbology.QrCode, 200, 200, 2, QrErrorLevel.Quartil);

        Assert.Equal(content, Decode(matrix, BarcodeFormat.QR_CODE));
    }

    [Fact]
    public void InvalidContent_IsReportedBeforeEncoding()
    {
        Assert.NotNull(BarcodeRenderer.Validate("123", BarcodeSymbology.Ean13, 200, 60, QrErrorLevel.Medio));
        Assert.NotNull(BarcodeRenderer.Validate(string.Empty, BarcodeSymbology.Code39, 200, 60, QrErrorLevel.Medio));
        Assert.Null(BarcodeRenderer.Validate("7891234567895", BarcodeSymbology.Ean13, 200, 60, QrErrorLevel.Medio));
    }

    [Fact]
    public void Render_ProducesExactLabelSizeWithInk()
    {
        var template = TextTemplate("Olá, etiqueta");

        var bitmap = LabelRenderer.Render(template, new Dictionary<string, string>(), Geometry);

        Assert.Equal(Geometry.WidthPoints, bitmap.Width);
        Assert.Equal(Geometry.HeightPoints, bitmap.Height);
        Assert.True(CountInk(bitmap) > 20, "O texto deveria produzir tinta no raster.");
    }

    [Fact]
    public void Render_RespeitaInversao()
    {
        var template = TextTemplate("INVERTIDO");

        var normal = LabelRenderer.Render(template, new Dictionary<string, string>(), Geometry);
        var inverted = LabelRenderer.Render(
            template,
            new Dictionary<string, string>(),
            Geometry,
            new LabelRenderOptions { Invert = true });

        Assert.Equal(normal.Width * normal.Height - CountInk(normal), CountInk(inverted));
    }

    [Fact]
    public void RenderedCode128_IsStillDecodable()
    {
        var template = CodeTemplate("MP-000123", qr: false);

        var bitmap = LabelRenderer.Render(template, new Dictionary<string, string>(), Geometry);

        var element = template.Layout!.Elements[0];
        var textHeight = Math.Clamp(element.Height / 4, 12, 18);
        var barsHeight = Math.Max(8, element.Height - textHeight - 2);

        var decoded = DecodeBitmap(bitmap, element.X, element.Y, element.Width, barsHeight, BarcodeFormat.CODE_128);

        Assert.Equal("MP-000123", decoded);
    }

    [Fact]
    public void RenderedQrCode_IsStillDecodable()
    {
        const string content = "PROD-0042";
        var template = CodeTemplate(content, qr: true);

        var bitmap = LabelRenderer.Render(template, new Dictionary<string, string>(), Geometry);

        var element = template.Layout!.Elements[0];
        var decoded = DecodeBitmap(bitmap, element.X, element.Y, element.Width, element.Height, BarcodeFormat.QR_CODE);

        Assert.Equal(content, decoded);
    }

    [Fact]
    public void Render_ResolvesDynamicFieldInsideBarcode()
    {
        var template = new DocumentTemplate
        {
            Name = "Campo no código",
            Layout = new DocumentLayout
            {
                Width = Geometry.WidthPoints,
                Height = Geometry.HeightPoints,
                AutoHeight = false,
            },
            Fields = new List<TemplateField> { new() { Key = "codigo", Label = "Código" } },
        };

        template.Layout.Elements.Add(new LayoutElement
        {
            Kind = LayoutElementKind.CodigoBarras,
            Name = "Código",
            X = 12,
            Y = 12,
            Width = 280,
            Height = 80,
            BarcodeSymbology = BarcodeSymbology.Code128,
            BarcodeContent = "{{codigo}}",
            BarcodeMargin = 4,
            ShowBarcodeText = false,
        });

        var bitmap = LabelRenderer.Render(
            template,
            new Dictionary<string, string> { ["codigo"] = "LOTE-9" },
            Geometry);

        var decoded = DecodeBitmap(bitmap, 12, 12, 280, 80, BarcodeFormat.CODE_128);
        Assert.Equal("LOTE-9", decoded);
    }

    // ---------- utilitários ----------

    private static DocumentTemplate TextTemplate(string text)
    {
        var template = new DocumentTemplate
        {
            Name = "Texto",
            Layout = new DocumentLayout
            {
                Width = 320,
                Height = 240,
                AutoHeight = false,
            },
        };

        template.Layout.Elements.Add(new LayoutElement
        {
            Kind = LayoutElementKind.Texto,
            Name = "Texto",
            X = 16,
            Y = 16,
            Width = 280,
            Height = 60,
            Text = text,
            FontSize = 14,
            Bold = true,
        });

        return template;
    }

    private static DocumentTemplate CodeTemplate(string content, bool qr)
    {
        var template = new DocumentTemplate
        {
            Name = "Código",
            Layout = new DocumentLayout
            {
                Width = 320,
                Height = 240,
                AutoHeight = false,
            },
        };

        template.Layout.Elements.Add(new LayoutElement
        {
            Kind = qr ? LayoutElementKind.QrCode : LayoutElementKind.CodigoBarras,
            Name = "Código",
            X = qr ? 100 : 12,
            Y = qr ? 60 : 40,
            Width = qr ? 120 : 280,
            Height = qr ? 120 : 80,
            BarcodeContent = content,
            BarcodeSymbology = BarcodeSymbology.Code128,
            BarcodeMargin = 4,
            ShowBarcodeText = false,
        });

        return template;
    }

    private static int CountInk(MonochromeBitmap bitmap)
    {
        var count = 0;
        for (var y = 0; y < bitmap.Height; y++)
        {
            for (var x = 0; x < bitmap.Width; x++)
            {
                if (bitmap[x, y] != 0)
                {
                    count++;
                }
            }
        }

        return count;
    }

    private static string? DecodeBitmap(
        MonochromeBitmap bitmap,
        int x,
        int y,
        int width,
        int height,
        BarcodeFormat format)
    {
        // Recorta a região do símbolo com uma borda branca de 10 pontos, o que
        // garante a zona de silêncio exigida pelo leitor.
        const int border = 10;
        var totalWidth = width + (border * 2);
        var totalHeight = height + (border * 2);
        var gray = new byte[totalWidth * totalHeight];
        Array.Fill(gray, (byte)255);

        for (var row = 0; row < height; row++)
        {
            for (var column = 0; column < width; column++)
            {
                if (bitmap[x + column, y + row] != 0)
                {
                    gray[((row + border) * totalWidth) + column + border] = 0;
                }
            }
        }

        var source = new RGBLuminanceSource(
            gray,
            totalWidth,
            totalHeight,
            RGBLuminanceSource.BitmapFormat.Gray8);

        var reader = new BarcodeReaderGeneric();
        reader.Options.TryHarder = true;
        reader.Options.PossibleFormats = new[] { format };
        return reader.Decode(source)?.Text;
    }

    private static string? Decode(BitMatrix matrix, BarcodeFormat format)
    {
        var gray = new byte[matrix.Width * matrix.Height];
        for (var y = 0; y < matrix.Height; y++)
        {
            for (var x = 0; x < matrix.Width; x++)
            {
                gray[(y * matrix.Width) + x] = matrix[x, y] ? (byte)0 : (byte)255;
            }
        }

        var source = new RGBLuminanceSource(
            gray,
            matrix.Width,
            matrix.Height,
            RGBLuminanceSource.BitmapFormat.Gray8);

        var reader = new BarcodeReaderGeneric();
        reader.Options.TryHarder = true;
        reader.Options.PossibleFormats = new[] { format };
        return reader.Decode(source)?.Text;
    }
}
