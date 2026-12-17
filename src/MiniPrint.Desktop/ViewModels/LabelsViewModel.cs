using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using MiniPrint.Core.Configuration;
using MiniPrint.Core.Labels;
using MiniPrint.Core.Models;
using MiniPrint.Core.Templates;
using MiniPrint.Imaging;
using Microsoft.Win32;
using TextAlignment = MiniPrint.Core.Configuration.TextAlignment;

namespace MiniPrint.Desktop.ViewModels;

/// <summary>
/// Aba Etiquetas: mantém formatos de papel adesivo, modelos de etiqueta e as
/// três telas (início, editor e impressão). É o host compartilhado com o
/// editor visual, exatamente como a aba Modelos.
/// </summary>
public sealed class LabelsViewModel : ViewModelBase, ITemplateHost, ILabelHost
{
    private readonly ITemplateStore _templateStore;
    private readonly ILabelFormatStore _formatStore;
    private readonly List<DocumentTemplate> _templates = new();

    private LabelPaperFormat? _activeFormat;
    private object _current;
    private string _statusMessage = string.Empty;

    public LabelsViewModel(
        AppServices services,
        ITemplateStore? templateStore = null,
        ILabelFormatStore? formatStore = null)
    {
        Services = services;
        _templateStore = templateStore ?? new JsonTemplateStore(AppPaths.LabelsFile);
        _formatStore = formatStore ?? new JsonLabelFormatStore();

        LoadFormats();
        LoadTemplates();

        Home = new LabelHomeViewModel(this);
        _current = Home;

        var last = services.Settings.Labels.LastFormatId;
        SetActiveFormat(Formats.FirstOrDefault(f => f.Id == last) ?? Formats.FirstOrDefault());
    }

    public AppServices Services { get; }

    public LabelHomeViewModel Home { get; }

    public ObservableCollection<LabelPaperFormat> Formats { get; } = new();

    public IReadOnlyList<DocumentTemplate> Templates => _templates;

    public bool IsLabelHost => true;

    /// <summary>Largura física do cabeçote, em pontos.</summary>
    public int HeadWidth => Services.PaperWidth;

    /// <summary>Formato de papel ativo (dimensões, espaçamento e posição no rolo).</summary>
    public LabelPaperFormat? ActiveFormat
    {
        get => _activeFormat;
        private set
        {
            if (ReferenceEquals(_activeFormat, value))
            {
                return;
            }

            if (_activeFormat is not null)
            {
                _activeFormat.PropertyChanged -= OnActiveFormatChanged;
            }

            _activeFormat = value;

            if (_activeFormat is not null)
            {
                _activeFormat.PropertyChanged += OnActiveFormatChanged;
            }

            OnPropertyChanged();
            OnPropertyChanged(nameof(ActiveFormatText));
            OnPropertyChanged(nameof(IsFormatValid));
            Home.NotifyFormatChanged();

            if (_activeFormat is not null)
            {
                Services.Settings.Labels.LastFormatId = _activeFormat.Id;
                Services.SaveSettings();
            }
        }
    }

    public string ActiveFormatText => _activeFormat is null
        ? "Nenhum formato selecionado"
        : $"{_activeFormat.Name} · {_activeFormat.Summary}";

    public bool IsFormatValid => _activeFormat is not null &&
                                 _activeFormat.Validate(HeadWidth).IsValid;

    /// <summary>Pedido de troca de modo (a janela principal navega entre abas).</summary>
    public Action<PaperMode>? ModeChanged { get; set; }

    public void RequestMode(PaperMode mode)
    {
        Services.Settings.PaperMode = mode;
        Services.SaveSettings();
        ModeChanged?.Invoke(mode);
    }

    /// <summary>ViewModel da tela atual (início, editor ou impressão).</summary>
    public object Current
    {
        get => _current;
        private set => SetProperty(ref _current, value);
    }

    public string StatusMessage
    {
        get => _statusMessage;
        private set => SetProperty(ref _statusMessage, value);
    }

    /// <summary>Troca o formato ativo e salva a preferência.</summary>
    public void SetActiveFormat(LabelPaperFormat? format)
    {
        ActiveFormat = format;
    }

    public LabelPaperFormat? FindFormat(Guid? id) =>
        id is null ? null : Formats.FirstOrDefault(f => f.Id == id.Value);

    public LabelPaperFormat ResolveFormat(DocumentTemplate template) =>
        FindFormat(template.LabelFormatId) ?? ActiveFormat ?? Formats.FirstOrDefault() ?? CreateFallbackFormat(template);

    // ---------- telas ----------

    public void ShowTemplateList()
    {
        Home.Reload();
        Current = Home;
    }

