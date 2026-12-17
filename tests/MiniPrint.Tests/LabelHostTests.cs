using MiniPrint.Core.Configuration;
using MiniPrint.Core.Labels;
using MiniPrint.Core.Logging;
using MiniPrint.Core.Templates;
using MiniPrint.Desktop;
using MiniPrint.Desktop.Services;
using MiniPrint.Desktop.ViewModels;
using Xunit;

namespace MiniPrint.Tests;

/// <summary>
/// Integração da aba Etiquetas: semeadura de formatos, criação a partir do
/// formato, persistência em arquivo próprio e abertura da tela de impressão.
/// Usa arquivos temporários; não toca nos dados reais do usuário.
/// </summary>
public class LabelHostTests
{
    [Fact]
    public void Host_SeedsThePresetsAndRestoresTheLastFormat()
    {
        using var scope = new HostScope();
        var host = scope.CreateHost();

        Assert.Equal(7, host.Formats.Count);
        Assert.NotNull(host.ActiveFormat);
        Assert.Equal(host.ActiveFormat!.Id, host.Services.Settings.Labels.LastFormatId);
        Assert.True(host.IsLabelHost);

        // O cabeçote da SC03h é 384 pontos: 48 mm.
        Assert.Equal(384, host.HeadWidth);
        Assert.Contains(host.Formats, f => f.WidthMm == 20 && f.HeightMm == 30);
    }

    [Fact]
    public void NewTemplate_UsesTheActiveFormatAndOpensTheLabelEditor()
    {
        using var scope = new HostScope();
        var host = scope.CreateHost();
        var format = host.Formats.First(f => f.WidthMm == 40 && f.HeightMm == 30);
        host.SetActiveFormat(format);

        var template = host.CreateTemplateFromFormat(format, "Teste 40 × 30");

        Assert.Equal(format.Id, template.LabelFormatId);
        Assert.NotNull(template.Layout);
        Assert.Equal(320, template.Layout!.Width);
        Assert.Equal(240, template.Layout.Height);
        Assert.False(template.Layout.AutoHeight);

        host.EditTemplate(template, isNew: true);
        var editor = Assert.IsType<VisualEditorViewModel>(host.Current);

        Assert.True(editor.IsLabelMode);
        Assert.Equal(320, editor.PaperWidth);
        Assert.False(editor.AutoHeight);
        Assert.Contains("mm", editor.LabelFormatText);
        Assert.NotNull(editor.LabelFormat);
        Assert.Equal(format.Id, editor.LabelFormat!.Id);
    }

    [Fact]
    public void SaveTemplate_PersistsInLabelFileSeparateFromDocumentModels()
    {
        using var scope = new HostScope();
        var host = scope.CreateHost();
        var format = host.Formats.First();
        var template = host.CreateTemplateFromFormat(format, "Etiqueta persistida");

        host.SaveTemplate(template, isNew: true);

        Assert.Single(host.Templates);
        Assert.True(File.Exists(scope.LabelsPath));

        // Um segundo host lendo o mesmo arquivo recupera a etiqueta.
        var reloaded = scope.CreateHost();
        var saved = Assert.Single(reloaded.Templates);
        Assert.Equal("Etiqueta persistida", saved.Name);
        Assert.Equal(format.Id, saved.LabelFormatId);
    }

    [Fact]
    public void Samples_AreAddedInTheActiveFormatAndOpenThePrintScreen()
    {
        using var scope = new HostScope();
        var host = scope.CreateHost();
        var format = host.Formats.First(f => f.WidthMm == 40 && f.HeightMm == 30);
        host.SetActiveFormat(format);

        host.AddLabelSamples();

        Assert.Equal(5, host.Templates.Count);
        Assert.All(host.Templates, t => Assert.Equal(format.Id, t.LabelFormatId));
        Assert.All(host.Templates, t => Assert.Equal(format.WidthPoints, t.Layout!.Width));

        var product = host.Templates.First(t => t.Name.Contains("produto", StringComparison.OrdinalIgnoreCase));
        host.UseTemplate(product);

        var print = Assert.IsType<LabelPrintViewModel>(host.Current);
        Assert.Equal(product.Name, print.TemplateName);
        Assert.False(print.HasBlockingErrors, print.BlockingText);
        Assert.True(print.TotalLabels >= 1);
        Assert.Contains("mm", print.LabelSizeText);
    }

    [Fact]
    public void DeletingAFormatDoesNotBreakTheSavedTemplate()
    {
        using var scope = new HostScope();
        var host = scope.CreateHost();
        var format = host.AddFormat("Formato descartável");
        var template = host.CreateTemplateFromFormat(format, "Etiqueta órfã");
        host.SaveTemplate(template, isNew: true);

        host.DeleteFormat(format);

        Assert.DoesNotContain(host.Formats, f => f.Id == format.Id);
        var saved = Assert.Single(host.Templates);
        Assert.Equal(format.WidthPoints, saved.Layout!.Width);
    }

    /// <summary>Ambiente isolado em uma pasta temporária.</summary>
    private sealed class HostScope : IDisposable
    {
        private readonly string _directory = Path.Combine(
            Path.GetTempPath(),
            "miniprint-labelhost-" + Guid.NewGuid().ToString("N"));

        public HostScope()
        {
            Directory.CreateDirectory(_directory);
        }

        public string LabelsPath => Path.Combine(_directory, "labels.json");

        private string FormatsPath => Path.Combine(_directory, "formats.json");

        private string SettingsPath => Path.Combine(_directory, "settings.json");

        private string HistoryPath => Path.Combine(_directory, "history.json");

        public LabelsViewModel CreateHost()
        {
            var log = new DiagnosticLog(persistToDisk: false);
            var services = new AppServices(
                new AppSettings(),
                new JsonSettingsStore(SettingsPath),
                new JsonPrintHistoryStore(HistoryPath),
                log,
                new PrinterService(log));

            return new LabelsViewModel(
                services,
                new JsonTemplateStore(LabelsPath),
                new JsonLabelFormatStore(FormatsPath));
        }

        public void Dispose()
        {
            try
            {
                Directory.Delete(_directory, recursive: true);
            }
            catch (Exception)
            {
                // Pasta temporária; a limpeza não pode falhar o teste.
            }
        }
    }
}
