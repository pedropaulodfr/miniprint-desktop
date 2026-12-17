using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using MiniPrint.Core.Labels;
using MiniPrint.Core.Models;
using MiniPrint.Core.Templates;
using MiniPrint.Desktop.Services;
using MiniPrint.Imaging;
using Microsoft.Win32;

namespace MiniPrint.Desktop.ViewModels;

/// <summary>Uma linha da lista de etiquetas com conteúdo próprio.</summary>
public sealed class LabelBatchRowViewModel : ViewModelBase
{
    private readonly DocumentTemplate _template;
    private string _name;
    private int _copies = 1;

    public LabelBatchRowViewModel(
        DocumentTemplate template,
        IReadOnlyDictionary<string, string>? values = null)
    {
        _template = template;
        _name = string.Empty;

        foreach (var field in template.Fields.Where(f => template.IsFieldUsed(f.Key)))
        {
            var input = new TemplateFieldInput(field);
            if (values is not null && values.TryGetValue(field.Key, out var value))
            {
                input.Value = value;
            }

            input.PropertyChanged += (_, _) =>
            {
                OnPropertyChanged(nameof(Summary));
                Changed?.Invoke(this, EventArgs.Empty);
            };
            Inputs.Add(input);
        }
    }

    public event EventHandler? Changed;

    public ObservableCollection<TemplateFieldInput> Inputs { get; } = new();