    public void EditTemplate(DocumentTemplate template, bool isNew)
    {
        // O formato do modelo define espaçamentos e posição no rolo.
        if (FindFormat(template.LabelFormatId) is { } format)
        {
            SetActiveFormat(format);
        }

        Current = new VisualEditorViewModel(this, template, isNew);
        StatusMessage = isNew ? "Nova etiqueta." : $"Editando \"{template.Name}\".";
    }

    public void NewVisualTemplate()
    {
        var format = ActiveFormat ?? Formats.FirstOrDefault();
        if (format is null)
        {
            StatusMessage = "Crie um formato de papel antes de desenhar uma etiqueta.";
            return;
        }

        var template = CreateTemplateFromFormat(format, SuggestNewName());
        EditTemplate(template, isNew: true);
    }

    public void UseTemplate(DocumentTemplate template)
    {
        var format = ResolveFormat(template);
        SetActiveFormat(format);
        Current = new LabelPrintViewModel(this, template, format);
        StatusMessage = $"Preenchendo \"{template.Name}\".";
    }

    /// <summary>Abre a impressão do formato/modelo selecionado a partir da tela inicial.</summary>
    public void OpenPrint(DocumentTemplate template) => UseTemplate(template);

    /// <summary>Cria um desenho em branco no tamanho do formato informado.</summary>
    public DocumentTemplate CreateTemplateFromFormat(LabelPaperFormat format, string name)
    {
        var geometry = format.ToGeometry(HeadWidth);
        var layout = new DocumentLayout
        {
            Width = geometry.WidthPoints,
            Height = geometry.HeightPoints,
            AutoHeight = false,
            MarginLeft = geometry.MarginLeftPoints,
            MarginRight = geometry.MarginRightPoints,
            MarginTop = geometry.MarginTopPoints,
            MarginBottom = geometry.MarginBottomPoints,
            GridSize = 4,
            SnapToGrid = true,
        };

        layout.Elements.Add(new LayoutElement
        {
            Kind = LayoutElementKind.Texto,
            Name = "Título",
            X = layout.MarginLeft,
            Y = layout.MarginTop,
            Width = Math.Max(40, layout.Width - layout.MarginLeft - layout.MarginRight),
            Height = 28,
            Text = "TÍTULO DA ETIQUETA",
            FontSize = 13,
            Bold = true,
            Alignment = TextAlignment.Centro,
        });

        return new DocumentTemplate
        {
            Name = name,
            Description = $"Etiqueta de {LabelUnits.DotsToMm(geometry.WidthPoints):0.#} × " +
                          $"{LabelUnits.DotsToMm(geometry.HeightPoints):0.#} mm",
            PaperWidth = geometry.WidthPoints,
            Layout = layout,
            LabelFormatId = format.Id,
        };
    }

    // ---------- persistência de modelos ----------

    public void SaveTemplate(DocumentTemplate template, bool isNew)
    {
        template.UpdatedAt = DateTimeOffset.Now;
        template.LabelFormatId = ActiveFormat?.Id ?? template.LabelFormatId;
        template.Layout ??= new DocumentLayout();

        // Em etiquetas a altura é sempre fixa: a área é a física do papel.
        template.Layout.AutoHeight = false;
        if (template.Layout.Height <= 0)
        {
            template.Layout.Height = ActiveFormat?.HeightPoints ?? 240;
        }

        var index = _templates.FindIndex(t => t.Id == template.Id);
        if (index >= 0)
        {
            _templates[index] = template;
        }
        else
        {
            template.CreatedAt = isNew ? DateTimeOffset.Now : template.CreatedAt;
            _templates.Add(template);
        }

        PersistTemplates();
        StatusMessage = isNew
            ? $"Etiqueta \"{template.Name}\" criada."
            : $"Etiqueta \"{template.Name}\" salva.";
        ShowTemplateList();
        Home.SelectTemplate(template.Id);
    }

    /// <summary>Atualiza o modelo sem sair da tela atual (usado ao ajustar a área).</summary>
    public void UpdateTemplate(DocumentTemplate template)
    {
        template.UpdatedAt = DateTimeOffset.Now;
        var index = _templates.FindIndex(t => t.Id == template.Id);
        if (index >= 0)
        {
            _templates[index] = template;
        }
        else
        {
            _templates.Add(template);
        }

        PersistTemplates();
        Home.ReloadTemplates();
    }

    public void DeleteTemplate(DocumentTemplate template)
    {
        _templates.RemoveAll(t => t.Id == template.Id);
        PersistTemplates();
        StatusMessage = $"Etiqueta \"{template.Name}\" excluída.";
        Home.ReloadTemplates();
    }

    public void DuplicateTemplate(DocumentTemplate template)
    {
        var copy = template.Clone(newIdentity: true);
        copy.Name = BuildCopyName(template.Name);
        _templates.Add(copy);
        PersistTemplates();
        StatusMessage = $"Etiqueta duplicada como \"{copy.Name}\".";
        ShowTemplateList();
        Home.SelectTemplate(copy.Id);
    }

