using MiniPrint.Core.Configuration;
using MiniPrint.Core.Labels;
using MiniPrint.Core.Models;
using MiniPrint.Core.Templates;
using Xunit;

namespace MiniPrint.Tests;

/// <summary>
/// Conversões, formatos de papel adesivo, composição da tira e expansão do
/// lote. Tudo em memória: nenhum teste toca em hardware.
/// </summary>
public class LabelTests
{
    private static LabelGeometry Geometry40x30 => new LabelPaperFormat
    {
        Name = "Teste",
        WidthMm = 40,
        HeightMm = 30,
        MarginLeftMm = 1,
        MarginRightMm = 1,
        MarginTopMm = 1,
        MarginBottomMm = 1,
        GapVerticalMm = 1,
        GapHorizontalMm = 2,
    }.ToGeometry(384);

    // ---------- unidades ----------

    [Theory]
    [InlineData(48, 384)]
    [InlineData(40, 320)]
    [InlineData(30, 240)]
    [InlineData(20, 160)]
    [InlineData(0.5, 4)]
    [InlineData(0.125, 1)]
    public void MmToDots_MatchesConfirmedScale(double mm, int expectedDots)
    {
        Assert.Equal(expectedDots, LabelUnits.MmToDots(mm));
    }

    [Fact]
    public void DotsToMm_IsTheInverseForWholeMillimeters()
    {
        for (var mm = 5; mm <= 48; mm++)
        {
            Assert.Equal(mm, LabelUnits.DotsToMm(LabelUnits.MmToDots(mm)), 3);
        }
    }

    [Fact]
    public void SnapMm_ArredondaParaMeioMilimetro()
    {
        Assert.Equal(20.5, LabelUnits.SnapMm(20.3));
        Assert.Equal(21.0, LabelUnits.SnapMm(20.8));
    }

    // ---------- formatos ----------

    [Fact]
    public void Presets_CobremOsTamanhosPedidos()
    {
        var presets = LabelPaperFormat.CreatePresets();

        Assert.Equal(7, presets.Count);
        Assert.Contains(presets, p => p.WidthMm == 20 && p.HeightMm == 30);
        Assert.Contains(presets, p => p.WidthMm == 50 && p.HeightMm == 50);
    }

    [Fact]
    public void PresetDentroDoCabecote_EValido()
    {
        var format = LabelPaperFormat.CreatePresets().First(p => p.WidthMm == 40 && p.HeightMm == 30);

        var result = format.Validate(384);

        Assert.True(result.IsValid, result.Summary);
        Assert.Equal(320, format.WidthPoints);
        Assert.Equal(240, format.HeightPoints);
    }

