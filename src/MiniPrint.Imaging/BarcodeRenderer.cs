using System.Drawing;
using MiniPrint.Core.Labels;
using MiniPrint.Core.Templates;
using ZXing;
using ZXing.Common;
using ZXing.QrCode.Internal;

namespace MiniPrint.Imaging;

/// <summary>
/// Codificação e desenho de códigos de barras e QR Codes.
///
/// A codificação usa a biblioteca ZXing.Net (Apache-2.0), a mesma referência
/// usada por bibliotecas .NET maduras. Nenhuma simbologia é exposta na
/// interface sem estar implementada e coberta por teste de ida e volta.
/// </summary>
public static class BarcodeRenderer
{
    /// <summary>Codifica o símbolo em uma matriz de módulos já na resolução pedida.</summary>
    public static BitMatrix Encode(
        string content,
        BarcodeSymbology symbology,
        int width,
        int height,
        int marginModules,
        QrErrorLevel errorLevel)
    {
        if (width <= 0 || height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(width), "O código precisa de área positiva.");
        }

        var hints = new Dictionary<EncodeHintType, object>
        {
            [EncodeHintType.MARGIN] = Math.Clamp(marginModules, 0, 20),
            [EncodeHintType.CHARACTER_SET] = "UTF-8",
        };

        BarcodeFormat format;
        if (symbology == BarcodeSymbology.QrCode)
        {
            format = BarcodeFormat.QR_CODE;
            hints[EncodeHintType.ERROR_CORRECTION] = errorLevel switch
            {
                QrErrorLevel.Baixo => ErrorCorrectionLevel.L,
                QrErrorLevel.Quartil => ErrorCorrectionLevel.Q,
                QrErrorLevel.Alto => ErrorCorrectionLevel.H,
                _ => ErrorCorrectionLevel.M,
            };
        }
        else
        {
            format = symbology switch
            {
                BarcodeSymbology.Code39 => BarcodeFormat.CODE_39,
                BarcodeSymbology.Ean13 => BarcodeFormat.EAN_13,
                BarcodeSymbology.Ean8 => BarcodeFormat.EAN_8,
                _ => BarcodeFormat.CODE_128,
            };
        }

        return new MultiFormatWriter().encode(content, format, width, height, hints);
    }

    /// <summary>
    /// Valida o conteúdo da mesma forma que a codificação real. Devolve nulo
    /// quando está tudo certo; caso contrário, a mensagem para o usuário.
    /// </summary>
    public static string? Validate(
        string content,
        BarcodeSymbology symbology,
        int width,
        int height,
        QrErrorLevel errorLevel)
    {
        var isQr = symbology == BarcodeSymbology.QrCode;
        if (string.IsNullOrWhiteSpace(content))
        {
            return "Informe o conteúdo do código.";
        }

        if (isQr)
        {
            try
            {
                Encode(content, symbology, Math.Max(21, Math.Min(width, height)), Math.Max(21, Math.Min(width, height)), 2, errorLevel);
                return null;
            }
            catch (Exception ex)
            {
                return $"O QR Code não pôde ser gerado: {ex.Message}";
            }
        }

        if (!BarcodeMath.IsValidContent(symbology, content, out var error))
        {
            return error;
        }

        try
        {
            Encode(content, symbology, Math.Max(width, 40), Math.Max(height, 16), 2, errorLevel);
            return null;
        }
        catch (Exception ex)
        {
            return $"O código não pôde ser gerado: {ex.Message}";
        }
    }

    /// <summary>
    /// Desenha o código dentro da caixa do elemento, preenchendo as barras como
    /// retângulos de 1 ponto. A saída é monocromática de propósito: o raster
    /// térmico não tem meio-tom em código de barras.
    /// </summary>
    public static bool Draw(
        Graphics graphics,
        LayoutElement element,
        string content,
        bool includeText)
    {
        if (string.IsNullOrWhiteSpace(content))
        {
            return false;
        }

        var isQr = element.IsQrCode;
        var x = element.X;
        var y = element.Y;
        var width = Math.Max(1, element.Width);
        var height = Math.Max(1, element.Height);

        var textHeight = 0;
        if (!isQr && includeText)
        {
            textHeight = Math.Clamp(height / 4, 12, 18);
        }

        var symbolHeight = Math.Max(8, height - textHeight - (textHeight > 0 ? 2 : 0));
        var symbolWidth = width;

        if (isQr)
        {
            var side = Math.Min(width, height);
            symbolWidth = side;
            symbolHeight = side;
            x += (width - side) / 2;
            y += (height - side) / 2;
        }

        try
        {
            var matrix = Encode(
                content,
                isQr ? BarcodeSymbology.QrCode : element.BarcodeSymbology,
                symbolWidth,
                symbolHeight,
                element.BarcodeMargin,
                element.QrErrorLevel);

            DrawMatrix(graphics, matrix, x, y, symbolWidth, symbolHeight);
        }
        catch (Exception)
        {
            // Conteúdo inválido é barrado na validação; aqui não desenhamos nada
            // em vez de imprimir um símbolo incorreto.
            return false;
        }

        if (textHeight > 0)
        {
            DrawText(graphics, content, x, y + symbolHeight + 2, width, textHeight);
        }

        return true;
    }

    private static void DrawMatrix(Graphics graphics, BitMatrix matrix, int x, int y, int width, int height)
    {
        var scaleX = width / (double)matrix.Width;
        var scaleY = height / (double)matrix.Height;
        using var brush = new SolidBrush(Color.Black);

        for (var row = 0; row < matrix.Height; row++)
        {
            var start = -1;
            var rowTop = y + (int)Math.Round(row * scaleY);
            var rowBottom = y + (int)Math.Round((row + 1) * scaleY);
            var rowHeight = Math.Max(1, rowBottom - rowTop);

            for (var column = 0; column <= matrix.Width; column++)
            {
                var on = column < matrix.Width && matrix[column, row];
                if (on && start < 0)
                {
                    start = column;
                }
                else if (!on && start >= 0)
                {
                    var left = x + (int)Math.Round(start * scaleX);
                    var right = x + (int)Math.Round(column * scaleX);
                    graphics.FillRectangle(brush, left, rowTop, Math.Max(1, right - left), rowHeight);
                    start = -1;
                }
            }
        }
    }

    private static void DrawText(Graphics graphics, string text, int x, int y, int width, int height)
    {
        var fontSize = Math.Clamp(height * 0.85f, 8f, 15f);
        using var font = new Font("Segoe UI", fontSize, FontStyle.Bold, GraphicsUnit.Pixel);
        using var format = new StringFormat
        {
            Alignment = StringAlignment.Center,
            LineAlignment = StringAlignment.Center,
            FormatFlags = StringFormatFlags.NoWrap,
        };

        // Não deixa o texto do código invadir a margem do elemento.
        var usable = text.Length == 0
            ? width
            : Math.Min(width, (int)Math.Ceiling(graphics.MeasureString(text, font).Width) + 2);

        var box = usable >= width
            ? new RectangleF(x, y, width, height)
            : new RectangleF(x + ((width - usable) / 2f), y, usable, height);

        graphics.DrawString(text, font, Brushes.Black, box, format);
    }
}
