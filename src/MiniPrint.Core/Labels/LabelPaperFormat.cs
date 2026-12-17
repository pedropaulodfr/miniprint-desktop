using System.Text.Json.Serialization;
using MiniPrint.Core.Templates;

namespace MiniPrint.Core.Labels;

/// <summary>Tipo físico do rolo adesivo.</summary>
public enum LabelPaperKind
{
    /// <summary>Rolo contínuo, sem etiquetas separadas: o espaçamento é lógico.</summary>
    Continua,

    /// <summary>Rolo com etiquetas individuais separadas por espaços ou marcas.</summary>
    PreCortada,
}

/// <summary>Orientação da etiqueta no rolo.</summary>
public enum LabelOrientation
{
    Retrato,
    Paisagem,
}

/// <summary>Resultado da validação de um formato de papel adesivo.</summary>
public sealed record LabelFormatValidation(IReadOnlyList<string> Errors, IReadOnlyList<string> Warnings)
{
    public bool IsValid => Errors.Count == 0;

    public string Summary => IsValid
        ? (Warnings.Count == 0 ? "Formato válido." : string.Join(" ", Warnings))
        : string.Join(" ", Errors);
}

/// <summary>
/// Formato de papel adesivo: dimensões físicas da etiqueta e o espaçamento do
/// rolo. Todos os valores são configurados em milímetros e convertidos para
/// pontos de impressão (8 pontos por milímetro).
///
/// O formato não descreve o conteúdo: ele descreve o papel. O desenho da
/// etiqueta é um <see cref="DocumentTemplate"/> com layout fixo.
/// </summary>
public sealed class LabelPaperFormat : TemplateObservable
{
    private Guid _id = Guid.NewGuid();
    private string _name = "Nova etiqueta";
    private LabelPaperKind _kind = LabelPaperKind.Continua;
    private LabelOrientation _orientation = LabelOrientation.Retrato;
    private double _widthMm = 40;
    private double _heightMm = 30;
    private double _marginTopMm = 1;
    private double _marginBottomMm = 1;
    private double _marginLeftMm = 1;
    private double _marginRightMm = 1;
    private double _gapHorizontalMm = 2;
    private double _gapVerticalMm = 2;
    private double _leadOffsetMm;
    private double _offsetXMm;
    private int _columns = 1;

    public Guid Id
    {
        get => _id;
        set => SetProperty(ref _id, value);
    }

    public string Name
    {
        get => _name;
        set
        {
            if (SetProperty(ref _name, value))
            {
                OnPropertyChanged(nameof(Summary));
            }
        }
    }

    public LabelPaperKind Kind
    {
        get => _kind;
        set
        {
            if (SetProperty(ref _kind, value))
            {
                OnPropertyChanged(nameof(KindText));
                OnPropertyChanged(nameof(HasGaps));
                OnPropertyChanged(nameof(Summary));
            }
        }
    }

    public LabelOrientation Orientation
    {
        get => _orientation;
        set
        {
            if (SetProperty(ref _orientation, value))
            {
                NotifyGeometry();
            }
        }
    }

    /// <summary>Largura nominal da etiqueta, em milímetros (antes da orientação).</summary>
    public double WidthMm
    {
        get => _widthMm;
        set
        {
            if (SetProperty(ref _widthMm, LabelUnits.SnapMm(value)))
            {
                NotifyGeometry();
            }
        }
    }

    /// <summary>Altura nominal da etiqueta, em milímetros (antes da orientação).</summary>
    public double HeightMm
    {
        get => _heightMm;
        set
        {
            if (SetProperty(ref _heightMm, LabelUnits.SnapMm(value)))
            {
                NotifyGeometry();
            }
        }
    }

    public double MarginTopMm
    {
        get => _marginTopMm;
        set
        {
            if (SetProperty(ref _marginTopMm, LabelUnits.SnapMm(value)))
            {
                NotifyGeometry();
            }
        }
    }

    public double MarginBottomMm
    {
        get => _marginBottomMm;
        set
        {
            if (SetProperty(ref _marginBottomMm, LabelUnits.SnapMm(value)))
            {
                NotifyGeometry();
            }
        }
    }