    public void AddSample(DocumentTemplate sample)
    {
        var copy = sample.Clone(newIdentity: true);
        copy.Name = BuildCopyName(sample.Name);
        copy.LabelFormatId = ActiveFormat?.Id;
        _templates.Add(copy);
        PersistTemplates();
        StatusMessage = $"Modelo de exemplo \"{copy.Name}\" adicionado.";
        ShowTemplateList();
        Home.SelectTemplate(copy.Id);
    }

    /// <summary>Adiciona os exemplos prontos no tamanho do formato ativo.</summary>
    public void AddLabelSamples()
    {
        var format = ActiveFormat ?? Formats.FirstOrDefault();
        if (format is null)
        {
            StatusMessage = "Crie um formato de papel antes de adicionar exemplos.";
            return;
        }

        var geometry = format.ToGeometry(HeadWidth);
        var added = 0;
        foreach (var (name, template) in LabelSamples.CreateAll(geometry))
        {
            var copy = template.Clone(newIdentity: true);
            copy.Name = BuildCopyName(name);
            copy.LabelFormatId = format.Id;
            _templates.Add(copy);
            added++;
        }

        PersistTemplates();
        StatusMessage = $"{added} modelos de etiqueta adicionados.";
        ShowTemplateList();
    }

    public void RefreshTemplateList()
    {
        LoadTemplates();
        Home.ReloadTemplates();
    }

