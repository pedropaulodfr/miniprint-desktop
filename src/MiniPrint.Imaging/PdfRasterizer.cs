using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using Windows.Data.Pdf;
using Windows.Storage.Streams;

namespace MiniPrint.Imaging;

/// <summary>
/// Rasteriza PDFs com o renderizador nativo do Windows (Windows.Data.Pdf).
/// Todas as páginas são empilhadas verticalmente em uma única imagem, que então
/// segue o mesmo fluxo de qualquer outra imagem (ajuste, meio-tom, impressão).
/// </summary>
public static class PdfRasterizer
{
    /// <summary>Largura de renderização por página (alta, para reduzir bem a 384 pontos).</summary>
    public const int RenderWidth = 1152;

    /// <summary>Limite de páginas para não esgotar memória nem papel.</summary>
    public const int MaxPages = 30;

    public static Bitmap Load(string path)
    {
        // Task.Run evita deadlock ao bloquear em operações WinRT a partir da UI.
        return Task.Run(() => LoadAsync(path)).GetAwaiter().GetResult();
    }

    private static async Task<Bitmap> LoadAsync(string path)
    {
        var bytes = await File.ReadAllBytesAsync(path).ConfigureAwait(false);
        using var input = new InMemoryRandomAccessStream();
        using (var writer = new DataWriter(input))
        {
            writer.WriteBytes(bytes);
            await writer.StoreAsync();
            writer.DetachStream();
        }

        input.Seek(0);

        PdfDocument document;
        try
        {
            document = await PdfDocument.LoadFromStreamAsync(input);
        }
        catch (Exception ex)
        {
            throw new InvalidDataException("Não foi possível abrir o PDF (arquivo inválido ou protegido por senha).", ex);
        }

        var count = (int)Math.Min(document.PageCount, MaxPages);
        if (count == 0)
        {
            throw new InvalidDataException("O PDF não tem páginas.");
        }

        var pages = new List<Bitmap>(count);
        try
        {
            for (uint i = 0; i < count; i++)
            {
                using var page = document.GetPage(i);
                using var output = new InMemoryRandomAccessStream();
                var options = new PdfPageRenderOptions
                {
                    DestinationWidth = RenderWidth,
                    BackgroundColor = Windows.UI.Color.FromArgb(255, 255, 255, 255),
                };
                await page.RenderToStreamAsync(output, options);

                output.Seek(0);
                var buffer = new byte[output.Size];
                using (var reader = new DataReader(output))
                {
                    await reader.LoadAsync((uint)output.Size);
                    reader.ReadBytes(buffer);
                }

                using var ms = new MemoryStream(buffer);
                using var decoded = Image.FromStream(ms);
                var copy = new Bitmap(decoded.Width, decoded.Height, PixelFormat.Format32bppArgb);
                using (var g = Graphics.FromImage(copy))
                {
                    g.Clear(Color.White);
                    g.DrawImage(decoded, 0, 0, decoded.Width, decoded.Height);
                }

                pages.Add(copy);
            }

            var totalHeight = pages.Sum(p => p.Height);
            var result = new Bitmap(RenderWidth, totalHeight, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(result))
            {
                g.Clear(Color.White);
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                var y = 0;
                foreach (var p in pages)
                {
                    g.DrawImage(p, 0, y, RenderWidth, p.Height);
                    y += p.Height;
                }
            }

            return result;
        }
        finally
        {
            foreach (var p in pages)
            {
                p.Dispose();
            }
        }
    }
}
