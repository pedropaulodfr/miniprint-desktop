using System.Globalization;
using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using MiniPrint.Desktop.Controls;
using Xunit;

namespace MiniPrint.Tests;

public class NumericInputTests
{
    // ---------- parsing e formatação ----------

    [Theory]
    [InlineData("16", 16d)]
    [InlineData(" 16 ", 16d)]
    [InlineData("16,5", 16.5d)]
    [InlineData("16.5", 16.5d)]
    [InlineData("-3", -3d)]
    [InlineData("0,8", 0.8d)]
    public void TryParseNumber_aceita_ponto_e_virgula(string text, double expected)
    {
        Assert.True(NumericInput.TryParseNumber(text, out var value));
        Assert.Equal(expected, value, 6);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("abc")]
    [InlineData("1,2,3")]
    [InlineData("1.2.3")]
    [InlineData("1e5")]
    [InlineData("16 pontos")]
    [InlineData(null)]
    public void TryParseNumber_rejeita_texto_invalido(string? text)
    {
        Assert.False(NumericInput.TryParseNumber(text, out _));
    }

    [Theory]
    [InlineData("")]
    [InlineData("1")]
    [InlineData("16")]
    [InlineData("1,")]
    [InlineData("1,5")]
    [InlineData("-")]
    public void IsPartialNumber_aceita_digitacao_em_andamento(string text)
    {
        Assert.True(NumericInput.IsPartialNumber(text, decimalDigits: 2, allowNegative: true));
    }

    [Theory]
    [InlineData("1,2,3")]
    [InlineData("abc")]
    [InlineData("1 6")]
    [InlineData("--1")]
    public void IsPartialNumber_bloqueia_caracteres_invalidos(string text)
    {
        Assert.False(NumericInput.IsPartialNumber(text, decimalDigits: 2, allowNegative: true));
    }

    [Fact]
    public void IsPartialNumber_bloqueia_separador_em_campo_inteiro()
    {
        Assert.False(NumericInput.IsPartialNumber("1,", decimalDigits: 0, allowNegative: false));
        Assert.False(NumericInput.IsPartialNumber("1.5", decimalDigits: 0, allowNegative: false));
        Assert.True(NumericInput.IsPartialNumber("15", decimalDigits: 0, allowNegative: false));
    }

    [Fact]
    public void IsPartialNumber_respeita_sinal()
    {
        Assert.False(NumericInput.IsPartialNumber("-1", decimalDigits: 0, allowNegative: false));
        Assert.True(NumericInput.IsPartialNumber("-1", decimalDigits: 0, allowNegative: true));
    }

    [Fact]
    public void FormatNumber_nao_mostra_zeros_a_direita()
    {
        var separator = CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator;

        Assert.Equal("16", NumericInput.FormatNumber(16d, 1));
        Assert.Equal("16", NumericInput.FormatNumber(16d, 2));
        Assert.Equal("1" + separator + "5", NumericInput.FormatNumber(1.5d, 2));
        Assert.Equal("1" + separator + "15", NumericInput.FormatNumber(1.15d, 2));
        Assert.Equal("0", NumericInput.FormatNumber(-0.0000001d, 2));
    }

    [Fact]
    public void Clamp_respeita_os_limites()
    {
        Assert.Equal(6, NumericInput.Clamp(1, 6, 48));
        Assert.Equal(48, NumericInput.Clamp(99, 6, 48));
        Assert.Equal(16, NumericInput.Clamp(16, 6, 48));
        Assert.Equal(2.5, NumericInput.Clamp(9, 0.8, 2.5));
    }

    // ---------- comportamento no TextBox (o bug relatado) ----------

