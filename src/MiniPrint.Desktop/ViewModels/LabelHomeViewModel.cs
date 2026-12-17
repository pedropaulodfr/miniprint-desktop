using System.Collections.ObjectModel;
using System.Windows;
using MiniPrint.Core.Configuration;
using MiniPrint.Core.Labels;
using MiniPrint.Core.Templates;
using MiniPrint.Core.Models;
using Microsoft.Win32;

namespace MiniPrint.Desktop.ViewModels;

/// <summary>
/// Tela inicial da aba Etiquetas: formatos de papel adesivo à esquerda e
/// modelos de etiqueta à direita.
/// </summary>
public sealed class LabelHomeViewModel : ViewModelBase
{
    private const double PreviewPixelsPerMm = 2.6;

    private readonly LabelsViewModel _host;
    private DocumentTemplate? _selectedTemplate;
    private string _statusMessage = string.Empty;
    private LabelPaperFormat? _subscribedFormat;

    public LabelHomeViewModel(LabelsViewModel host)
    {
        _host = host;

        NewFormatCommand = new RelayCommand(_ => CreateFormat());
        DuplicateFormatCommand = new RelayCommand(
            _ => DuplicateFormat(),
            _ => SelectedFormat is not null);
        DeleteFormatCommand = new RelayCommand(
            _ => DeleteFormat(),
            _ => SelectedFormat is not null);

        NewLabelCommand = new RelayCommand(_ => _host.NewVisualTemplate());
        EditLabelCommand = new RelayCommand(_ => EditLabel(), _ => SelectedTemplate is not null);
        UseLabelCommand = new RelayCommand(_ => UseLabel(), _ => SelectedTemplate is not null);
        DuplicateLabelCommand = new RelayCommand(_ => DuplicateLabel(), _ => SelectedTemplate is not null);
        DeleteLabelCommand = new RelayCommand(_ => DeleteLabel(), _ => SelectedTemplate is not null);
        ExportLabelCommand = new RelayCommand(_ => ExportLabel(), _ => SelectedTemplate is not null);
        ImportLabelCommand = new RelayCommand(_ => ImportLabel());
        AddSamplesCommand = new RelayCommand(_ => _host.AddLabelSamples());
        ApplyFormatToTemplateCommand = new RelayCommand(
            _ => ApplyFormatToTemplate(),
            _ => SelectedFormat is not null && SelectedTemplate is not null);
        SwitchToConventionalCommand = new RelayCommand(_ => _host.RequestMode(PaperMode.Convencional));

        SubscribeToFormat(host.ActiveFormat);
        host.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(LabelsViewModel.ActiveFormat))
            {
                SubscribeToFormat(host.ActiveFormat);
                OnPropertyChanged(nameof(SelectedFormat));
                RefreshFormatInfo();
            }
        };

        ReloadTemplates();
        RefreshFormatInfo();
    }

    public LabelsViewModel Host => _host;

    public ObservableCollection<LabelPaperFormat> Formats => _host.Formats;

    public ObservableCollection<DocumentTemplate> Templates { get; } = new();

    /// <summary>Formato selecionado. A edição grava as propriedades do próprio objeto.</summary>
    public LabelPaperFormat? SelectedFormat
    {
        get => _host.ActiveFormat;
        set
        {
            // O ComboBox define null ao reconstruir a lista; não perde o formato.
            if (value is null && _host.Formats.Count > 0)
            {
                return;
            }

            if (!ReferenceEquals(_host.ActiveFormat, value))
            {
                _host.SetActiveFormat(value);
            }
        }
    }

    public DocumentTemplate? SelectedTemplate
    {
        get => _selectedTemplate;
        set
        {
            if (SetProperty(ref _selectedTemplate, value))
            {
                RefreshTemplateInfo();
                RaiseCommands();
            }
        }
    }

    public IReadOnlyList<LabelPaperKind> PaperKinds { get; } =
        new[] { LabelPaperKind.Continua, LabelPaperKind.PreCortada };

    public IReadOnlyList<LabelOrientation> Orientations { get; } =
        new[] { LabelOrientation.Retrato, LabelOrientation.Paisagem };

    public RelayCommand NewFormatCommand { get; }

    public RelayCommand DuplicateFormatCommand { get; }

    public RelayCommand DeleteFormatCommand { get; }

    public RelayCommand NewLabelCommand { get; }

    public RelayCommand EditLabelCommand { get; }

    public RelayCommand UseLabelCommand { get; }

    public RelayCommand DuplicateLabelCommand { get; }

    public RelayCommand DeleteLabelCommand { get; }

    public RelayCommand ExportLabelCommand { get; }

    public RelayCommand ImportLabelCommand { get; }

    public RelayCommand AddSamplesCommand { get; }

    public RelayCommand ApplyFormatToTemplateCommand { get; }

    public RelayCommand SwitchToConventionalCommand { get; }

    public string StatusMessage
    {
        get => _statusMessage;
        private set => SetProperty(ref _statusMessage, value);
    }

    public bool IsEmpty => Templates.Count == 0;

    public string EmptyMessage => "Nenhuma etiqueta criada. Comece com um modelo de exemplo.";

    public bool HasFormat => SelectedFormat is not null;

    public bool HasTemplate => SelectedTemplate is not null;

    // ---------- informações do formato ----------

    public string HeadWidthText =>
        $"Cabeçote: {_host.HeadWidth} pontos " +
        $"({LabelUnits.DotsToMm(_host.HeadWidth):0.#} mm de largura imprimível)";

    public string FormatSizeText => SelectedFormat is null
        ? "Nenhum formato selecionado."
        : $"{LabelUnits.FormatMm(SelectedFormat.EffectiveWidthMm)} × " +
          $"{LabelUnits.FormatMm(SelectedFormat.EffectiveHeightMm)}";

    public string FormatPointsText => SelectedFormat is null
        ? string.Empty
        : $"{SelectedFormat.WidthPoints} × {SelectedFormat.HeightPoints} pontos · " +
          $"{SelectedFormat.WidthPoints * LabelUnits.MillimetersPerDot:0.#} × " +
          $"{SelectedFormat.HeightPoints * LabelUnits.MillimetersPerDot:0.#} mm";

    public string FormatRowText => SelectedFormat is null
        ? string.Empty
        : SelectedFormat.Columns <= 1
            ? "1 etiqueta por linha"
            : $"{SelectedFormat.Columns} etiquetas por linha · {SelectedFormat.RowWidthPoints} de " +
              $"{_host.HeadWidth} pontos";

    public string FormatValidationText { get; private set; } = string.Empty;

    public bool HasFormatErrors { get; private set; }

    public bool HasFormatWarnings { get; private set; }

    public bool IsFormatValid => SelectedFormat is not null && !HasFormatErrors;

    public string FormatStatusText => SelectedFormat is null
        ? "Selecione um formato."
        : HasFormatErrors
            ? "Formato inválido para este cabeçote."
            : HasFormatWarnings
                ? "Formato válido, com avisos."
                : "Formato válido.";

    // Prévia em escala do formato (visual, não é a impressão).
    public double PreviewWidth => SelectedFormat is null
        ? 120
        : Math.Clamp(SelectedFormat.EffectiveWidthMm * PreviewPixelsPerMm, 24, 220);

    public double PreviewHeight => SelectedFormat is null
        ? 90
        : Math.Clamp(SelectedFormat.EffectiveHeightMm * PreviewPixelsPerMm, 24, 240);

    public Thickness PreviewMargin => SelectedFormat is null
        ? new Thickness(0)
        : new Thickness(
            SelectedFormat.MarginLeftMm * PreviewPixelsPerMm,
            SelectedFormat.MarginTopMm * PreviewPixelsPerMm,
            SelectedFormat.MarginRightMm * PreviewPixelsPerMm,
            SelectedFormat.MarginBottomMm * PreviewPixelsPerMm);

    public string PreviewCaption => SelectedFormat is null
        ? string.Empty
        : $"{SelectedFormat.KindText} · margens {SelectedFormat.MarginLeftMm:0.#}/{SelectedFormat.MarginRightMm:0.#} mm" +
          (SelectedFormat.Columns > 1 ? $" · {SelectedFormat.Columns} colunas" : string.Empty);

    // ---------- informações do modelo ----------

    public string TemplateInfoText => SelectedTemplate is null
        ? "Selecione uma etiqueta para usar ou editar."
        : $"{SelectedTemplate.Fields.Count} campo(s) · atualizado em {SelectedTemplate.UpdatedAtText}";

    public string TemplateCompatibilityText { get; private set; } = string.Empty;

    public bool HasCompatibilityWarning { get; private set; }

    // ---------- ações ----------

    private void CreateFormat()
    {
        var format = _host.AddFormat("Novo formato");
        StatusMessage = $"Formato \"{format.Name}\" criado. Ajuste as dimensões e salve.";
        NotifyFormatChanged();
    }

    private void DuplicateFormat()
    {
        if (SelectedFormat is null)
        {
            return;
        }

        var copy = _host.DuplicateFormat(SelectedFormat);
        StatusMessage = $"Formato duplicado como \"{copy.Name}\".";
        NotifyFormatChanged();
    }

    private void DeleteFormat()
    {
        if (SelectedFormat is null)
        {
            return;
        }

        var used = Templates.Count(t => t.LabelFormatId == SelectedFormat.Id);
        var message = used == 0
            ? $"Excluir o formato \"{SelectedFormat.Name}\"?"
            : $"O formato \"{SelectedFormat.Name}\" é usado por {used} etiqueta(s). " +
              "Excluir o formato não altera o desenho já salvo, mas as etiquetas deixam de " +
              "ter o formato vinculado." + Environment.NewLine + Environment.NewLine +
              "Excluir mesmo assim?";

        if (MiniPrint.Desktop.Windows.MessageDialog.Show(
                message,
                "MiniPrint Desktop",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question) != MessageBoxResult.Yes)
        {
            return;
        }

        var name = SelectedFormat.Name;
        _host.DeleteFormat(SelectedFormat);
        StatusMessage = $"Formato \"{name}\" excluído.";
        NotifyFormatChanged();
    }

    private void EditLabel()
    {
        if (SelectedTemplate is not null)
        {
            _host.EditTemplate(SelectedTemplate.Clone(), isNew: false);
        }
    }

    private void UseLabel()
    {
        if (SelectedTemplate is not null)
        {
            _host.UseTemplate(SelectedTemplate);
        }
    }

    private void DuplicateLabel()
    {
        if (SelectedTemplate is not null)
        {
            _host.DuplicateTemplate(SelectedTemplate);
        }
    }

    private void DeleteLabel()
    {
        if (SelectedTemplate is null)
        {
            return;
        }

        if (MiniPrint.Desktop.Windows.MessageDialog.Show(
                $"Excluir a etiqueta \"{SelectedTemplate.Name}\"?" + Environment.NewLine + Environment.NewLine +
                "Esta ação não pode ser desfeita.",
                "MiniPrint Desktop",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question) != MessageBoxResult.Yes)
        {
            return;
        }

        _host.DeleteTemplate(SelectedTemplate);
    }

    private void ExportLabel()
    {
        if (SelectedTemplate is not null)
        {
            _host.ExportToFile(SelectedTemplate);
        }
    }

    private void ImportLabel()
    {
        var dialog = new OpenFileDialog
        {
            Title = "Importar etiqueta",
            Filter = "Modelo do MiniPrint (*.json)|*.json|Todos os arquivos (*.*)|*.*",
            CheckFileExists = true,
        };

        if (dialog.ShowDialog() == true)
        {
            _host.ImportFromFile(dialog.FileName);
        }
    }

    private void ApplyFormatToTemplate()
    {
        if (SelectedTemplate is null || SelectedFormat is null)
        {
            return;
        }

        var template = SelectedTemplate.Clone();
        template.Layout ??= new DocumentLayout();
        template.Layout.Width = SelectedFormat.WidthPoints;
        template.Layout.Height = SelectedFormat.HeightPoints;
        template.Layout.AutoHeight = false;
        template.Layout.MarginLeft = SelectedFormat.MarginLeftPoints;
        template.Layout.MarginRight = SelectedFormat.MarginRightPoints;
        template.Layout.MarginTop = SelectedFormat.MarginTopPoints;
        template.Layout.MarginBottom = SelectedFormat.MarginBottomPoints;
        template.PaperWidth = SelectedFormat.WidthPoints;
        template.LabelFormatId = SelectedFormat.Id;

        var check = LabelValidator.Check(template, SelectedFormat.ToGeometry(_host.HeadWidth));
        _host.UpdateTemplate(template);
        SelectedTemplate = template;

        StatusMessage = check.IsValid
            ? $"Área de \"{template.Name}\" ajustada ao formato \"{SelectedFormat.Name}\"."
            : $"Área ajustada. Atenção: {string.Join(" ", check.Errors)}";
        RefreshTemplateInfo();
    }

    // ---------- atualização ----------

    public void Reload()
    {
        ReloadTemplates();
        RefreshFormatInfo();
    }

    public void ReloadTemplates()
    {
        var previousId = SelectedTemplate?.Id;
        Templates.Clear();

        foreach (var template in _host.Templates.OrderByDescending(t => t.UpdatedAt))
        {
            Templates.Add(template);
        }

        SelectedTemplate = previousId is { } id
            ? Templates.FirstOrDefault(t => t.Id == id)
            : Templates.FirstOrDefault();

        NotifyListState();
    }

    public void SelectTemplate(Guid id)
    {
        ReloadTemplates();
        var match = Templates.FirstOrDefault(t => t.Id == id);
        if (match is not null)
        {
            SelectedTemplate = match;
        }
    }

    public void NotifyFormatChanged()
    {
        OnPropertyChanged(nameof(SelectedFormat));
        RefreshFormatInfo();
    }

    private void SubscribeToFormat(LabelPaperFormat? format)
    {
        if (ReferenceEquals(_subscribedFormat, format))
        {
            return;
        }

        if (_subscribedFormat is not null)
        {
            _subscribedFormat.PropertyChanged -= OnFormatPropertyChanged;
        }

        _subscribedFormat = format;

        if (_subscribedFormat is not null)
        {
            _subscribedFormat.PropertyChanged += OnFormatPropertyChanged;
        }
    }

    private void OnFormatPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        RefreshFormatInfo();
        RefreshTemplateInfo();
    }

    private void RefreshFormatInfo()
    {
        var format = SelectedFormat;
        var validation = format?.Validate(_host.HeadWidth);

        HasFormatErrors = validation is { IsValid: false };
        HasFormatWarnings = validation is { IsValid: true, Warnings.Count: > 0 };

        FormatValidationText = validation is null
            ? "Nenhum formato selecionado."
            : validation.IsValid
                ? validation.Warnings.Count == 0
                    ? "Formato válido."
                    : string.Join(Environment.NewLine, validation.Warnings.Select(w => "• " + w))
                : string.Join(Environment.NewLine, validation.Errors.Select(e => "• " + e));

        OnPropertyChanged(nameof(HasFormat));
        OnPropertyChanged(nameof(FormatSizeText));
        OnPropertyChanged(nameof(FormatPointsText));
        OnPropertyChanged(nameof(FormatRowText));
        OnPropertyChanged(nameof(FormatValidationText));
        OnPropertyChanged(nameof(FormatStatusText));
        OnPropertyChanged(nameof(IsFormatValid));
        OnPropertyChanged(nameof(HasFormatErrors));
        OnPropertyChanged(nameof(HasFormatWarnings));
        OnPropertyChanged(nameof(PreviewWidth));
        OnPropertyChanged(nameof(PreviewHeight));
        OnPropertyChanged(nameof(PreviewMargin));
        OnPropertyChanged(nameof(PreviewCaption));
        RaiseCommands();
    }

    private void RefreshTemplateInfo()
    {
        HasCompatibilityWarning = false;
        TemplateCompatibilityText = string.Empty;

        if (SelectedTemplate is { Layout: { } layout } template && SelectedFormat is { } format)
        {
            var sameSize = layout.Width == format.WidthPoints && layout.Height == format.HeightPoints;
            if (!sameSize)
            {
                HasCompatibilityWarning = true;
                TemplateCompatibilityText =
                    $"O desenho tem {layout.Width} × {layout.Height} pontos e o formato tem " +
                    $"{format.WidthPoints} × {format.HeightPoints}. Use \"Aplicar formato\" ou edite a etiqueta.";
            }
            else if (template.LabelFormatId != format.Id)
            {
                TemplateCompatibilityText = "Etiqueta de outro formato, com a mesma área.";
            }
        }

        OnPropertyChanged(nameof(HasTemplate));
        OnPropertyChanged(nameof(TemplateInfoText));
        OnPropertyChanged(nameof(TemplateCompatibilityText));
        OnPropertyChanged(nameof(HasCompatibilityWarning));
        RaiseCommands();
    }

    private void NotifyListState()
    {
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(EmptyMessage));
        RefreshTemplateInfo();
    }

    private void RaiseCommands()
    {
        DuplicateFormatCommand.RaiseCanExecuteChanged();
        DeleteFormatCommand.RaiseCanExecuteChanged();
        EditLabelCommand.RaiseCanExecuteChanged();
        UseLabelCommand.RaiseCanExecuteChanged();
        DuplicateLabelCommand.RaiseCanExecuteChanged();
        DeleteLabelCommand.RaiseCanExecuteChanged();
        ExportLabelCommand.RaiseCanExecuteChanged();
        ApplyFormatToTemplateCommand.RaiseCanExecuteChanged();
    }
}
