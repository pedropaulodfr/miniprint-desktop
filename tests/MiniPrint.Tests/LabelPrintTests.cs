using MiniPrint.Core.Configuration;
using MiniPrint.Core.Labels;
using MiniPrint.Core.Logging;
using MiniPrint.Core.Models;
using MiniPrint.Core.Templates;
using MiniPrint.Desktop.Services;
using MiniPrint.Imaging;
using MiniPrint.Protocol;
using MiniPrint.Protocol.Simulation;
using Xunit;

namespace MiniPrint.Tests;

/// <summary>
/// Impressão de etiquetas pelo pipeline real (cliente de protocolo e
/// simulador). Nenhum byte vai para o hardware: o simulador remonta a tira e
/// permite comparar o que teria sido impresso.
/// </summary>
public class LabelPrintTests
{
    private const int HeadWidth = 384;

    private static LabelGeometry Geometry => new LabelPaperFormat
    {
        Name = "40 × 30",
        WidthMm = 40,
        HeightMm = 30,
        MarginLeftMm = 1,
        MarginRightMm = 1,
        MarginTopMm = 1,
        MarginBottomMm = 1,
        GapVerticalMm = 2,
    }.ToGeometry(HeadWidth);

    private static PrinterSettings FastSettings() => new()
    {
        ChunkSize = 200,
        InterChunkDelayMs = 0,
        CommandTimeoutMs = 2000,
    };

    [Fact]
    public async Task SimulatedPrint_PrintsTheWholeStripWithLabelEnergy()
    {
        await using var service = new PrinterService(new DiagnosticLog(persistToDisk: false));
        await service.ConnectAsync(
            new PrinterDevice { Name = "SC03h-5718", Address = 0x18572A44E0BC },
            simulate: true,
            FastSettings());

        var template = TemplateWithText("LOTE");
        var labels = Enumerable.Range(0, 3)
            .Select(i => LabelRenderer.Render(
                template,
                new Dictionary<string, string> { ["numero"] = i.ToString() },
                Geometry))
            .ToList();

        var plan = LabelSheetComposer.Compose(Geometry, labels);

        var document = new PrintDocument
        {
            Bitmap = plan.Sheet,
            Kind = PrintJobKind.Etiqueta,
            Title = "Lote de 3 etiquetas",
        };

        var result = await service.PrintAsync(
            document,
            FastSettings(),
            energyOverride: 0x6ABC,
            speedOverride: 40);

        Assert.True(result.Success, result.ErrorMessage);
        Assert.True(result.WasSimulated);
        Assert.Equal(plan.HeightPoints, result.LinesPrinted);
        Assert.NotNull(service.LastSimulation);
        Assert.Empty(service.LastSimulation!.Errors);
        Assert.Equal(plan.HeightPoints, service.LastSimulation.ScanlinesReceived);
        Assert.Equal(0x6ABC, service.LastSimulation.Energy);
        // A velocidade do trabalho vai no início; o simulador registra a última
        // velocidade enviada, que é a do avanço final (8).
        Assert.Equal((byte)8, service.LastSimulation.Speed);
    }

    [Fact]
    public async Task Client_ReassemblesExactlyTheComposedStrip()
    {
        var simulator = new SimulatedPrinterTransport(new SimulationOptions
        {
            SimulateFlowControl = false,
            WriteLatency = TimeSpan.Zero,
        });

        await simulator.ConnectAsync(new PrinterDevice { Name = "SC03h", Address = 1 });
        await using var client = new CatPrinterClient(simulator, new DiagnosticLog(persistToDisk: false));

        var template = TemplateWithText("ETIQUETA");
        var labels = new List<MonochromeBitmap>
        {
            LabelRenderer.Render(template, Values(1), Geometry),
            LabelRenderer.Render(template, Values(2), Geometry),
        };

        var plan = LabelSheetComposer.Compose(Geometry, labels);
        var options = CatPrinterJobOptions.FromSettings(FastSettings(), null, 0x6000, 40);

        var result = await client.PrintAsync(
            new PrintDocument
            {
                Bitmap = plan.Sheet,
                Kind = PrintJobKind.Etiqueta,
                Title = "duas etiquetas",
            },
            options,
            FastSettings());

        Assert.True(result.Success, result.ErrorMessage);

        var printed = simulator.DecodePrintedBitmap(HeadWidth);
        Assert.NotNull(printed);
        Assert.Equal(plan.Sheet.Width, printed!.Width);
        Assert.Equal(plan.Sheet.Height, printed.Height);

        // O raster enviado e o recebido precisam ser idênticos, bit a bit.
        Assert.Equal(plan.Sheet.Bits, printed.Bits);

        var speedFrame = simulator.ReceivedFrames.First(f => f.Command == (byte)CatPrinterCommand.SetSpeed);
        Assert.Equal((byte)40, speedFrame.Payload[0]);
    }