    public double MarginLeftMm
    {
        get => _marginLeftMm;
        set
        {
            if (SetProperty(ref _marginLeftMm, LabelUnits.SnapMm(value)))
            {
                NotifyGeometry();
            }
        }
    }

    public double MarginRightMm
    {
        get => _marginRightMm;
        set
        {
            if (SetProperty(ref _marginRightMm, LabelUnits.SnapMm(value)))
            {
                NotifyGeometry();
            }
        }
    }

    /// <summary>Espaço entre etiquetas vizinhas na mesma linha (pré-cortado).</summary>
    public double GapHorizontalMm
    {
        get => _gapHorizontalMm;
        set
        {
            if (SetProperty(ref _gapHorizontalMm, Math.Max(0, LabelUnits.SnapMm(value))))
            {
                NotifyGeometry();
            }
        }
    }

    /// <summary>Espaço entre linhas de etiquetas (ou separação no papel contínuo).</summary>
    public double GapVerticalMm
    {
        get => _gapVerticalMm;
        set
        {
            if (SetProperty(ref _gapVerticalMm, Math.Max(0, LabelUnits.SnapMm(value))))
            {
                NotifyGeometry();
            }
        }
    }

    /// <summary>Distância do início do papel até a primeira etiqueta.</summary>
    public double LeadOffsetMm
    {
        get => _leadOffsetMm;
        set
        {
            if (SetProperty(ref _leadOffsetMm, Math.Max(0, LabelUnits.SnapMm(value))))
            {
                NotifyGeometry();
            }
        }
    }

    /// <summary>
    /// Deslocamento horizontal da etiqueta em relação ao início do cabeçote.
    /// Usado quando o rolo não está alinhado à esquerda.
    /// </summary>
    public double OffsetXMm
    {
        get => _offsetXMm;
        set
        {
            if (SetProperty(ref _offsetXMm, Math.Max(0, LabelUnits.SnapMm(value))))
            {
                NotifyGeometry();
            }
        }
    }

    /// <summary>Etiquetas lado a lado em cada linha do rolo (1 a 4).</summary>
    public int Columns
    {
        get => _columns;
        set
        {
            if (SetProperty(ref _columns, Math.Clamp(value, 1, 4)))
            {
                NotifyGeometry();
            }
        }
    }

    // ---------- derivados (pontos) ----------

    [JsonIgnore]
    public string KindText => Kind == LabelPaperKind.Continua ? "Contínuo" : "Pré-cortado";

    [JsonIgnore]
    public bool HasGaps => Kind == LabelPaperKind.PreCortada;

    [JsonIgnore]
    public double EffectiveWidthMm => Orientation == LabelOrientation.Retrato ? WidthMm : HeightMm;

    [JsonIgnore]
    public double EffectiveHeightMm => Orientation == LabelOrientation.Retrato ? HeightMm : WidthMm;

    [JsonIgnore]
    public int WidthPoints => LabelUnits.MmToDots(EffectiveWidthMm);

    [JsonIgnore]
    public int HeightPoints => LabelUnits.MmToDots(EffectiveHeightMm);

    [JsonIgnore]
    public int MarginTopPoints => LabelUnits.MmToDots(MarginTopMm);

    [JsonIgnore]
    public int MarginBottomPoints => LabelUnits.MmToDots(MarginBottomMm);

    [JsonIgnore]
    public int MarginLeftPoints => LabelUnits.MmToDots(MarginLeftMm);

    [JsonIgnore]
    public int MarginRightPoints => LabelUnits.MmToDots(MarginRightMm);

    [JsonIgnore]
    public int GapHorizontalPoints => LabelUnits.MmToDots(GapHorizontalMm);

    [JsonIgnore]
    public int GapVerticalPoints => LabelUnits.MmToDots(GapVerticalMm);

    [JsonIgnore]
    public int LeadOffsetPoints => LabelUnits.MmToDots(LeadOffsetMm);

    [JsonIgnore]
    public int OffsetXPoints => LabelUnits.MmToDots(OffsetXMm);