    public string Name
    {
        get => _name;
        set
        {
            if (SetProperty(ref _name, value))
            {
                Changed?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    public int Copies
    {
        get => _copies;
        set
        {
            if (SetProperty(ref _copies, Math.Clamp(value, 1, 100)))
            {
                Changed?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    public string Summary => LabelBatchPlanner.DescribeValues(_template, CollectValues());

    public Dictionary<string, string> CollectValues()
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var input in Inputs)
        {
            values[input.Key] = input.Value;
        }

        return values;
    }

    public LabelBatchEntry ToEntry() => new()
    {
        Name = Name,
        Copies = Copies,
        Values = CollectValues(),
    };
}

/// <summary>
/// Tela de impressão de etiquetas: preenchimento dos campos, lote (iguais ou
/// com conteúdos diferentes), numeração sequencial, pré-visualização real,
/// controles de alimentação e envio pela conexão Bluetooth existente.
/// </summary>
public sealed class LabelPrintViewModel : ViewModelBase
{
    private readonly LabelsViewModel _host;
    private readonly DocumentTemplate _template;
    private readonly LabelPaperFormat _format;
    private readonly DispatcherTimer _previewTimer;

    private CancellationTokenSource? _printCts;
    private int _renderGeneration;
    private int _previewScale = 3;
    private bool _isRendering;
    private bool _hasPreview;
    private string _previewInfo = "Gerando pré-visualização...";
    private BitmapSource? _previewImage;
    private BitmapSource? _stripPreviewImage;
    private string _stripInfo = "A prévia da tira aparece ao gerar ou imprimir o lote.";
    private MonochromeBitmap? _previewBitmap;
    private MonochromeBitmap? _stripBitmap;

    private LabelBatchMode _batchMode = LabelBatchMode.Iguais;
    private int _quantity = 1;
    private int _copies = 1;
    private LabelBatchRowViewModel? _selectedRow;

    private bool _sequentialEnabled;
    private string? _sequentialFieldKey;
    private int _sequentialStart = 1;
    private int _sequentialStep = 1;
    private int _sequentialDigits = 3;
    private string _sequentialPrefix = string.Empty;
    private string _sequentialSuffix = string.Empty;

    private bool _isPrinting;
    private double _progress;
    private string _progressMessage = string.Empty;
    private string _statusMessage = string.Empty;
    private int _totalLabels;
    private string _blockingText = string.Empty;
    private string _warningsText = string.Empty;
    private bool _hasBlockingErrors;
    private bool _hasWarnings;

    private bool _isFeeding;
    private double _feedMm = 10;

    public LabelPrintViewModel(LabelsViewModel host, DocumentTemplate template, LabelPaperFormat format)
    {
        _host = host;
        _template = template;
        _format = format;

        foreach (var field in template.Fields.Where(f => template.IsFieldUsed(f.Key)))
        {
            var input = new TemplateFieldInput(field);
            input.PropertyChanged += (_, _) =>
            {
                SchedulePreview();
                UpdateValidation();
            };
            Inputs.Add(input);
        }

        _previewTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
        _previewTimer.Tick += async (_, _) =>
        {
            _previewTimer.Stop();
            await RefreshPreviewAsync();
        };

        RefreshPreviewCommand = new AsyncRelayCommand(_ => RefreshPreviewAsync(), null, HandleError);
        RefreshStripCommand = new AsyncRelayCommand(_ => RefreshStripAsync(), null, HandleError);
        ExportLabelPngCommand = new AsyncRelayCommand(_ => ExportPngAsync(false), _ => _previewBitmap is not null, HandleError);
        ExportStripPngCommand = new AsyncRelayCommand(_ => ExportPngAsync(true), _ => _stripBitmap is not null, HandleError);
        ZoomInCommand = new RelayCommand(_ => PreviewScale = Math.Min(8, PreviewScale + 1));
        ZoomOutCommand = new RelayCommand(_ => PreviewScale = Math.Max(1, PreviewScale - 1));

        PrintCommand = new AsyncRelayCommand(_ => PrintAsync(), _ => !IsPrinting && !IsFeeding, HandleError);
        CancelCommand = new RelayCommand(CancelPrint, () => IsPrinting);
        BackCommand = new RelayCommand(_ => _host.ShowTemplateList());
        SwitchToConventionalCommand = new RelayCommand(_ => _host.RequestMode(PaperMode.Convencional));

        AddRowCommand = new RelayCommand(_ => AddRow());
        DuplicateRowCommand = new RelayCommand(_ => DuplicateRow(), _ => Rows.Count > 0);
        RemoveRowCommand = new RelayCommand(_ => RemoveRow(), _ => Rows.Count > 0);
        ClearRowsCommand = new RelayCommand(_ => ClearRows(), _ => Rows.Count > 0);
        GenerateRowsCommand = new RelayCommand(_ => GenerateRows());
        FitTemplateCommand = new RelayCommand(_ => FitTemplateToFormat(), _ => !IsPrinting);

        FeedOneLabelCommand = new AsyncRelayCommand(_ => FeedAsync(FeedOneLabelPoints(), "Avançar uma etiqueta"));
        FeedLeadCommand = new AsyncRelayCommand(_ => FeedAsync(_format.LeadOffsetPoints, "Posicionar início do rolo"));
        FeedCustomCommand = new AsyncRelayCommand(_ => FeedAsync(LabelUnits.MmToDots(FeedMm), $"Avançar {FeedMm:0.#} mm"));

        LoadQualityFromSettings();
        _previewScale = InitialPreviewScale();

        if (template.Fields.Any(f => template.IsFieldUsed(f.Key)))
        {
            // Só assume um campo quando o nome dele sugere contador; nome de
            // produto não pode virar número sem o usuário pedir.
            _sequentialFieldKey = template.Fields
                .Where(f => template.IsFieldUsed(f.Key))
                .FirstOrDefault(LooksLikeSequentialField)?.Key;
        }

        if (Inputs.Count == 0)
        {
            StatusMessage = "Esta etiqueta não tem campos: o conteúdo é fixo.";
        }

        AddRow(); // a lista já nasce com uma linha pronta para editar
        UpdateValidation();
        _ = RefreshPreviewAsync();
    }

    // ---------- identidade ----------

    public string TemplateName => _template.Name;

    public string FormatName => _format.Name;

    public string FormatSummary =>
        $"{_format.EffectiveWidthMm:0.#} × {_format.EffectiveHeightMm:0.#} mm · " +
        $"{_format.WidthPoints} × {_format.HeightPoints} pontos · {_format.KindText}";

    public string LabelSizeText => $"Área da etiqueta: {LabelUnits.DescribeSize(_format.WidthPoints, _format.HeightPoints)}";

    public string HeadWidthText => $"Cabeçote: {_host.HeadWidth} pontos";

    public string PitchText =>
        $"Passo no rolo: altura {LabelUnits.FormatMm(LabelUnits.DotsToMm(_format.HeightPoints))} + " +
        $"espaço {LabelUnits.FormatMm(_format.GapVerticalMm)}";

    // ---------- campos ----------

    public ObservableCollection<TemplateFieldInput> Inputs { get; } = new();

    public bool HasFields => Inputs.Count > 0;

    // ---------- lote ----------

    public IReadOnlyList<LabelBatchMode> BatchModes { get; } =
        new[] { LabelBatchMode.Iguais, LabelBatchMode.Lista };

    public LabelBatchMode BatchMode
    {
        get => _batchMode;
        set
        {
            if (SetProperty(ref _batchMode, value))
            {
                OnPropertyChanged(nameof(IsEqualMode));
                OnPropertyChanged(nameof(IsListMode));
                OnPropertyChanged(nameof(BatchModeIndex));
                UpdateValidation();
                SchedulePreview();
            }
        }
    }

    /// <summary>Índice das abas "Todas iguais" / "Conteúdos diferentes".</summary>
    public int BatchModeIndex
    {
        get => BatchMode == LabelBatchMode.Lista ? 1 : 0;
        set => BatchMode = value == 1 ? LabelBatchMode.Lista : LabelBatchMode.Iguais;
    }

    public bool IsEqualMode => BatchMode == LabelBatchMode.Iguais;

    public bool IsListMode => BatchMode == LabelBatchMode.Lista;

    /// <summary>Quantidade de etiquetas no modo "todas iguais".</summary>
    public int Quantity
    {
        get => _quantity;
        set
        {
            if (SetProperty(ref _quantity, Math.Clamp(value, 1, LabelBatchPlanner.MaxLabelsPerJob)))
            {
                UpdateValidation();
            }
        }
    }

    /// <summary>Cópias de cada etiqueta do lote.</summary>
    public int Copies
    {
        get => _copies;
        set
        {
            if (SetProperty(ref _copies, Math.Clamp(value, 1, 100)))
            {
                UpdateValidation();
            }
        }
    }

    public ObservableCollection<LabelBatchRowViewModel> Rows { get; } = new();

    public LabelBatchRowViewModel? SelectedRow
    {
        get => _selectedRow;
        set
        {
            if (SetProperty(ref _selectedRow, value))
            {
                RaiseRowCommands();
            }
        }
    }

    public int RowCount => Rows.Count;

    public int TotalLabels
    {
        get => _totalLabels;
        private set
        {
            if (SetProperty(ref _totalLabels, value))
            {
                OnPropertyChanged(nameof(TotalLabelsText));
                PrintCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public string TotalLabelsText => TotalLabels switch
    {
        0 => "Nenhuma etiqueta para imprimir",
        1 => "1 etiqueta",
        _ => $"{TotalLabels} etiquetas",
    };

    // ---------- numeração sequencial ----------

    public bool SequentialEnabled
    {
        get => _sequentialEnabled;
        set
        {
            if (SetProperty(ref _sequentialEnabled, value))
            {
                if (value && string.IsNullOrWhiteSpace(_sequentialFieldKey))
                {
                    _sequentialFieldKey = SequentialFields.FirstOrDefault(LooksLikeSequentialField)?.Key;
                    OnPropertyChanged(nameof(SequentialFieldKey));
                }

                UpdateValidation();
            }
        }
    }

    private static bool LooksLikeSequentialField(MiniPrint.Core.Templates.TemplateField field)
    {
        var text = (field.Key + " " + field.Label).ToLowerInvariant();
        return text.Contains("sequen") || text.Contains("numero") || text.Contains("número") ||
               text.Contains("codigo") || text.Contains("código") || text.Contains("cod.") ||
               text.Contains("patrimonio") || text.Contains("patrimônio") || text.Contains("etiqueta");
    }

    public IReadOnlyList<TemplateField> SequentialFields =>
        _template.Fields.Where(f => _template.IsFieldUsed(f.Key)).ToList();

    public string? SequentialFieldKey
    {
        get => _sequentialFieldKey;
        set
        {
            if (SetProperty(ref _sequentialFieldKey, value))
            {
                UpdateValidation();
            }
        }
    }

    public int SequentialStart
    {
        get => _sequentialStart;
        set
        {
            if (SetProperty(ref _sequentialStart, value))
            {
                OnPropertyChanged(nameof(SequentialPreview));
            }
        }
    }

    public int SequentialStep
    {
        get => _sequentialStep;
        set
        {
            if (SetProperty(ref _sequentialStep, Math.Max(1, value)))
            {
                OnPropertyChanged(nameof(SequentialPreview));
            }
        }
    }

    public int SequentialDigits
    {
        get => _sequentialDigits;
        set
        {
            if (SetProperty(ref _sequentialDigits, Math.Clamp(value, 1, 12)))
            {
                OnPropertyChanged(nameof(SequentialPreview));
            }
        }
    }

    public string SequentialPrefix
    {
        get => _sequentialPrefix;
        set
        {
            if (SetProperty(ref _sequentialPrefix, value ?? string.Empty))
            {
                OnPropertyChanged(nameof(SequentialPreview));
            }
        }
    }

    public string SequentialSuffix
    {
        get => _sequentialSuffix;
        set
        {
            if (SetProperty(ref _sequentialSuffix, value ?? string.Empty))
            {
                OnPropertyChanged(nameof(SequentialPreview));
            }
        }
    }

    public string SequentialPreview => LabelBatchPlanner.FormatNumber(
        SequentialStart,
        SequentialDigits,
        SequentialPrefix,
        SequentialSuffix);

    // ---------- pré-visualização ----------

    public BitmapSource? PreviewImage
    {
        get => _previewImage;
        private set => SetProperty(ref _previewImage, value);
    }

    public bool HasPreview
    {
        get => _hasPreview;
        private set
        {
            if (SetProperty(ref _hasPreview, value))
            {
                OnPropertyChanged(nameof(HasNoPreview));
            }
        }
    }

    public bool HasNoPreview => !HasPreview;

    public int PreviewScale
    {
        get => _previewScale;
        set
        {
            if (SetProperty(ref _previewScale, Math.Clamp(value, 1, 8)))
            {
                OnPropertyChanged(nameof(PreviewScaleText));
                OnPropertyChanged(nameof(PreviewPixelWidth));
                OnPropertyChanged(nameof(PreviewPixelHeight));
                OnPropertyChanged(nameof(PreviewContentMargin));
            }
        }
    }

    public string PreviewScaleText => $"{PreviewScale}×";

    /// <summary>Largura da etiqueta ampliada, em pixels de tela.</summary>
    public double PreviewPixelWidth => _format.WidthPoints * PreviewScale;

    public double PreviewPixelHeight => _format.HeightPoints * PreviewScale;

    /// <summary>Margens de segurança projetadas sobre a pré-visualização.</summary>
    public Thickness PreviewContentMargin => new(
        _format.MarginLeftPoints * PreviewScale,
        _format.MarginTopPoints * PreviewScale,
        _format.MarginRightPoints * PreviewScale,
        _format.MarginBottomPoints * PreviewScale);

    public string PreviewInfo
    {
        get => _previewInfo;
        private set => SetProperty(ref _previewInfo, value);
    }

    public BitmapSource? StripPreviewImage
    {
        get => _stripPreviewImage;
        private set
        {
            if (SetProperty(ref _stripPreviewImage, value))
            {
                OnPropertyChanged(nameof(HasStripPreview));
            }
        }
    }

    public bool HasStripPreview => StripPreviewImage is not null;

    public string StripInfo
    {
        get => _stripInfo;
        private set => SetProperty(ref _stripInfo, value);
    }

    public bool IsRendering
    {
        get => _isRendering;
        private set
        {
            if (SetProperty(ref _isRendering, value))
            {
                OnPropertyChanged(nameof(IsNotRendering));
            }
        }
    }

    public bool IsNotRendering => !IsRendering;

    // ---------- validação ----------

    public bool HasBlockingErrors
    {
        get => _hasBlockingErrors;
        private set
        {
            if (SetProperty(ref _hasBlockingErrors, value))
            {
                OnPropertyChanged(nameof(CanPrintNow));
                PrintCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public string BlockingText
    {
        get => _blockingText;
        private set => SetProperty(ref _blockingText, value);
    }

    public bool HasWarnings
    {
        get => _hasWarnings;
        private set => SetProperty(ref _hasWarnings, value);
    }

    public string WarningsText
    {
        get => _warningsText;
        private set => SetProperty(ref _warningsText, value);
    }

    public bool CanPrintNow => !HasBlockingErrors && TotalLabels > 0;

    public bool HasCompatibilityWarning => _template.Layout is { } layout &&
                                           (layout.Width != _format.WidthPoints ||
                                            layout.Height != _format.HeightPoints);

    public bool NeedsAdjustment => HasCompatibilityWarning;

    public string CompatibilityText => HasCompatibilityWarning
        ? $"O desenho tem {_template.Layout!.Width} × {_template.Layout.Height} pontos e o formato " +
          $"{_format.WidthPoints} × {_format.HeightPoints}. Ajuste antes de imprimir."
        : string.Empty;

    // ---------- qualidade ----------

    public int EnergyValue
    {
        get => _host.Services.Settings.Labels.Energy;
        set
        {
            var clamped = Math.Clamp(value, 0, 65535);
            if (_host.Services.Settings.Labels.Energy == clamped)
            {
                return;
            }

            _host.Services.Settings.Labels.Energy = (ushort)clamped;
            OnPropertyChanged();
            OnPropertyChanged(nameof(EnergyText));
            SaveSettings();
        }
    }

    public string EnergyText => $"0x{EnergyValue:X4} ({EnergyValue})";

    public int SpeedValue
    {
        get => _host.Services.Settings.Labels.Speed;
        set
        {
            var clamped = Math.Clamp(value, 1, 255);
            if (_host.Services.Settings.Labels.Speed == clamped)
            {
                return;
            }

            _host.Services.Settings.Labels.Speed = (byte)clamped;
            OnPropertyChanged();
            SaveSettings();
        }
    }

    public int Threshold
    {
        get => _host.Services.Settings.Labels.Threshold;
        set
        {
            var clamped = Math.Clamp(value, 1, 254);
            if (_host.Services.Settings.Labels.Threshold == clamped)
            {
                return;
            }

            _host.Services.Settings.Labels.Threshold = clamped;
            OnPropertyChanged();
            SaveSettings();
            SchedulePreview();
        }
    }

    public double Brightness
    {
        get => _host.Services.Settings.Labels.Brightness;
        set
        {
            var clamped = Math.Clamp(Math.Round(value, 2), 0.4, 1.6);
            if (Math.Abs(_host.Services.Settings.Labels.Brightness - clamped) < 1e-6)
            {
                return;
            }

            _host.Services.Settings.Labels.Brightness = clamped;
            OnPropertyChanged();
            SaveSettings();
            SchedulePreview();
        }
    }

    public double Contrast
    {
        get => _host.Services.Settings.Labels.Contrast;
        set
        {
            var clamped = Math.Clamp(Math.Round(value, 2), 0.4, 2.0);
            if (Math.Abs(_host.Services.Settings.Labels.Contrast - clamped) < 1e-6)
            {
                return;
            }

            _host.Services.Settings.Labels.Contrast = clamped;
            OnPropertyChanged();
            SaveSettings();
            SchedulePreview();
        }
    }

    public bool Invert
    {
        get => _host.Services.Settings.Labels.Invert;
        set
        {
            if (_host.Services.Settings.Labels.Invert == value)
            {
                return;
            }

            _host.Services.Settings.Labels.Invert = value;
            OnPropertyChanged();
            SaveSettings();
            SchedulePreview();
        }
    }

    /// <summary>Avanço final em milímetros. Zero usa a configuração global.</summary>
    public double FinalFeedMm
    {
        get => LabelUnits.DotsToMm(_host.Services.Settings.Labels.FinalFeedPoints);
        set
        {
            var clamped = Math.Clamp(Math.Round(value, 1), 0, 200);
            _host.Services.Settings.Labels.FinalFeedPoints = LabelUnits.MmToDots(clamped);
            OnPropertyChanged();
            OnPropertyChanged(nameof(FinalFeedHint));
            SaveSettings();
        }
    }

    public string FinalFeedHint => _host.Services.Settings.Labels.FinalFeedPoints == 0
        ? "Usando a configuração global (FeedLines + margem de segurança)."
        : $"{LabelUnits.MmToDots(_host.Services.Settings.Labels.FinalFeedPoints)} pontos de avanço depois da última etiqueta.";

    // ---------- impressão ----------

    public bool IsPrinting
    {
        get => _isPrinting;
        private set
        {
            if (SetProperty(ref _isPrinting, value))
            {
                OnPropertyChanged(nameof(PrintButtonText));
                OnPropertyChanged(nameof(IsNotPrinting));
                CancelCommand.RaiseCanExecuteChanged();
                PrintCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public bool IsNotPrinting => !IsPrinting;

    public string PrintButtonText => IsPrinting ? "Enviando..." : "Imprimir etiquetas";

    public double Progress
    {
        get => _progress;
        private set => SetProperty(ref _progress, value);
    }

    public string ProgressMessage
    {
        get => _progressMessage;
        private set => SetProperty(ref _progressMessage, value);
    }

    public string StatusMessage
    {
        get => _statusMessage;
        private set => SetProperty(ref _statusMessage, value);
    }

    // ---------- alimentação ----------

    public double FeedMm
    {
        get => _feedMm;
        set => SetProperty(ref _feedMm, Math.Clamp(value, 1, 200));
    }

    public bool IsFeeding
    {
        get => _isFeeding;
        private set
        {
            if (SetProperty(ref _isFeeding, value))
            {
                PrintCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public string FeedExplanation =>
        "A SC03h não tem sensor de gap nem marca preta: o alinhamento do rolo é manual. " +
        "Os botões abaixo enviam o comando de avanço 0xA1, confirmado no equipamento.";

    // ---------- comandos ----------

    public AsyncRelayCommand RefreshPreviewCommand { get; }

    public AsyncRelayCommand RefreshStripCommand { get; }

    public AsyncRelayCommand ExportLabelPngCommand { get; }

    public AsyncRelayCommand ExportStripPngCommand { get; }

    public RelayCommand ZoomInCommand { get; }

    public RelayCommand ZoomOutCommand { get; }

    public AsyncRelayCommand PrintCommand { get; }

    public RelayCommand CancelCommand { get; }

    public RelayCommand BackCommand { get; }

    public RelayCommand SwitchToConventionalCommand { get; }

    public RelayCommand AddRowCommand { get; }

    public RelayCommand DuplicateRowCommand { get; }

    public RelayCommand RemoveRowCommand { get; }

    public RelayCommand ClearRowsCommand { get; }

    public RelayCommand GenerateRowsCommand { get; }

    public RelayCommand FitTemplateCommand { get; }

    public AsyncRelayCommand FeedOneLabelCommand { get; }

    public AsyncRelayCommand FeedLeadCommand { get; }

    public AsyncRelayCommand FeedCustomCommand { get; }

    // ---------- linhas do lote ----------

    private void AddRow()
    {
        var row = new LabelBatchRowViewModel(_template, CollectInputs(Inputs));
        row.Changed += OnRowChanged;
        Rows.Add(row);
        SelectedRow = row;
        OnRowsChanged();
    }

    private void DuplicateRow()
    {
        var source = SelectedRow ?? Rows.LastOrDefault();
        if (source is null)
        {
            return;
        }

        var row = new LabelBatchRowViewModel(_template, source.CollectValues())
        {
            Copies = source.Copies,
            Name = source.Name,
        };
        row.Changed += OnRowChanged;
        Rows.Add(row);
        SelectedRow = row;
        OnRowsChanged();
    }

    private void RemoveRow()
    {
        var target = SelectedRow ?? Rows.LastOrDefault();
        if (target is null)
        {
            return;
        }

        target.Changed -= OnRowChanged;
        Rows.Remove(target);
        SelectedRow = Rows.LastOrDefault();
        OnRowsChanged();
    }

    private void ClearRows()
    {
        foreach (var row in Rows)
        {
            row.Changed -= OnRowChanged;
        }

        Rows.Clear();
        SelectedRow = null;
        OnRowsChanged();
    }

    /// <summary>
    /// Cria uma linha por etiqueta a partir da quantidade e da numeração
    /// sequencial. Cada linha pode ser editada depois.
    /// </summary>
    private void GenerateRows()
    {
        if (SequentialFields.Count == 0)
        {
            StatusMessage = "Esta etiqueta não tem campos para numerar.";
            return;
        }

        var fieldKey = string.IsNullOrWhiteSpace(SequentialFieldKey)
            ? SequentialFields[0].Key
            : SequentialFieldKey!;

        var current = CollectInputs(Inputs);
        var count = Math.Clamp(Quantity, 1, LabelBatchPlanner.MaxLabelsPerJob);

        ClearRows();
        for (var i = 0; i < count; i++)
        {
            var values = new Dictionary<string, string>(current, StringComparer.OrdinalIgnoreCase)
            {
                [fieldKey] = LabelBatchPlanner.FormatNumber(
                    SequentialStart + (i * SequentialStep),
                    SequentialDigits,
                    SequentialPrefix,
                    SequentialSuffix),
            };

            var row = new LabelBatchRowViewModel(_template, values);
            row.Changed += OnRowChanged;
            Rows.Add(row);
        }

        BatchMode = LabelBatchMode.Lista;
        SelectedRow = Rows.FirstOrDefault();
        OnRowsChanged();
        StatusMessage = $"{count} linha(s) geradas com numeração sequencial.";
    }

    private void OnRowChanged(object? sender, EventArgs e)
    {
        UpdateValidation();
        if (ReferenceEquals(sender, SelectedRow))
        {
            SchedulePreview();
        }
    }

    private void OnRowsChanged()
    {
        OnPropertyChanged(nameof(RowCount));
        RaiseRowCommands();
        UpdateValidation();
        SchedulePreview();
        _ = RefreshStripAsync();
    }

    private void RaiseRowCommands()
    {
        DuplicateRowCommand.RaiseCanExecuteChanged();
        RemoveRowCommand.RaiseCanExecuteChanged();
        ClearRowsCommand.RaiseCanExecuteChanged();
    }

    // ---------- validação ----------

    private void UpdateValidation()
    {
        var errors = new List<string>();
        var warnings = new List<string>();

        if (HasCompatibilityWarning)
        {
            errors.Add(CompatibilityText);
        }

        var check = LabelValidator.Check(_template, BuildGeometry());
        errors.AddRange(check.Errors);
        warnings.AddRange(check.Warnings);

        var expansion = BuildExpansion();
        errors.AddRange(expansion.Errors);
        TotalLabels = expansion.Labels.Count;

        HasBlockingErrors = errors.Count > 0;
        BlockingText = errors.Count > 0
            ? string.Join(Environment.NewLine, errors.Distinct().Select(e => "• " + e))
            : string.Empty;

        HasWarnings = warnings.Count > 0;
        WarningsText = warnings.Count > 0
            ? string.Join(Environment.NewLine, warnings.Distinct().Select(w => "• " + w))
            : string.Empty;

        OnPropertyChanged(nameof(CompatibilityText));
        OnPropertyChanged(nameof(NeedsAdjustment));
        OnPropertyChanged(nameof(CanPrintNow));
        PrintCommand.RaiseCanExecuteChanged();
    }

    private LabelBatchExpansion BuildExpansion()
    {
        var entries = BuildEntries();
        var options = new LabelPrintOptions
        {
            CopiesPerEntry = Copies,
            Sequential = SequentialEnabled,
            SequentialFieldKey = SequentialFieldKey,
            SequentialStart = SequentialStart,
            SequentialStep = SequentialStep,
            SequentialDigits = SequentialDigits,
            SequentialPrefix = SequentialPrefix,
            SequentialSuffix = SequentialSuffix,
        };

        return LabelBatchPlanner.Expand(_template, entries, options);
    }

    private IReadOnlyList<LabelBatchEntry> BuildEntries()
    {
        if (BatchMode == LabelBatchMode.Lista)
        {
            return Rows.Select(r => r.ToEntry()).ToList();
        }

        return new[]
        {
            new LabelBatchEntry
            {
                Name = _template.Name,
                Copies = Math.Max(1, Quantity),
                Values = CollectInputs(Inputs),
            },
        };
    }

    private LabelGeometry BuildGeometry() => _format.ToGeometry(_host.HeadWidth);

    private LabelRenderOptions BuildRenderOptions()
    {
        var settings = _host.Services.Settings.Labels;
        return new LabelRenderOptions
        {
            Threshold = settings.Threshold,
            Brightness = settings.Brightness,
            Contrast = settings.Contrast,
            Invert = settings.Invert,
        };
    }

    // ---------- pré-visualização ----------

    private void SchedulePreview()
    {
        _previewTimer.Stop();
        _previewTimer.Start();
    }

    private Dictionary<string, string> CurrentValues()
    {
        if (BatchMode == LabelBatchMode.Lista && Rows.Count > 0)
        {
            var row = SelectedRow ?? Rows[0];
            return row.CollectValues();
        }

        return CollectInputs(Inputs);
    }

    private async Task RefreshPreviewAsync()
    {
        var generation = ++_renderGeneration;
        IsRendering = true;

        try
        {
            var values = CurrentValues();
            var geometry = BuildGeometry();
            var options = BuildRenderOptions();
            var template = _template;

            var bitmap = await Task.Run(() => LabelRenderer.Render(template, values, geometry, options));
            if (generation != _renderGeneration)
            {
                return;
            }

            _previewBitmap = bitmap;
            PreviewImage = PreviewRenderer.ToBitmapSource(bitmap);
            HasPreview = true;
            PreviewInfo = $"{LabelUnits.DotsToMm(bitmap.Width):0.#} × {LabelUnits.DotsToMm(bitmap.Height):0.#} mm " +
                          $"({bitmap.Width} × {bitmap.Height} pontos, 1 bit por ponto)";
            ExportLabelPngCommand.RaiseCanExecuteChanged();
        }
        catch (Exception ex)
        {
            if (generation == _renderGeneration)
            {
                _previewBitmap = null;
                PreviewImage = null;
                HasPreview = false;
                PreviewInfo = $"Não foi possível gerar a pré-visualização: {ex.Message}";
            }
        }
        finally
        {
            if (generation == _renderGeneration)
            {
                IsRendering = false;
            }
        }
    }

    /// <summary>Monta a tira inteira (todas as etiquetas) para conferência.</summary>
    private async Task RefreshStripAsync()
    {
        try
        {
            var expansion = BuildExpansion();
            if (!expansion.IsValid)
            {
                StripInfo = expansion.Errors.Count > 0
                    ? "Corrija os erros para gerar a prévia da tira."
                    : "Sem etiquetas para visualizar.";
                StripPreviewImage = null;
                return;
            }

            var geometry = BuildGeometry();
            var options = BuildRenderOptions();
            var template = _template;
            var values = expansion.Labels.ToList();

            var (plan, _) = await Task.Run(() =>
            {
                var bitmaps = values
                    .Select(v => LabelRenderer.Render(template, v, geometry, options))
                    .ToList();
                return (LabelSheetComposer.Compose(geometry, bitmaps), bitmaps);
            });

            _stripBitmap = plan.Sheet;
            StripPreviewImage = PreviewRenderer.ToBitmapSource(plan.Sheet);
            StripInfo = $"{plan.LabelCount} etiqueta(s) · tira de {plan.HeightPoints} linhas " +
                        $"({LabelUnits.DotsToMm(plan.HeightPoints):0.#} mm) · {_host.HeadWidth} pontos de largura";
            ExportStripPngCommand.RaiseCanExecuteChanged();
        }
        catch (Exception ex)
        {
            StripPreviewImage = null;
            StripInfo = $"Não foi possível montar a tira: {ex.Message}";
        }
    }

    private async Task ExportPngAsync(bool strip)
    {
        var bitmap = strip ? _stripBitmap : _previewBitmap;
        if (bitmap is null)
        {
            return;
        }

        var dialog = new SaveFileDialog
        {
            Title = strip ? "Salvar prévia da tira" : "Salvar prévia da etiqueta",
            Filter = "Imagem PNG (*.png)|*.png",
            FileName = strip ? "miniprint-tira-etiquetas.png" : "miniprint-etiqueta.png",
        };

        if (dialog.ShowDialog() != true)
        {
            return;
        }

        try
        {
            var path = dialog.FileName;
            await Task.Run(() => PreviewRenderer.SavePng(bitmap, path));
            StatusMessage = $"Pré-visualização salva em {path}";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Falha ao salvar: {ex.Message}";
        }
    }

    // ---------- impressão ----------

    private async Task PrintAsync()
    {
        if (!_host.Services.Printer.IsConnected)
        {
            StatusMessage = "Conecte a impressora antes de imprimir.";
            MiniPrint.Desktop.Windows.MessageDialog.Show(
                "Conecte a impressora na aba Impressora antes de imprimir as etiquetas.",
                "MiniPrint Desktop",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        UpdateValidation();
        if (HasBlockingErrors || TotalLabels == 0)
        {
            StatusMessage = "Corrija os pontos indicados antes de imprimir.";
            return;
        }

        if (!_host.Services.Printer.IsConnected)
        {
            return;
        }

        IsPrinting = true;
        Progress = 0;
        ProgressMessage = "Preparando etiquetas...";
        _printCts = new CancellationTokenSource();

        try
        {
            var expansion = BuildExpansion();
            var geometry = BuildGeometry();
            var options = BuildRenderOptions();
            var template = _template;
            var values = expansion.Labels.ToList();

            var plan = await Task.Run(() =>
            {
                var bitmaps = values
                    .Select(v => LabelRenderer.Render(template, v, geometry, options))
                    .ToList();
                return LabelSheetComposer.Compose(geometry, bitmaps);
            });

            if (_printCts.IsCancellationRequested)
            {
                return;
            }

            _stripBitmap = plan.Sheet;
            StripPreviewImage = PreviewRenderer.ToBitmapSource(plan.Sheet);
            StripInfo = $"{plan.LabelCount} etiqueta(s) · {plan.HeightPoints} linhas";

            var jobSettings = _host.Services.Settings.Printer.Clone();
            var finalFeed = _host.Services.Settings.Labels.FinalFeedPoints;
            if (finalFeed > 0)
            {
                jobSettings.FeedLines = finalFeed;
                jobSettings.SafetyFeedPoints = 0;
            }

            var document = new PrintDocument
            {
                Bitmap = plan.Sheet,
                Kind = PrintJobKind.Etiqueta,
                Title = BuildHistoryTitle(plan.LabelCount),
            };

            ProgressMessage = $"Enviando {plan.LabelCount} etiqueta(s)...";
            var progress = new Progress<PrintProgress>(p =>
            {
                Progress = p.Fraction;
                ProgressMessage = plan.DescribeProgress(p.LinesSent);
            });

            var result = await _host.Services.Printer.PrintAsync(
                document,
                jobSettings,
                progress,
                _printCts.Token,
                _host.Services.Settings.Labels.Energy,
                _host.Services.Settings.Labels.Speed);

            RecordHistory(document, plan.LabelCount, result);

            if (result.Success)
            {
                Progress = 1;
                ProgressMessage = result.WasSimulated
                    ? "Simulação concluída: nenhum papel foi impresso."
                    : "Lote de etiquetas impresso.";
                StatusMessage = result.WasSimulated
                    ? $"Simulação validada: {plan.LabelCount} etiqueta(s), {result.LinesPrinted} linhas, " +
                      $"{result.BytesSent} bytes. Nenhum papel foi impresso."
                    : $"{plan.LabelCount} etiqueta(s) impressa(s) em {result.Duration.TotalSeconds:0.0} s " +
                      $"({result.LinesPrinted} linhas).";
            }
            else
            {
                ProgressMessage = result.Status == PrintJobStatus.Cancelado
                    ? "Cancelado"
                    : "Falha na impressão";
                StatusMessage = result.Status == PrintJobStatus.Cancelado
                    ? "Impressão cancelada. A etiqueta parcial continua no papel."
                    : $"Falha: {result.ErrorMessage}";
            }
        }
        catch (OperationCanceledException)
        {
            ProgressMessage = "Cancelado";
            StatusMessage = "Impressão cancelada. A etiqueta parcial continua no papel.";
        }
        catch (Exception ex)
        {
            ProgressMessage = "Falha na impressão";
            StatusMessage = $"Erro ao imprimir: {ex.Message}";
            _host.Services.Log.Error("Etiquetas", ex.ToString());
        }
        finally
        {
            IsPrinting = false;
            _printCts?.Dispose();
            _printCts = null;
        }
    }

    private string BuildHistoryTitle(int count)
    {
        var name = _template.Name;
        if (_host.Services.Settings.Labels.StoreDataInHistory)
        {
            var values = BatchMode == LabelBatchMode.Iguais
                ? LabelBatchPlanner.DescribeValues(_template, CollectInputs(Inputs))
                : Rows.Count > 0
                    ? LabelBatchPlanner.DescribeValues(_template, Rows[0].CollectValues())
                    : string.Empty;

            if (!string.IsNullOrWhiteSpace(values))
            {
                name = $"{name} — {values}";
            }
        }

        return count > 1 ? $"{name} ({count} etiquetas)" : name;
    }

    private void RecordHistory(PrintDocument document, int count, PrintJobResult result)
    {
        _host.Services.JobRecorded?.Invoke(new PrintHistoryEntry
        {
            Title = document.Title,
            Kind = PrintJobKind.Etiqueta,
            Status = result.Status,
            ErrorMessage = result.ErrorMessage,
            WasSimulated = result.WasSimulated,
            DeviceName = _host.Services.Printer.DeviceName,
            LinesPrinted = result.LinesPrinted,
            BytesSent = result.BytesSent,
            DurationSeconds = result.Duration.TotalSeconds,
        });
    }

    private void CancelPrint()
    {
        _printCts?.Cancel();
        ProgressMessage = "Cancelando...";
    }

    // ---------- alimentação e ajustes ----------

    private int FeedOneLabelPoints() =>
        _format.HeightPoints + _format.GapVerticalPoints;

    private async Task FeedAsync(int points, string description)
    {
        if (!_host.Services.Printer.IsConnected)
        {
            StatusMessage = "Conecte a impressora antes de avançar o papel.";
            return;
        }

        if (points <= 0)
        {
            StatusMessage = "Este formato não tem distância inicial configurada.";
            return;
        }

        IsFeeding = true;
        try
        {
            var ok = await _host.Services.Printer.FeedPaperAsync(
                points,
                _host.Services.Settings.Printer);

            StatusMessage = ok
                ? $"{description}: {points} pontos (~{LabelUnits.DotsToMm(points):0.#} mm)."
                : "Não foi possível avançar o papel.";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Falha ao avançar o papel: {ex.Message}";
        }
        finally
        {
            IsFeeding = false;
        }
    }

    private void FitTemplateToFormat()
    {
        var layout = _template.Layout;
        if (layout is null)
        {
            return;
        }

        layout.AutoHeight = false;
        layout.Width = _format.WidthPoints;
        layout.Height = _format.HeightPoints;
        layout.MarginLeft = _format.MarginLeftPoints;
        layout.MarginRight = _format.MarginRightPoints;
        layout.MarginTop = _format.MarginTopPoints;
        layout.MarginBottom = _format.MarginBottomPoints;
        _template.PaperWidth = _format.WidthPoints;
        _template.LabelFormatId = _format.Id;

        _host.UpdateTemplate(_template);
        UpdateValidation();
        SchedulePreview();
        StatusMessage = "Área do desenho ajustada ao formato de papel.";
    }

    // ---------- utilidades ----------

    private static Dictionary<string, string> CollectInputs(IEnumerable<TemplateFieldInput> inputs)
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var input in inputs)
        {
            values[input.Key] = input.Value;
        }

        return values;
    }

    private void LoadQualityFromSettings()
    {
        // Normaliza valores antigos/fora da faixa sem alterar o comportamento.
        var settings = _host.Services.Settings.Labels;
        settings.Normalize();
    }

    /// <summary>
    /// Ampliação inicial que mostra a etiqueta inteira no painel de prévia,
    /// usando múltiplos inteiros para manter os pontos nítidos.
    /// </summary>
    private int InitialPreviewScale()
    {
        var byWidth = 330 / Math.Max(1, _format.WidthPoints);
        var byHeight = 430 / Math.Max(1, _format.HeightPoints);
        return Math.Clamp(Math.Min(byWidth, byHeight), 1, 3);
    }

    private void SaveSettings()
    {
        _host.Services.Settings.Labels.Normalize();
        _host.Services.SaveSettings();
    }

    private void HandleError(Exception ex)
    {
        StatusMessage = ex.Message;
        _host.Services.Log.Error("Etiquetas", ex.ToString());
    }

    /// <summary>Resumo usado pelo teste de fumaça da interface.</summary>
    public string DescribeState() =>
        $"{TemplateName}: {TotalLabels} etiqueta(s), modo {BatchMode}, " +
        $"campos {Inputs.Count}, avisos {HasWarnings}";
}