    public DocumentTemplate? ImportFromFile(string path)
    {
        try
        {
            var json = File.ReadAllText(path);
            var result = TemplateSerializer.Deserialize(json);
            if (!result.Success || result.Template is null)
            {
                MiniPrint.Desktop.Windows.MessageDialog.Show(
                    "O arquivo não pôde ser importado:" + Environment.NewLine + Environment.NewLine +
                    result.ErrorText,
                    "MiniPrint Desktop",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
                return null;
            }

            var template = result.Template;
            template.Name = BuildCopyName(template.Name);
            template.LabelFormatId ??= ActiveFormat?.Id;
            _templates.Add(template);
            PersistTemplates();
            StatusMessage = $"Etiqueta \"{template.Name}\" importada.";
            ShowTemplateList();
            Home.SelectTemplate(template.Id);
            return template;
        }
        catch (Exception ex)
        {
            MiniPrint.Desktop.Windows.MessageDialog.Show(
                $"Falha ao ler o arquivo: {ex.Message}",
                "MiniPrint Desktop",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return null;
        }
    }

    public void ExportToFile(DocumentTemplate template)
    {
        var dialog = new SaveFileDialog
        {
            Title = "Exportar etiqueta",
            Filter = "Modelo do MiniPrint (*.json)|*.json",
            FileName = TemplateFieldFormatter.SuggestKey(template.Name) + ".json",
        };

        if (dialog.ShowDialog() != true)
        {
            return;
        }

        try
        {
            File.WriteAllText(dialog.FileName, TemplateSerializer.Serialize(template));
            StatusMessage = $"Etiqueta exportada em {dialog.FileName}";
        }
        catch (Exception ex)
        {
            MiniPrint.Desktop.Windows.MessageDialog.Show(
                $"Falha ao exportar: {ex.Message}",
                "MiniPrint Desktop",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
    }

    // ---------- formatos ----------

    public void PersistFormats()
    {
        try
        {
            _formatStore.Save(Formats.ToList());
        }
        catch (Exception ex)
        {
            Services.Log.Error("Etiquetas", $"Falha ao salvar formatos: {ex.Message}");
            StatusMessage = $"Não foi possível salvar os formatos: {ex.Message}";
        }
    }

    public LabelPaperFormat AddFormat(string name)
    {
        var format = new LabelPaperFormat
        {
            Name = name,
            WidthMm = 40,
            HeightMm = 30,
            MarginLeftMm = 1,
            MarginRightMm = 1,
            MarginTopMm = 1,
            MarginBottomMm = 1,
            GapVerticalMm = 2,
            GapHorizontalMm = 2,
        };

        Formats.Add(format);
        PersistFormats();
        SetActiveFormat(format);
        StatusMessage = $"Formato \"{format.Name}\" criado.";
        return format;
    }

    public LabelPaperFormat DuplicateFormat(LabelPaperFormat source)
    {
        var copy = source.Clone(newIdentity: true);
        copy.Name = BuildFormatCopyName(source.Name);
        Formats.Add(copy);
        PersistFormats();
        SetActiveFormat(copy);
        StatusMessage = $"Formato duplicado como \"{copy.Name}\".";
        return copy;
    }

    public void DeleteFormat(LabelPaperFormat format)
    {
        Formats.Remove(format);
        PersistFormats();
        if (ReferenceEquals(ActiveFormat, format))
        {
            SetActiveFormat(Formats.FirstOrDefault());
        }

        StatusMessage = $"Formato \"{format.Name}\" excluído.";
        Home.NotifyFormatChanged();
    }

    public string BuildFormatCopyName(string name)
    {
        var baseName = string.IsNullOrWhiteSpace(name) ? "Formato" : name.Trim();
        if (!Formats.Any(f => string.Equals(f.Name, baseName, StringComparison.OrdinalIgnoreCase)))
        {
            return baseName;
        }

        for (var i = 2; i < 100; i++)
        {
            var candidate = $"{baseName} ({i})";
            if (!Formats.Any(f => string.Equals(f.Name, candidate, StringComparison.OrdinalIgnoreCase)))
            {
                return candidate;
            }
        }

        return baseName + " " + Guid.NewGuid().ToString("N")[..4];
    }

    // ---------- impressão ----------

    public MonochromeBitmap RenderLabel(
        DocumentTemplate template,
        IReadOnlyDictionary<string, string> values,
        LabelRenderOptions? options = null)
    {
        var format = ResolveFormat(template);
        return LabelRenderer.Render(template, values, format.ToGeometry(HeadWidth), options);
    }

    // ---------- carregamento ----------

    private void LoadFormats()
    {
        Formats.Clear();
        try
        {
            var loaded = _formatStore.Load();
            if (loaded.Count == 0)
            {
                loaded = LabelPaperFormat.CreatePresets();
                _formatStore.Save(loaded);
            }

            foreach (var format in loaded)
            {
                Formats.Add(format);
            }
        }
        catch (Exception ex)
        {
            Services.Log.Error("Etiquetas", $"Falha ao carregar formatos: {ex.Message}");
            foreach (var format in LabelPaperFormat.CreatePresets())
            {
                Formats.Add(format);
            }
        }
    }

    private void LoadTemplates()
    {
        _templates.Clear();
        try
        {
            _templates.AddRange(_templateStore.Load());
        }
        catch (Exception ex)
        {
            Services.Log.Error("Etiquetas", $"Falha ao carregar etiquetas: {ex.Message}");
        }
    }

    private void PersistTemplates()
    {
        try
        {
            _templateStore.Save(_templates);
        }
        catch (Exception ex)
        {
            Services.Log.Error("Etiquetas", $"Falha ao salvar etiquetas: {ex.Message}");
            StatusMessage = $"Não foi possível salvar as etiquetas: {ex.Message}";
        }
    }

    private void OnActiveFormatChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        // O formato é editado ao vivo na tela inicial: grava a cada alteração.
        PersistFormats();
        OnPropertyChanged(nameof(ActiveFormatText));
        OnPropertyChanged(nameof(IsFormatValid));
    }

    private string SuggestNewName()
    {
        for (var i = 1; i < 100; i++)
        {
            var candidate = $"Nova etiqueta {i}";
            if (!_templates.Any(t => string.Equals(t.Name, candidate, StringComparison.OrdinalIgnoreCase)))
            {
                return candidate;
            }
        }

        return "Nova etiqueta";
    }

    private string BuildCopyName(string name)
    {
        var baseName = string.IsNullOrWhiteSpace(name) ? "Etiqueta" : name.Trim();
        if (!_templates.Any(t => string.Equals(t.Name, baseName, StringComparison.OrdinalIgnoreCase)))
        {
            return baseName;
        }

        for (var i = 2; i < 100; i++)
        {
            var candidate = $"{baseName} ({i})";
            if (!_templates.Any(t => string.Equals(t.Name, candidate, StringComparison.OrdinalIgnoreCase)))
            {
                return candidate;
            }
        }

        return baseName + " " + Guid.NewGuid().ToString("N")[..4];
    }

    private static LabelPaperFormat CreateFallbackFormat(DocumentTemplate template)
    {
        var width = template.Layout?.Width ?? template.PaperWidth;
        var height = template.Layout?.Height ?? 240;
        return new LabelPaperFormat
        {
            Name = "Área do modelo",
            WidthMm = LabelUnits.DotsToMm(width),
            HeightMm = LabelUnits.DotsToMm(height),
            MarginLeftMm = LabelUnits.DotsToMm(template.Layout?.MarginLeft ?? 8),
            MarginRightMm = LabelUnits.DotsToMm(template.Layout?.MarginRight ?? 8),
            MarginTopMm = LabelUnits.DotsToMm(template.Layout?.MarginTop ?? 8),
            MarginBottomMm = LabelUnits.DotsToMm(template.Layout?.MarginBottom ?? 8),
            GapVerticalMm = 2,
        };
    }
}