    /// <summary>Largura ocupada por uma linha completa de etiquetas.</summary>
    [JsonIgnore]
    public int RowWidthPoints =>
        OffsetXPoints + (Columns * WidthPoints) + ((Columns - 1) * GapHorizontalPoints);

    [JsonIgnore]
    public string SizeText => LabelUnits.DescribeSize(WidthPoints, HeightPoints);

    [JsonIgnore]
    public string Summary =>
        $"{EffectiveWidthMm:0.#} × {EffectiveHeightMm:0.#} mm · {KindText}" +
        (Columns > 1 ? $" · {Columns} colunas" : string.Empty);

    /// <summary>Geometria em pontos, pronta para a composição da tira.</summary>
    public LabelGeometry ToGeometry(int headWidthPoints) => new()
    {
        HeadWidthPoints = headWidthPoints,
        WidthPoints = WidthPoints,
        HeightPoints = HeightPoints,
        MarginTopPoints = MarginTopPoints,
        MarginBottomPoints = MarginBottomPoints,
        MarginLeftPoints = MarginLeftPoints,
        MarginRightPoints = MarginRightPoints,
        GapHorizontalPoints = GapHorizontalPoints,
        GapVerticalPoints = GapVerticalPoints,
        LeadOffsetPoints = LeadOffsetPoints,
        OffsetXPoints = OffsetXPoints,
        Columns = Columns,
    };

    /// <summary>
    /// Valida o formato contra a largura real do cabeçote. Nada aqui presume
    /// sensor de gap: apenas garante que o desenho cabe na área física.
    /// </summary>
    public LabelFormatValidation Validate(int headWidthPoints)
    {
        var errors = new List<string>();
        var warnings = new List<string>();

        if (string.IsNullOrWhiteSpace(Name))
        {
            errors.Add("O formato precisa de um nome.");
        }

        if (headWidthPoints < 64 || headWidthPoints > 1024)
        {
            errors.Add("A largura do cabeçote é inválida.");
        }

        if (EffectiveWidthMm < LabelUnits.MinimumSizeMm || EffectiveWidthMm > LabelUnits.MaximumSizeMm)
        {
            errors.Add($"A largura deve ficar entre {LabelUnits.MinimumSizeMm} e " +
                       $"{LabelUnits.MaximumSizeMm} mm.");
        }

        if (EffectiveHeightMm < LabelUnits.MinimumSizeMm || EffectiveHeightMm > LabelUnits.MaximumSizeMm)
        {
            errors.Add($"A altura deve ficar entre {LabelUnits.MinimumSizeMm} e " +
                       $"{LabelUnits.MaximumSizeMm} mm.");
        }

        var maxWidthMm = headWidthPoints / (double)LabelUnits.DotsPerMillimeter;
        if (EffectiveWidthMm > maxWidthMm + 1e-6)
        {
            errors.Add(
                $"A largura de {EffectiveWidthMm:0.#} mm excede o cabeçote de " +
                $"{maxWidthMm:0.#} mm ({headWidthPoints} pontos). Reduza a largura ou use orientação paisagem.");
        }

        if (MarginLeftMm + MarginRightMm >= EffectiveWidthMm)
        {
            errors.Add("As margens laterais consomem toda a largura da etiqueta.");
        }

        if (MarginTopMm + MarginBottomMm >= EffectiveHeightMm)
        {
            errors.Add("As margens superior e inferior consomem toda a altura da etiqueta.");
        }

        if (Columns < 1 || Columns > 4)
        {
            errors.Add("O número de colunas deve ficar entre 1 e 4.");
        }

        if (RowWidthPoints > headWidthPoints)
        {
            errors.Add(
                $"A linha de {Columns} etiqueta(s) ocupa {RowWidthPoints} pontos e passa do " +
                $"cabeçote de {headWidthPoints} pontos.");
        }

        if (LabelUnits.DotsToMm(WidthPoints) < LabelUnits.MinimumSizeMm ||
            LabelUnits.DotsToMm(HeightPoints) < LabelUnits.MinimumSizeMm)
        {
            errors.Add($"As dimensões em pontos ficaram abaixo do mínimo de {LabelUnits.MinimumSizeMm} mm.");
        }

        var contentWidth = WidthPoints - MarginLeftPoints - MarginRightPoints;
        var contentHeight = HeightPoints - MarginTopPoints - MarginBottomPoints;
        if (contentWidth < 16 || contentHeight < 16)
        {
            warnings.Add("A área útil da etiqueta é muito pequena (menos de 2 mm em algum sentido).");
        }

        if (Kind == LabelPaperKind.PreCortada && GapVerticalMm <= 0 && Columns == 1)
        {
            warnings.Add(
                "Etiquetas pré-cortadas normalmente têm um espaço entre elas. " +
                "Confira o espaçamento vertical do seu rolo.");
        }

        if (LeadOffsetMm > 0 && Kind == LabelPaperKind.PreCortada)
        {
            warnings.Add(
                "O deslocamento inicial é aplicado como linhas em branco. " +
                "A SC03h não tem sensor de gap: alinhe o início do rolo manualmente.");
        }

        return new LabelFormatValidation(errors, warnings);
    }

