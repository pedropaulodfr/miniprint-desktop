using System.Windows;
using MiniPrint.Core.Labels;
using MiniPrint.Core.Models;
using MiniPrint.Core.Templates;
using MiniPrint.Imaging;

namespace MiniPrint.Desktop.ViewModels;

/// <summary>
/// Modo etiqueta do editor visual. Reaproveita todo o editor de modelos
/// (posicionamento, camadas, grupos, undo, campos) e acrescenta o que é
/// específico de etiquetas: área física fixa, limites visíveis, códigos de
/// barras/QR e checagem de legibilidade.
/// </summary>
public sealed partial class VisualEditorViewModel
{
    private LabelPaperFormat? _labelFormat;
    private bool _isLabelMode;
    private bool _refreshingLabelBounds;
    private int _labelOutOfBoundsCount;
    private string _labelValidationText = string.Empty;
    private bool _hasLabelErrors;

    /// <summary>Ferramentas de código (só existem neste editor).</summary>
    public RelayCommand AddBarcodeCommand { get; private set; } = null!;

    public RelayCommand AddQrCodeCommand { get; private set; } = null!;

    public RelayCommand FitLayoutToFormatCommand { get; private set; } = null!;

    public IReadOnlyList<BarcodeSymbology> BarcodeSymbologies { get; } = new[]
    {
        BarcodeSymbology.Code128,
        BarcodeSymbology.Code39,
        BarcodeSymbology.Ean13,
        BarcodeSymbology.Ean8,
    };

    public IReadOnlyList<QrErrorLevel> QrErrorLevels { get; } = new[]
    {
        QrErrorLevel.Baixo,
        QrErrorLevel.Medio,
        QrErrorLevel.Quartil,
        QrErrorLevel.Alto,
    };

    public bool IsLabelMode => _isLabelMode;

    public LabelPaperFormat? LabelFormat => _labelFormat;

    /// <summary>Resumo curto mostrado na barra do editor.</summary>
    public string LabelFormatText => _labelFormat is null
        ? "Formato não definido"
        : $"{_labelFormat.Name} · {LabelUnits.DotsToMm(Layout.Width):0.#} × " +
          $"{LabelUnits.DotsToMm(Layout.Height):0.#} mm · {Layout.Width} × {Layout.Height} pontos";

    public string EditorKindText => _isLabelMode ? "ETIQUETA" : "MODELO";

    public int LabelOutOfBoundsCount
    {
        get => _labelOutOfBoundsCount;
        private set
        {
            if (SetProperty(ref _labelOutOfBoundsCount, value))
            {
                OnPropertyChanged(nameof(HasLabelOutOfBounds));
            }
        }
    }

    public bool HasLabelOutOfBounds => LabelOutOfBoundsCount > 0;

    public string LabelOutOfBoundsText => LabelOutOfBoundsCount switch
    {
        0 => "Todos os elementos estão dentro da etiqueta.",
        1 => "1 elemento passa da área da etiqueta e não será impresso.",
        _ => $"{LabelOutOfBoundsCount} elementos passam da área da etiqueta e não serão impressos.",
    };

    public bool HasLabelErrors
    {
        get => _hasLabelErrors;
        private set => SetProperty(ref _hasLabelErrors, value);
    }

    public string LabelValidationText
    {
        get => _labelValidationText;
        private set => SetProperty(ref _labelValidationText, value);
    }

    /// <summary>Chamado uma vez, no construtor, depois dos comandos modernos.</summary>
    private void InitializeLabelMode()
    {
        _isLabelMode = _host.IsLabelHost;
        _labelFormat = (_host as ILabelHost)?.ActiveFormat;

        AddBarcodeCommand = new RelayCommand(_ => AddElement(CreateBarcodeElement()));
        AddQrCodeCommand = new RelayCommand(_ => AddElement(CreateQrCodeElement()));
        FitLayoutToFormatCommand = new RelayCommand(_ => FitLayoutToFormat(), _ => _labelFormat is not null);

        if (_isLabelMode)
        {
            // Etiquetas são pequenas: começa ampliada o suficiente para ver o
            // desenho inteiro sem precisar ajustar o zoom manualmente.
            var fit = Math.Min(620.0 / Math.Max(1, Layout.Width), 460.0 / Math.Max(1, Layout.Height));
            Zoom = Math.Clamp(fit, 0.5, 3.0);
        }
    }

