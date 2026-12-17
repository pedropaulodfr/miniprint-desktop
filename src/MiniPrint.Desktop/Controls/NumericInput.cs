using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace MiniPrint.Desktop.Controls;

/// <summary>
/// Transforma um <see cref="TextBox"/> em campo numérico sem o efeito colateral
/// clássico do WPF: quando o texto é ligado diretamente a uma propriedade
/// <c>double</c> com <c>UpdateSourceTrigger=PropertyChanged</c>, qualquer
/// digitação parcial (ex.: "1" antes de "16") é enviada ao ViewModel, que a
/// limita ao mínimo/máximo e devolve o texto — o campo então fica preso no
/// limite (era o que acontecia com o Tamanho: 1 virava 6 e 16 virava 48).
///
/// Regras aplicadas aqui:
/// <list type="bullet">
/// <item>enquanto digita, só valores já válidos (dentro de mínimo/máximo) são
/// aplicados; texto parcial ou fora da faixa não mexe no valor;</item>
/// <item>o texto digitado nunca é reescrito no meio da digitação;</item>
/// <item>ao sair do campo (ou pressionar Enter) o valor é limitado à faixa,
/// arredondado e o texto normalizado;</item>
/// <item>caracteres que não fazem parte de um número são bloqueados.</item>
/// </list>
///
/// Uso: <c>&lt;TextBox local:NumericInput.Value="{Binding FontSize}"
/// local:NumericInput.Minimum="6" local:NumericInput.Maximum="48" /&gt;</c>
/// </summary>
public static class NumericInput
{
    private static readonly ConditionalWeakTable<TextBox, BoxState> States = new();

    /// <summary>Regex de número parcial: sinal opcional e no máximo um separador decimal.</summary>
    private static readonly Regex PartialNumberPattern = new(
        @"^[+-]?\d*([.,]\d*)?$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>Valor numérico do campo (bidirecional por padrão).</summary>
    public static readonly DependencyProperty ValueProperty = DependencyProperty.RegisterAttached(
        "Value",
        typeof(double),
        typeof(NumericInput),
        new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnValueChanged));

    /// <summary>Menor valor aceito. Ao sair do campo, valores menores são elevados ao mínimo.</summary>
    public static readonly DependencyProperty MinimumProperty = DependencyProperty.RegisterAttached(
        "Minimum",
        typeof(double),
        typeof(NumericInput),
        new PropertyMetadata(double.MinValue, OnRangeChanged));

    /// <summary>Maior valor aceito. Ao sair do campo, valores maiores são reduzidos ao máximo.</summary>
    public static readonly DependencyProperty MaximumProperty = DependencyProperty.RegisterAttached(
        "Maximum",
        typeof(double),
        typeof(NumericInput),
        new PropertyMetadata(double.MaxValue, OnRangeChanged));

    /// <summary>Casas decimais exibidas/arredondadas ao confirmar (0 = inteiro).</summary>
    public static readonly DependencyProperty DecimalDigitsProperty = DependencyProperty.RegisterAttached(
        "DecimalDigits",
        typeof(int),
        typeof(NumericInput),
        new PropertyMetadata(2, OnRangeChanged));

    public static double GetValue(DependencyObject element) => (double)element.GetValue(ValueProperty);

    public static void SetValue(DependencyObject element, double value) => element.SetValue(ValueProperty, value);

    public static double GetMinimum(DependencyObject element) => (double)element.GetValue(MinimumProperty);

    public static void SetMinimum(DependencyObject element, double value) => element.SetValue(MinimumProperty, value);

    public static double GetMaximum(DependencyObject element) => (double)element.GetValue(MaximumProperty);

    public static void SetMaximum(DependencyObject element, double value) => element.SetValue(MaximumProperty, value);

    public static int GetDecimalDigits(DependencyObject element) => (int)element.GetValue(DecimalDigitsProperty);

    public static void SetDecimalDigits(DependencyObject element, int value) => element.SetValue(DecimalDigitsProperty, value);

    /// <summary>
    /// Converte o texto em número. Aceita ponto ou vírgula como separador
    /// decimal (o teclado numérico do Windows segue a cultura atual, que é
    /// pt-BR com vírgula, mas muita gente digita ponto).
    /// </summary>
    public static bool TryParseNumber(string? text, out double value)
    {
        value = 0d;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var trimmed = text.Trim();
        var separators = 0;
        foreach (var c in trimmed)
        {
            if (c is '.' or ',')
            {
                separators++;
            }
        }

        if (separators > 1)
        {
            return false;
        }

        var normalized = trimmed.Replace(',', '.');
        if (!double.TryParse(
                normalized,
                NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture,
                out var parsed))
        {
            return false;
        }

        if (double.IsNaN(parsed) || double.IsInfinity(parsed))
        {
            return false;
        }

        value = parsed;
        return true;
    }

    /// <summary>
    /// Indica se o texto ainda pode virar um número (número incompleto como
    /// "1," ou "-" é aceitável durante a digitação).
    /// </summary>
    public static bool IsPartialNumber(string? text, int decimalDigits, bool allowNegative)
    {
        if (text is null)
        {
            return false;
        }

        if (text.Length == 0)
        {
            return true;
        }

        if (!PartialNumberPattern.IsMatch(text))
        {
            return false;
        }

        if (decimalDigits <= 0 && (text.Contains('.') || text.Contains(',')))
        {
            return false;
        }

        return allowNegative || !text.Contains('-');
    }

    /// <summary>Formata o valor para exibição na cultura atual, sem zeros à direita.</summary>
    public static string FormatNumber(double value, int decimalDigits)
    {
        var digits = Math.Clamp(decimalDigits, 0, 4);
        var rounded = Math.Round(value, digits, MidpointRounding.AwayFromZero);

        if (Math.Abs(rounded) < 1e-12)
        {
            rounded = 0d;
        }

        var format = digits == 0 ? "0" : "0." + new string('#', digits);
        return rounded.ToString(format, CultureInfo.CurrentCulture);
    }