    public LabelPaperFormat Clone(bool newIdentity = false) => new()
    {
        Id = newIdentity ? Guid.NewGuid() : Id,
        Name = Name,
        Kind = Kind,
        Orientation = Orientation,
        WidthMm = WidthMm,
        HeightMm = HeightMm,
        MarginTopMm = MarginTopMm,
        MarginBottomMm = MarginBottomMm,
        MarginLeftMm = MarginLeftMm,
        MarginRightMm = MarginRightMm,
        GapHorizontalMm = GapHorizontalMm,
        GapVerticalMm = GapVerticalMm,
        LeadOffsetMm = LeadOffsetMm,
        OffsetXMm = OffsetXMm,
        Columns = Columns,
    };

    private void NotifyGeometry()
    {
        OnPropertyChanged(nameof(EffectiveWidthMm));
        OnPropertyChanged(nameof(EffectiveHeightMm));
        OnPropertyChanged(nameof(WidthPoints));
        OnPropertyChanged(nameof(HeightPoints));
        OnPropertyChanged(nameof(MarginTopPoints));
        OnPropertyChanged(nameof(MarginBottomPoints));
        OnPropertyChanged(nameof(MarginLeftPoints));
        OnPropertyChanged(nameof(MarginRightPoints));
        OnPropertyChanged(nameof(GapHorizontalPoints));
        OnPropertyChanged(nameof(GapVerticalPoints));
        OnPropertyChanged(nameof(LeadOffsetPoints));
        OnPropertyChanged(nameof(OffsetXPoints));
        OnPropertyChanged(nameof(RowWidthPoints));
        OnPropertyChanged(nameof(SizeText));
        OnPropertyChanged(nameof(Summary));
    }

    /// <summary>
    /// Formatos predefinidos comuns. São apenas pontos de partida editáveis:
    /// larguras acima do cabeçote (50 mm) continuam na lista, mas a validação
    /// avisa que não cabem em 384 pontos.
    /// </summary>
    public static IReadOnlyList<LabelPaperFormat> CreatePresets() => new[]
    {
        Preset("Etiqueta 20 × 30 mm", 20, 30),
        Preset("Etiqueta 30 × 20 mm", 30, 20),
        Preset("Etiqueta 30 × 40 mm", 30, 40),
        Preset("Etiqueta 40 × 30 mm", 40, 30),
        Preset("Etiqueta 40 × 50 mm", 40, 50),
        Preset("Etiqueta 50 × 30 mm", 50, 30),
        Preset("Etiqueta 50 × 50 mm", 50, 50),
    };

    private static LabelPaperFormat Preset(string name, double widthMm, double heightMm) => new()
    {
        Name = name,
        Kind = LabelPaperKind.Continua,
        WidthMm = widthMm,
        HeightMm = heightMm,
        MarginLeftMm = 1,
        MarginRightMm = 1,
        MarginTopMm = 1,
        MarginBottomMm = 1,
        GapVerticalMm = 2,
        GapHorizontalMm = 2,
    };
}