    /// <summary>Geometria usada pela validação e pela impressão.</summary>
    public LabelGeometry BuildLabelGeometry()
    {
        var head = _host.Services.PaperWidth;
        var format = _labelFormat;

        if (format is null)
        {
            return new LabelGeometry
            {
                HeadWidthPoints = head,
                WidthPoints = Layout.Width,
                HeightPoints = Layout.Height,
                MarginLeftPoints = Layout.MarginLeft,
                MarginRightPoints = Layout.MarginRight,
                MarginTopPoints = Layout.MarginTop,
                MarginBottomPoints = Layout.MarginBottom,
            };
        }

        // O desenho é a fonte da verdade sobre o tamanho da etiqueta; o formato
        // fornece espaçamentos e posição no rolo.
        return format.ToGeometry(head) with
        {
            WidthPoints = Layout.Width,
            HeightPoints = Layout.Height,
            MarginLeftPoints = Layout.MarginLeft,
            MarginRightPoints = Layout.MarginRight,
            MarginTopPoints = Layout.MarginTop,
            MarginBottomPoints = Layout.MarginBottom,
        };
    }

    /// <summary>Marca cada elemento que passa da área física da etiqueta.</summary>
    public void RefreshLabelBounds()
    {
        if (!_isLabelMode || _refreshingLabelBounds)
        {
            return;
        }

        _refreshingLabelBounds = true;
        try
        {
            var count = 0;
            foreach (var element in Elements)
            {
                var outside = element.X < 0
                              || element.Y < 0
                              || element.Right > Layout.Width
                              || element.Bottom > Layout.Height;

                if (element.IsOutOfBounds != outside)
                {
                    element.IsOutOfBounds = outside;
                }

                if (outside)
                {
                    count++;
                }
            }

            LabelOutOfBoundsCount = count;
        }
        finally
        {
            _refreshingLabelBounds = false;
        }
    }

    /// <summary>Checagem da etiqueta (limites, legibilidade e códigos).</summary>
    private void UpdateLabelValidation()
    {
        if (!_isLabelMode)
        {
            return;
        }

        RefreshLabelBounds();

        var template = BuildWorkingCopy();
        var result = LabelValidator.Check(template, BuildLabelGeometry(), warnUnresolvedFields: true);

        var errors = result.Errors.ToList();
        errors.AddRange(ValidateCodeContents(template));

        HasLabelErrors = errors.Count > 0;
        LabelValidationText = errors.Count > 0
            ? string.Join(Environment.NewLine, errors.Select(e => "• " + e))
            : result.Warnings.Count > 0
                ? string.Join(Environment.NewLine, result.Warnings.Take(5).Select(w => "• " + w))
                : "Etiqueta pronta para imprimir.";
    }

    /// <summary>Valida o conteúdo real dos códigos (sem campos pendentes).</summary>
    private IEnumerable<string> ValidateCodeContents(DocumentTemplate template)
    {
        var values = BuildDemoValues();
        foreach (var element in (template.Layout?.Elements ?? new List<LayoutElement>())
                     .Where(e => e.Visible && e.IsCode))
        {
            if (element.BarcodeContent.Contains("{{", StringComparison.Ordinal))
            {
                continue;
            }

            var content = TemplateComposer.Resolve(element.BarcodeContent, values, template.Fields, out _);
            var height = element.Height;
            if (element.IsBarcode && element.ShowBarcodeText)
            {
                height = Math.Max(8, height - Math.Clamp(height / 4, 12, 18) - 2);
            }

            var error = BarcodeRenderer.Validate(
                content,
                element.IsQrCode ? BarcodeSymbology.QrCode : element.BarcodeSymbology,
                element.Width,
                height,
                element.QrErrorLevel);

            if (error is not null)
            {
                yield return $"{element.Name}: {error}";
            }
        }
    }

    /// <summary>Ajusta a área do documento ao formato ativo (sem mover elementos).</summary>
    private void FitLayoutToFormat()
    {
        if (_labelFormat is null)
        {
            return;
        }

        PushUndo();
        Layout.Width = _labelFormat.WidthPoints;
        Layout.Height = _labelFormat.HeightPoints;
        PaperWidth = _labelFormat.WidthPoints;
        AutoHeight = false;
        DocumentHeight = _labelFormat.HeightPoints;
        MarginLeft = _labelFormat.MarginLeftPoints;
        MarginRight = _labelFormat.MarginRightPoints;
        MarginTop = _labelFormat.MarginTopPoints;
        MarginBottom = _labelFormat.MarginBottomPoints;
        MarkDirty();
        OnPropertyChanged(nameof(LabelFormatText));
        SchedulePreview(immediate: true);
        StatusMessage = $"Área ajustada para {LabelFormatText}.";
    }