    [Fact]
    public async Task Print_WithCancelledToken_StopsTheBatch()
    {
        var simulator = new SimulatedPrinterTransport(new SimulationOptions
        {
            SimulateFlowControl = false,
            WriteLatency = TimeSpan.FromMilliseconds(1),
        });

        await simulator.ConnectAsync(new PrinterDevice { Name = "SC03h", Address = 1 });
        await using var client = new CatPrinterClient(simulator, new DiagnosticLog(persistToDisk: false));

        var template = TemplateWithText("CANCELAR");
        var plan = LabelSheetComposer.Compose(
            Geometry,
            Enumerable.Range(0, 20).Select(i => LabelRenderer.Render(template, Values(i), Geometry)).ToList());

        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var result = await client.PrintAsync(
            new PrintDocument
            {
                Bitmap = plan.Sheet,
                Kind = PrintJobKind.Etiqueta,
                Title = "cancelado",
            },
            CatPrinterJobOptions.FromSettings(FastSettings(), null, 0x6000, 32),
            FastSettings(),
            cancellationToken: cts.Token);

        Assert.False(result.Success);
        Assert.Equal(PrintJobStatus.Cancelado, result.Status);
    }

    [Fact]
    public void Batch_OfThirtyLabels_FitsOneJob()
    {
        var template = TemplateWithText("PRODUTO");
        var expansion = LabelBatchPlanner.Expand(
            template,
            new[] { new LabelBatchEntry { Copies = 30, Values = new Dictionary<string, string> { ["numero"] = "1" } } },
            new LabelPrintOptions { CopiesPerEntry = 1 });

        Assert.True(expansion.IsValid);

        var labels = expansion.Labels
            .Select(v => LabelRenderer.Render(template, v, Geometry))
            .ToList();

        var plan = LabelSheetComposer.Compose(Geometry, labels);

        Assert.Equal(30, plan.LabelCount);
        Assert.Equal((30 * 240) + (29 * 16), plan.HeightPoints);
        Assert.Equal(30, plan.Placements.Count);
        Assert.Equal(29, plan.LabelIndexAtLine(plan.HeightPoints - 1));
    }

    [Fact]
    public void SeparaAsEtiquetasNaTiraRespeitandoAEtiquetaFisica()
    {
        var template = TemplateWithText("A");
        var left = LabelRenderer.Render(template, Values(1), Geometry);
        var right = LabelRenderer.Render(template, Values(2), Geometry);

        var plan = LabelSheetComposer.Compose(Geometry, new[] { left, right });

        // O espaço entre as etiquetas precisa ficar totalmente em branco.
        for (var y = plan.Placements[0].EndLine; y < plan.Placements[1].StartLine; y++)
        {
            for (var x = 0; x < plan.Sheet.Width; x++)
            {
                Assert.Equal((byte)0, plan.Sheet[x, y]);
            }
        }
    }

    private static Dictionary<string, string> Values(int number) =>
        new(StringComparer.OrdinalIgnoreCase) { ["numero"] = number.ToString() };

    private static DocumentTemplate TemplateWithText(string text)
    {
        var layout = new DocumentLayout
        {
            Width = Geometry.WidthPoints,
            Height = Geometry.HeightPoints,
            AutoHeight = false,
            MarginLeft = Geometry.MarginLeftPoints,
            MarginRight = Geometry.MarginRightPoints,
            MarginTop = Geometry.MarginTopPoints,
            MarginBottom = Geometry.MarginBottomPoints,
        };

        layout.Elements.Add(new LayoutElement
        {
            Kind = LayoutElementKind.Texto,
            Name = "Título",
            X = 12,
            Y = 12,
            Width = 200,
            Height = 40,
            Text = text,
            FontSize = 14,
            Bold = true,
        });

        layout.Elements.Add(new LayoutElement
        {
            Kind = LayoutElementKind.Campo,
            Name = "Número",
            FieldKey = "numero",
            X = 12,
            Y = 60,
            Width = 200,
            Height = 30,
            FontSize = 18,
        });

        return new DocumentTemplate
        {
            Name = "Etiqueta de teste",
            PaperWidth = Geometry.WidthPoints,
            Layout = layout,
            Fields = new List<TemplateField>
            {
                new() { Key = "numero", Label = "Número", Type = TemplateFieldType.Numero },
            },
        };
    }
}