    /// <summary>Limita o valor à faixa configurada.</summary>
    public static double Clamp(double value, double minimum, double maximum) =>
        minimum > maximum ? value : Math.Min(Math.Max(value, minimum), maximum);

    private static void OnRangeChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is TextBox box)
        {
            EnsureAttached(box);
        }
    }

    private static void OnValueChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TextBox box)
        {
            return;
        }

        var state = EnsureAttached(box);
        if (state.Syncing)
        {
            // Mudança veio do próprio texto que o usuário está digitando.
            return;
        }

        var value = ToDouble(e.NewValue);
        if (TryParseNumber(box.Text, out var current) && AreEqual(current, value))
        {
            // O texto já representa o valor: não reformata no meio da digitação.
            return;
        }

        if (box.IsKeyboardFocusWithin && TryParseNumber(box.Text, out _))
        {
            // Campo em edição com texto válido mas diferente (ex.: valor trocado
            // por um atalho): preserva o que o usuário digitou até ele confirmar.
            return;
        }

        state.Syncing = true;
        try
        {
            box.Text = FormatNumber(value, GetDecimalDigits(box));
        }
        finally
        {
            state.Syncing = false;
        }
    }

    private static BoxState EnsureAttached(TextBox box)
    {
        var state = States.GetOrCreateValue(box);
        if (state.Attached)
        {
            return state;
        }

        state.Attached = true;
        box.TextChanged += OnTextChanged;
        box.LostFocus += OnLostFocus;
        box.PreviewTextInput += OnPreviewTextInput;
        box.PreviewKeyDown += OnPreviewKeyDown;
        DataObject.AddPastingHandler(box, OnPaste);
        return state;
    }

    private static void OnTextChanged(object sender, TextChangedEventArgs e)
    {
        var box = (TextBox)sender;
        var state = EnsureAttached(box);
        if (state.Syncing)
        {
            return;
        }

        if (!TryParseNumber(box.Text, out var parsed))
        {
            // Digitação parcial (vazio, "1,", "-"): mantém o último valor válido.
            return;
        }

        var minimum = GetMinimum(box);
        var maximum = GetMaximum(box);
        if (parsed < minimum || parsed > maximum)
        {
            // Fora da faixa: só limita quando o usuário confirmar.
            return;
        }

        if (AreEqual(ToDouble(box.GetValue(ValueProperty)), parsed))
        {
            return;
        }

        state.Syncing = true;
        try
        {
            box.SetCurrentValue(ValueProperty, parsed);
        }
        finally
        {
            state.Syncing = false;
        }
    }

    private static void OnLostFocus(object sender, RoutedEventArgs e) => Commit((TextBox)sender);

    private static void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter)
        {
            return;
        }

        var box = (TextBox)sender;
        Commit(box);
        box.SelectAll();
        e.Handled = true;
    }

    /// <summary>
    /// Confirma o texto: limita à faixa, arredonda, grava o valor e normaliza o
    /// texto. Texto inválido volta para o último valor válido.
    /// </summary>
    private static void Commit(TextBox box)
    {
        var state = EnsureAttached(box);
        var minimum = GetMinimum(box);
        var maximum = GetMaximum(box);
        var digits = Math.Clamp(GetDecimalDigits(box), 0, 4);
        var current = ToDouble(box.GetValue(ValueProperty));

        var value = TryParseNumber(box.Text, out var parsed)
            ? Clamp(parsed, minimum, maximum)
            : current;

        value = Math.Round(value, digits, MidpointRounding.AwayFromZero);

        state.Syncing = true;
        try
        {
            box.Text = FormatNumber(value, digits);
            if (!AreEqual(current, value))
            {
                box.SetCurrentValue(ValueProperty, value);
            }
        }
        finally
        {
            state.Syncing = false;
        }
    }

    private static void OnPreviewTextInput(object sender, TextCompositionEventArgs e)
    {
        var box = (TextBox)sender;
        var candidate = BuildCandidate(box, e.Text);
        if (!IsPartialNumber(candidate, GetDecimalDigits(box), GetMinimum(box) < 0))
        {
            e.Handled = true;
        }
    }

    private static void OnPaste(object sender, DataObjectPastingEventArgs e)
    {
        var box = (TextBox)sender;
        if (!e.SourceDataObject.GetDataPresent(DataFormats.UnicodeText, true))
        {
            e.CancelCommand();
            return;
        }

        var pasted = (e.SourceDataObject.GetData(DataFormats.UnicodeText) as string ?? string.Empty).Trim();
        var candidate = BuildCandidate(box, pasted);
        if (!IsPartialNumber(candidate, GetDecimalDigits(box), GetMinimum(box) < 0) ||
            !TryParseNumber(pasted, out _))
        {
            e.CancelCommand();
        }
    }

    private static string BuildCandidate(TextBox box, string inserted)
    {
        var current = box.Text ?? string.Empty;
        var start = Math.Clamp(box.SelectionStart, 0, current.Length);
        var length = Math.Clamp(box.SelectionLength, 0, current.Length - start);
        return current.Remove(start, length).Insert(start, inserted);
    }

    private static double ToDouble(object? value) => value switch
    {
        double d => d,
        int i => i,
        float f => f,
        decimal m => (double)m,
        _ => 0d,
    };

    private static bool AreEqual(double a, double b) => Math.Abs(a - b) < 1e-9;

    private sealed class BoxState
    {
        public bool Attached { get; set; }

        public bool Syncing { get; set; }
    }
}