    private LayoutElement CreateBarcodeElement()
    {
        var width = Math.Clamp(Layout.ContentWidth, 80, Math.Min(360, Layout.Width));
        var height = Math.Clamp(Layout.Height / 5, 40, 72);
        var y = PlaceNearBottom(height);

        return new LayoutElement
        {
            Kind = LayoutElementKind.CodigoBarras,
            Name = "Código de barras",
            X = Layout.MarginLeft,
            Y = y,
            Width = width,
            Height = height,
            BarcodeSymbology = BarcodeSymbology.Code128,
            BarcodeContent = "1234567890",
            ShowBarcodeText = true,
            BarcodeMargin = 4,
        };
    }

    private LayoutElement CreateQrCodeElement()
    {
        var side = Math.Clamp(Math.Min(Layout.ContentWidth, Math.Max(42, Layout.Height - Layout.MarginTop - Layout.MarginBottom)), 42, 96);
        var y = PlaceNearBottom(side);

        return new LayoutElement
        {
            Kind = LayoutElementKind.QrCode,
            Name = "QR Code",
            X = Math.Max(Layout.MarginLeft, Layout.Width - Layout.MarginRight - side),
            Y = y,
            Width = side,
            Height = side,
            BarcodeContent = "https://miniprint.local",
            BarcodeMargin = 2,
            QrErrorLevel = QrErrorLevel.Medio,
        };
    }

    /// <summary>Coloca o código no pé da etiqueta, sem sair da área.</summary>
    private int PlaceNearBottom(int height)
    {
        var preferred = Layout.Height - Layout.MarginBottom - height;
        var free = NextFreeY();
        var y = Layout.AutoHeight ? free : Math.Max(Layout.MarginTop, preferred);
        return Math.Clamp(y, 0, Math.Max(0, Layout.Height - height));
    }

    /// <summary>
    /// Renderiza o documento para a prévia ou para a impressão. Em etiquetas,
    /// sai pelo mesmo renderizador usado na tira (tamanho físico exato).
    /// </summary>
    private MonochromeBitmap RenderForOutput(
        DocumentTemplate template,
        IReadOnlyDictionary<string, string> values)
    {
        if (_isLabelMode && _host is ILabelHost labelHost && _labelFormat is not null)
        {
            var labelSettings = _host.Services.Settings.Labels;
            return labelHost.RenderLabel(template, values, new LabelRenderOptions
            {
                Threshold = labelSettings.Threshold,
                Brightness = labelSettings.Brightness,
                Contrast = labelSettings.Contrast,
                Invert = labelSettings.Invert,
            });
        }

        return VisualTemplateRenderer.Render(template, values);
    }

    /// <summary>
    /// Confirmação antes de salvar mesmo com elementos fora da área. Em
    /// etiquetas a impressão é bloqueada, então o usuário precisa saber.
    /// </summary>
    private bool ConfirmLabelSave()
    {
        if (!_isLabelMode)
        {
            return true;
        }

        RefreshLabelBounds();
        if (LabelOutOfBoundsCount == 0 && !HasLabelErrors)
        {
            return true;
        }

        var message =
            "A etiqueta ainda tem problemas:" + Environment.NewLine + Environment.NewLine +
            LabelValidationText + Environment.NewLine + Environment.NewLine +
            "Salvar assim mesmo? A impressão continuará bloqueada até corrigir.";

        if (Confirm is not null)
        {
            return Confirm("MiniPrint Desktop", message);
        }

        return MiniPrint.Desktop.Windows.MessageDialog.Show(
            message,
            "MiniPrint Desktop",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning) == MessageBoxResult.Yes;
    }

    /// <summary>Texto da pré-visualização no modo etiqueta.</summary>
    private string DescribePreviewSize(int width, int height) =>
        _isLabelMode
            ? $"{LabelUnits.DotsToMm(width):0.#} × {LabelUnits.DotsToMm(height):0.#} mm " +
              $"({width} × {height} pontos)"
            : $"{width} × {height} pontos ({height * 0.125:0.0} mm de papel aprox.)";
}