    [Fact]
    public void PresetDe50mm_EhRecusadoNoCabecoteDe48mm()
    {
        var format = LabelPaperFormat.CreatePresets().First(p => p.WidthMm == 50 && p.HeightMm == 30);

        var result = format.Validate(384);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Contains("excede o cabeçote", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void OrientacaoPaisagem_InverteLarguraEAltura()
    {
        var format = new LabelPaperFormat { WidthMm = 30, HeightMm = 20 };
        Assert.Equal(240, format.WidthPoints);
        Assert.Equal(160, format.HeightPoints);

        format.Orientation = LabelOrientation.Paisagem;

        Assert.Equal(160, format.WidthPoints);
        Assert.Equal(240, format.HeightPoints);
    }

    [Fact]
    public void MargensQueConsomemAEtiqueta_SaoRecusadas()
    {
        var format = new LabelPaperFormat
        {
            WidthMm = 30,
            HeightMm = 20,
            MarginLeftMm = 20,
            MarginRightMm = 10,
        };

        var result = format.Validate(384);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Contains("margens laterais", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void ColunasQuePassamDoCabecote_SaoRecusadas()
    {
        var format = new LabelPaperFormat
        {
            WidthMm = 20,
            HeightMm = 30,
            GapHorizontalMm = 2,
            Columns = 2,
        };

        Assert.True(format.Validate(384).IsValid);

        format.Columns = 3; // 3 × 160 + 2 × 16 = 512 pontos > 384

        var result = format.Validate(384);
        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Contains("passa do cabeçote", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Store_SalvaECarregaFormatos()
    {
        var path = Path.Combine(Path.GetTempPath(), $"miniprint-formats-{Guid.NewGuid():N}.json");
        try
        {
            var store = new JsonLabelFormatStore(path);
            var formats = new List<LabelPaperFormat>
            {
                new() { Name = "Pequena", WidthMm = 20, HeightMm = 30, Kind = LabelPaperKind.PreCortada },
                new() { Name = "Produto", WidthMm = 40, HeightMm = 30, Columns = 2 },
            };

            store.Save(formats);
            var loaded = store.Load();

            Assert.Equal(2, loaded.Count);
            Assert.Equal("Pequena", loaded[0].Name);
            Assert.Equal(LabelPaperKind.PreCortada, loaded[0].Kind);
            Assert.Equal(2, loaded[1].Columns);
            Assert.Equal(formats[0].Id, loaded[0].Id);
        }
        finally
        {
            File.Delete(path);
        }
    }

    // ---------- composição da tira ----------

    [Fact]
    public void Compose_PosicionaEtiquetasComEspacamentoEInicio()
    {
        var geometry = Geometry40x30 with { LeadOffsetPoints = 16, GapVerticalPoints = 8 };
        var labels = Enumerable.Range(0, 3).Select(_ => Blank(geometry.WidthPoints, geometry.HeightPoints)).ToList();

        var plan = LabelSheetComposer.Compose(geometry, labels);

        Assert.Equal(16 + (3 * 240) + (2 * 8), plan.HeightPoints);
        Assert.Equal(3, plan.LabelCount);
        Assert.Equal(16, plan.Placements[0].Y);
        Assert.Equal(264, plan.Placements[1].Y);
        Assert.Equal(512, plan.Placements[2].Y);
        Assert.Equal(16, plan.LeadOffsetPoints);
    }

    [Fact]
    public void Compose_DesenhaODesenhoDaEtiquetaNoLugarCerto()
    {
        var geometry = Geometry40x30 with { LeadOffsetPoints = 8 };
        var label = Blank(geometry.WidthPoints, geometry.HeightPoints);
        // Marca o canto superior esquerdo e o inferior direito do desenho.
        SetPixel(label, 0, 0);
        SetPixel(label, geometry.WidthPoints - 1, geometry.HeightPoints - 1);

        var plan = LabelSheetComposer.Compose(geometry, new[] { label });

        Assert.Equal((byte)1, plan.Sheet[0, 8]);
        Assert.Equal((byte)1, plan.Sheet[geometry.WidthPoints - 1, 8 + geometry.HeightPoints - 1]);
        // Sem colunas, o desenho começa no deslocamento horizontal do formato.
        Assert.Equal((byte)0, plan.Sheet[1, 8]);
    }

    [Fact]
    public void Compose_ComDuasColunas_ColocaEtiquetasLadoALado()
    {
        var geometry = new LabelPaperFormat
        {
            WidthMm = 20,
            HeightMm = 30,
            GapHorizontalMm = 2,
            GapVerticalMm = 2,
            Columns = 2,
        }.ToGeometry(384);

        var label = Blank(geometry.WidthPoints, geometry.HeightPoints);
        SetPixel(label, 0, 0);
        var label2 = Blank(geometry.WidthPoints, geometry.HeightPoints);
        SetPixel(label2, 0, 0);
        var labels = new[] { label, label2, Blank(geometry.WidthPoints, geometry.HeightPoints) };

        var plan = LabelSheetComposer.Compose(geometry, labels);

        Assert.Equal(0, plan.Placements[0].X);
        Assert.Equal(176, plan.Placements[1].X); // 160 + 16 de espaço
        Assert.Equal(0, plan.Placements[2].X);
        Assert.Equal(256, plan.Placements[2].Y);
        Assert.Equal((byte)1, plan.Sheet[176, 0]);
    }

    [Fact]
    public void Compose_RecusaEtiquetaMaiorQueAArea()
    {
        var geometry = Geometry40x30;
        var bigger = Blank(geometry.WidthPoints + 8, geometry.HeightPoints);

        Assert.Throws<ArgumentException>(() => LabelSheetComposer.Compose(geometry, new[] { bigger }));
    }

    [Fact]
    public void Compose_RecusaTiraQuePassaDoLimite()
    {
        var geometry = Geometry40x30;
        var many = Enumerable.Range(0, 120).Select(_ => Blank(geometry.WidthPoints, geometry.HeightPoints)).ToList();

        Assert.Throws<ArgumentException>(() => LabelSheetComposer.Compose(geometry, many));
    }

    [Fact]
    public void LabelIndexAtLine_MapeiaLinhasParaEtiquetas()
    {
        var geometry = Geometry40x30 with { LeadOffsetPoints = 8, GapVerticalPoints = 8 };
        var labels = new[] { Blank(320, 240), Blank(320, 240) };
        var plan = LabelSheetComposer.Compose(geometry, labels);

        Assert.Equal(-1, plan.LabelIndexAtLine(4));
        Assert.Equal(0, plan.LabelIndexAtLine(8));
        Assert.Equal(0, plan.LabelIndexAtLine(247));
        Assert.Equal(-1, plan.LabelIndexAtLine(248));
        Assert.Equal(1, plan.LabelIndexAtLine(256));
        Assert.Contains("Etiqueta 2 de 2", plan.DescribeProgress(300));
    }

    // ---------- lote ----------

    [Fact]
    public void Expand_AplicaCopiasENumeracao()
    {
        var template = SimpleTemplate();
        var entries = new[]
        {
            new LabelBatchEntry
            {
                Copies = 2,
                Values = new Dictionary<string, string> { ["codigo"] = "A", ["numero"] = string.Empty },
            },
        };

        var result = LabelBatchPlanner.Expand(
            template,
            entries,
            new LabelPrintOptions
            {
                CopiesPerEntry = 3,
                Sequential = true,
                SequentialFieldKey = "numero",
                SequentialStart = 10,
                SequentialStep = 5,
                SequentialDigits = 3,
                SequentialPrefix = "N",
            });

        Assert.True(result.IsValid, string.Join("; ", result.Errors));
        Assert.Equal(6, result.Labels.Count);
        Assert.Equal("N010", result.Labels[0]["numero"]);
        Assert.Equal("N015", result.Labels[1]["numero"]);
        Assert.Equal("N035", result.Labels[5]["numero"]);
        Assert.Equal("A", result.Labels[0]["codigo"]);
    }

    [Fact]
    public void Expand_RecusaCampoObrigatorioVazio()
    {
        var template = SimpleTemplate();
        template.Fields.Add(new TemplateField { Key = "nome", Label = "Nome", Required = true });

        var result = LabelBatchPlanner.Expand(
            template,
            new[] { new LabelBatchEntry() },
            new LabelPrintOptions());

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Contains("Nome", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Expand_RecusaLoteAcimaDoLimite()
    {
        var template = SimpleTemplate();
        var entries = new[] { new LabelBatchEntry { Copies = LabelBatchPlanner.MaxLabelsPerJob + 1 } };

        var result = LabelBatchPlanner.Expand(template, entries, new LabelPrintOptions());

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Contains("máximo", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void FormatNumber_UsaZerosAEsquerda()
    {
        Assert.Equal("0007", LabelBatchPlanner.FormatNumber(7, 4, string.Empty, string.Empty));
        Assert.Equal("N-0007/2026", LabelBatchPlanner.FormatNumber(7, 4, "N-", "/2026"));
    }

    [Fact]
    public void Hora_FormataEValida()
    {
        var field = new TemplateField { Key = "hora", Label = "Hora", Type = TemplateFieldType.Hora };

        Assert.Equal("09:05", TemplateFieldFormatter.Format(field, "9:05"));
        Assert.Equal("14:30", TemplateFieldFormatter.Format(field, "14:30:00"));
        Assert.Null(TemplateFieldFormatter.Validate(field, "09:05"));
        Assert.NotNull(TemplateFieldFormatter.Validate(field, "25:99"));
        Assert.NotNull(TemplateFieldFormatter.Validate(field, "abc"));
    }

    // ---------- validação e códigos ----------

    [Fact]
    public void Validator_AcusaElementoForaDaArea()
    {
        var geometry = Geometry40x30;
        var layout = new DocumentLayout
        {
            Width = geometry.WidthPoints,
            Height = geometry.HeightPoints,
            AutoHeight = false,
        };
        layout.Elements.Add(new LayoutElement
        {
            Kind = LayoutElementKind.Texto,
            Name = "Fora",
            X = geometry.WidthPoints - 10,
            Width = 40,
            Height = 20,
            Y = 0,
            Text = "texto",
        });

        var result = LabelValidator.Check(new DocumentTemplate { Name = "x", Layout = layout }, geometry);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Contains("Fora", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Validator_AvisaTextoMuitoPequeno()
    {
        var geometry = Geometry40x30;
        var layout = new DocumentLayout
        {
            Width = geometry.WidthPoints,
            Height = geometry.HeightPoints,
            AutoHeight = false,
        };
        layout.Elements.Add(new LayoutElement
        {
            Kind = LayoutElementKind.Texto,
            Name = "Miúdo",
            X = 12,
            Y = 12,
            Width = 100,
            Height = 12,
            Text = "leia-me",
            FontSize = 5,
        });

        var result = LabelValidator.Check(new DocumentTemplate { Name = "x", Layout = layout }, geometry);

        Assert.True(result.IsValid);
        Assert.Contains(result.Warnings, w => w.Contains("legível", StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData("7891234567895", BarcodeSymbology.Ean13, true)]
    [InlineData("7891234567891", BarcodeSymbology.Ean13, false)]
    [InlineData("7891234", BarcodeSymbology.Ean8, true)]
    [InlineData("ABC-123", BarcodeSymbology.Code39, true)]
    [InlineData("Caixa 42", BarcodeSymbology.Code39, true)]
    [InlineData("MiniPrint 01", BarcodeSymbology.Code128, true)]
    public void BarcodeContent_ValidaPorSimbologia(
        string content,
        BarcodeSymbology symbology,
        bool expected)
    {
        Assert.Equal(expected, BarcodeMath.IsValidContent(symbology, content, out _));
    }

    [Fact]
    public void Ean13_CalculaDigitoVerificador()
    {
        Assert.Equal(5, BarcodeMath.ComputeCheckDigit("789123456789"));
    }

    [Fact]
    public void Amostras_CabemNaEtiquetaEValidam()
    {
        var geometry = Geometry40x30;

        foreach (var (name, template) in LabelSamples.CreateAll(geometry))
        {
            template.LabelFormatId = Guid.NewGuid();
            var result = LabelValidator.Check(template, geometry);

            Assert.True(result.IsValid, $"{name}: {string.Join(" | ", result.Errors)}");
            Assert.True(template.Fields.Count >= 2, $"{name} deveria ter campos dinâmicos.");
        }
    }

    private static DocumentTemplate SimpleTemplate()
    {
        var layout = new DocumentLayout { Width = 320, Height = 240, AutoHeight = false };
        layout.Elements.Add(new LayoutElement
        {
            Kind = LayoutElementKind.Texto,
            X = 12,
            Y = 12,
            Width = 200,
            Height = 24,
            Text = "{{codigo}}",
        });

        return new DocumentTemplate
        {
            Name = "Modelo de teste",
            Layout = layout,
            Fields = new List<TemplateField>
            {
                new() { Key = "codigo", Label = "Código" },
                new() { Key = "numero", Label = "Número" },
            },
        };
    }

    private static MonochromeBitmap Blank(int width, int height) =>
        new(width, height, new byte[(width + 7) / 8 * height]);

    private static void SetPixel(MonochromeBitmap bitmap, int x, int y) =>
        bitmap.Bits[(y * bitmap.Stride) + (x >> 3)] |= (byte)(0x80 >> (x & 7));
}