    /// <summary>
    /// Regressão do bug "digito 16 e fica 48": com binding direto em
    /// <c>double</c> + PropertyChanged, o valor parcial "1" era limitado para 6
    /// e o texto reescrito; digitar "6" em seguida virava 66 e caía no limite
    /// de 48. O campo numérico precisa deixar o usuário terminar a digitação.
    /// </summary>
    [Fact]
    public void Digitar_tamanho_16_nao_e_sobrescrito_pelo_limite_48()
    {
        RunOnSta(() =>
        {
            var viewModel = new ClampedNumberViewModel { FontSize = 48 };
            var box = CreateBoundBox(viewModel, nameof(ClampedNumberViewModel.FontSize), minimum: 6, maximum: 48, digits: 1);

            Assert.Equal("48", box.Text);

            // Usuário seleciona tudo e digita "1" (primeiro dígito de 16).
            box.Text = "1";
            Assert.Equal("1", box.Text);
            Assert.Equal(48, viewModel.FontSize);

            // Segundo dígito: 16.
            box.Text += "6";
            Assert.Equal("16", box.Text);
            Assert.Equal(16, viewModel.FontSize);
        });
    }

    [Fact]
    public void Valor_fora_da_faixa_so_e_limitado_ao_sair_do_campo()
    {
        RunOnSta(() =>
        {
            var viewModel = new ClampedNumberViewModel { FontSize = 16 };
            var box = CreateBoundBox(viewModel, nameof(ClampedNumberViewModel.FontSize), minimum: 6, maximum: 48, digits: 1);

            box.Text = "99";
            Assert.Equal("99", box.Text);
            Assert.Equal(16, viewModel.FontSize);

            box.RaiseEvent(new RoutedEventArgs(UIElement.LostFocusEvent));
            Assert.Equal("48", box.Text);
            Assert.Equal(48, viewModel.FontSize);
        });
    }

    [Fact]
    public void Texto_invalido_volta_para_o_ultimo_valor_valido()
    {
        RunOnSta(() =>
        {
            var viewModel = new ClampedNumberViewModel { FontSize = 16 };
            var box = CreateBoundBox(viewModel, nameof(ClampedNumberViewModel.FontSize), minimum: 6, maximum: 48, digits: 1);

            box.Text = string.Empty;
            Assert.Equal(string.Empty, box.Text);
            Assert.Equal(16, viewModel.FontSize);

            box.RaiseEvent(new RoutedEventArgs(UIElement.LostFocusEvent));
            Assert.Equal("16", box.Text);
            Assert.Equal(16, viewModel.FontSize);
        });
    }

    [Fact]
    public void Valor_alterado_no_viewmodel_atualiza_o_texto()
    {
        RunOnSta(() =>
        {
            var viewModel = new ClampedNumberViewModel { FontSize = 16 };
            var box = CreateBoundBox(viewModel, nameof(ClampedNumberViewModel.FontSize), minimum: 6, maximum: 48, digits: 1);

            viewModel.FontSize = 24;
            Assert.Equal("24", box.Text);
        });
    }

    private static TextBox CreateBoundBox(
        ClampedNumberViewModel viewModel,
        string property,
        double minimum,
        double maximum,
        int digits)
    {
        var box = new TextBox();
        NumericInput.SetMinimum(box, minimum);
        NumericInput.SetMaximum(box, maximum);
        NumericInput.SetDecimalDigits(box, digits);
        box.SetBinding(
            NumericInput.ValueProperty,
            new Binding(property)
            {
                Source = viewModel,
                Mode = BindingMode.TwoWay,
                UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged,
            });
        return box;
    }

    private static void RunOnSta(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });

        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        if (failure is not null)
        {
            ExceptionDispatchInfo.Capture(failure).Throw();
        }
    }

    /// <summary>
    /// ViewModel mínimo que imita o <c>PrintViewModel</c>: propriedade
    /// <c>double</c> com clamp 6–48 no setter.
    /// </summary>
    private sealed class ClampedNumberViewModel : System.ComponentModel.INotifyPropertyChanged
    {
        private double _fontSize;

        public double FontSize
        {
            get => _fontSize;
            set
            {
                var clamped = Math.Clamp(value, 6, 48);
                if (Math.Abs(_fontSize - clamped) < 1e-9)
                {
                    return;
                }

                _fontSize = clamped;
                PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(FontSize)));
            }
        }

        public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
    }
}
