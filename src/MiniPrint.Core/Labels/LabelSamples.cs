using MiniPrint.Core.Configuration;
using MiniPrint.Core.Templates;

namespace MiniPrint.Core.Labels;

/// <summary>
/// Modelos de etiqueta de exemplo. São construídos a partir da geometria real
/// do formato (em pontos), então funcionam em qualquer tamanho que caiba no
/// cabeçote. O usuário pode editar tudo depois de adicionar.
/// </summary>
public static class LabelSamples
{
    public static IReadOnlyList<(string Name, DocumentTemplate Template)> CreateAll(LabelGeometry geometry) =>
        new[]
        {
            ("Etiqueta de produto", CreateProduct(geometry)),
            ("Etiqueta de preço", CreatePrice(geometry)),
            ("Etiqueta de identificação", CreateIdentification(geometry)),
            ("Etiqueta de endereço", CreateAddress(geometry)),
            ("Etiqueta de validade", CreateExpiry(geometry)),
        };

    public static DocumentTemplate CreateProduct(LabelGeometry geometry)
    {
        var layout = NewLayout(geometry);
        var box = new Box(geometry);
        var compact = geometry.WidthPoints < 260;

        layout.Elements.Add(Text(box, "Título", "PRODUTO", 0, compact ? 20 : 26, compact ? 10 : 12.5,
            bold: true, TextAlignment.Centro));
        layout.Elements.Add(Line(box, "Divisória do título", compact ? 22 : 28, 2));
        layout.Elements.Add(Field(box, "Produto", "produto", compact ? 26 : 34, compact ? 30 : 34,
            compact ? 9 : 11, bold: true));

        var barcodeHeight = Math.Clamp(box.Height / 4, 36, 72);
        var barcodeY = box.Height - barcodeHeight;

        layout.Elements.Add(Text(
            box,
            "Preço",
            "Preço: R$ {{preco}}",
            compact ? 60 : 72,
            Math.Max(14, barcodeY - (compact ? 66 : 78)),
            compact ? 9 : 10.5));

        layout.Elements.Add(new LayoutElement
        {
            Kind = LayoutElementKind.CodigoBarras,
            Name = "Código de barras",
            X = box.Left,
            Y = box.Top + barcodeY,
            Width = box.Width,
            Height = barcodeHeight,
            BarcodeSymbology = BarcodeSymbology.Ean8,
            BarcodeContent = "{{codigo}}",
            ShowBarcodeText = true,
            BarcodeMargin = 2,
        });

        return Finish(layout, "Etiqueta de produto", geometry,
            Field_("produto", "Produto", TemplateFieldType.TextoCurto, "Café torrado 500 g"),
            Field_("preco", "Preço", TemplateFieldType.Monetario, "18,90"),
            Field_("codigo", "Código", TemplateFieldType.TextoCurto, "7891234"));
    }

    public static DocumentTemplate CreatePrice(LabelGeometry geometry)
    {
        var layout = NewLayout(geometry);
        var box = new Box(geometry);
        var compact = geometry.WidthPoints < 260;

        layout.Elements.Add(Text(box, "Título", "OFERTA", 0, 18, compact ? 9 : 10,
            bold: true, TextAlignment.Centro));
        layout.Elements.Add(Text(box, "Produto", "{{produto}}", compact ? 18 : 20, compact ? 18 : 22, 9.5));
        layout.Elements.Add(Text(box, "Preço", "R$ {{preco}}", compact ? 38 : 44, compact ? 34 : 40,
            compact ? 16 : 22, bold: true, TextAlignment.Centro));
        layout.Elements.Add(Field(box, "Código", "codigo", box.Height - 20, 18, 8, alignment: TextAlignment.Centro));

        return Finish(layout, "Etiqueta de preço", geometry,
            Field_("produto", "Produto", TemplateFieldType.TextoCurto, "Arroz tipo 1 5 kg"),
            Field_("preco", "Preço", TemplateFieldType.Monetario, "24,90"),
            Field_("codigo", "Código", TemplateFieldType.TextoCurto, "7891234"));
    }

    public static DocumentTemplate CreateIdentification(LabelGeometry geometry)
    {
        var layout = NewLayout(geometry);
        var box = new Box(geometry);

        layout.Elements.Add(Text(box, "Título", "IDENTIFICAÇÃO", 0, 18, 10.5, bold: true, TextAlignment.Centro));
        layout.Elements.Add(Line(box, "Divisória", 20, 2));
        layout.Elements.Add(Field(box, "Nome", "nome", 26, 40, 13, bold: true));

        var qrSide = Math.Clamp(box.Height - 78, 42, 96);
        var qrTop = box.Height - qrSide;
        layout.Elements.Add(Text(
            box,
            "Setor",
            "Setor: {{setor}}",
            70,
            Math.Max(14, qrTop - 74),
            9.5));

        layout.Elements.Add(new LayoutElement
        {
            Kind = LayoutElementKind.QrCode,
            Name = "QR Code",
            X = box.Left + box.Width - qrSide,
            Y = box.Top + qrTop,
            Width = qrSide,
            Height = qrSide,
            BarcodeContent = "{{codigo}}",
            BarcodeMargin = 2,
            QrErrorLevel = QrErrorLevel.Medio,
        });

        return Finish(layout, "Etiqueta de identificação", geometry,
            Field_("nome", "Nome", TemplateFieldType.TextoCurto, "Ana Souza"),
            Field_("setor", "Setor", TemplateFieldType.TextoCurto, "Financeiro"),
            Field_("codigo", "Código", TemplateFieldType.TextoCurto, "MP-0001"));
    }

    public static DocumentTemplate CreateAddress(LabelGeometry geometry)
    {
        var layout = NewLayout(geometry);
        var box = new Box(geometry);

        layout.Elements.Add(Text(box, "Destinatário", "{{nome}}", 0, 30, 11, bold: true));
        layout.Elements.Add(Text(box, "Endereço", "{{endereco}}", 34, 54, 9.5));
        layout.Elements.Add(Text(box, "CEP", "CEP: {{cep}}", 90, 20, 9.5));
        layout.Elements.Add(Line(box, "Divisória", Math.Max(112, box.Height - 20), 2));

        return Finish(layout, "Etiqueta de endereço", geometry,
            Field_("nome", "Destinatário", TemplateFieldType.TextoCurto, "João Lima"),
            Field_("endereco", "Endereço", TemplateFieldType.TextoLongo, "Rua das Flores, 120 — Apto 42"),
            Field_("cep", "CEP", TemplateFieldType.TextoCurto, "60000-000"));
    }

    public static DocumentTemplate CreateExpiry(LabelGeometry geometry)
    {
        var layout = NewLayout(geometry);
        var box = new Box(geometry);

        layout.Elements.Add(Text(box, "Título", "VALIDADE", 0, 20, 11, bold: true, TextAlignment.Centro));
        layout.Elements.Add(Field(box, "Validade", "validade", 24, 34, 18, bold: true, TextAlignment.Centro));
        layout.Elements.Add(Text(box, "Lote", "Lote: {{lote}}", 64, 20, 9));
        layout.Elements.Add(new LayoutElement
        {
            Kind = LayoutElementKind.QrCode,
            Name = "QR Code do lote",
            X = box.Left,
            Y = box.Top + Math.Max(90, box.Height - 56),
            Width = 48,
            Height = 48,
            BarcodeContent = "{{lote}}",
            BarcodeMargin = 1,
        });

        return Finish(layout, "Etiqueta de validade", geometry,
            Field_("validade", "Validade", TemplateFieldType.Data, "31/12/2026"),
            Field_("lote", "Lote", TemplateFieldType.TextoCurto, "L2026-01"));
    }

    // ---------- montagem ----------

    private static DocumentLayout NewLayout(LabelGeometry geometry) => new()
    {
        Width = geometry.WidthPoints,
        Height = geometry.HeightPoints,
        AutoHeight = false,
        MarginLeft = geometry.MarginLeftPoints,
        MarginRight = geometry.MarginRightPoints,
        MarginTop = geometry.MarginTopPoints,
        MarginBottom = geometry.MarginBottomPoints,
        SnapToGrid = true,
        GridSize = 4,
        Elements = new List<LayoutElement>(),
    };

    private static DocumentTemplate Finish(
        DocumentLayout layout,
        string name,
        LabelGeometry geometry,
        params TemplateField[] fields) => new()
    {
        Name = name,
        Description = $"Etiqueta de {LabelUnits.DotsToMm(geometry.WidthPoints):0.#} × " +
                      $"{LabelUnits.DotsToMm(geometry.HeightPoints):0.#} mm",
        PaperWidth = geometry.WidthPoints,
        Layout = layout,
        Fields = fields.ToList(),
    };

    private static LayoutElement Text(
        Box box,
        string name,
        string text,
        int offsetY,
        int height,
        double fontSize,
        bool bold = false,
        TextAlignment alignment = TextAlignment.Esquerda) => new()
    {
        Kind = LayoutElementKind.Texto,
        Name = name,
        X = box.Left,
        Y = box.Top + offsetY,
        Width = box.Width,
        Height = Math.Max(8, height),
        Text = text,
        FontSize = fontSize,
        Bold = bold,
        Alignment = alignment,
        Overflow = OverflowMode.QuebrarLinha,
    };

    private static LayoutElement Field(
        Box box,
        string name,
        string fieldKey,
        int offsetY,
        int height,
        double fontSize,
        bool bold = false,
        TextAlignment alignment = TextAlignment.Esquerda) => new()
    {
        Kind = LayoutElementKind.Campo,
        Name = name,
        FieldKey = fieldKey,
        Text = name,
        X = box.Left,
        Y = box.Top + offsetY,
        Width = box.Width,
        Height = Math.Max(8, height),
        FontSize = fontSize,
        Bold = bold,
        Alignment = alignment,
        Overflow = OverflowMode.ReduzirFonte,
    };

    private static LayoutElement Line(Box box, string name, int offsetY, int thickness) => new()
    {
        Kind = LayoutElementKind.Linha,
        Name = name,
        X = box.Left,
        Y = box.Top + offsetY,
        Width = box.Width,
        Height = thickness,
        Thickness = thickness,
    };

    private static TemplateField Field_(
        string key,
        string label,
        TemplateFieldType type,
        string defaultValue) => new()
    {
        Key = key,
        Label = label,
        Type = type,
        Required = true,
        DefaultValue = defaultValue,
    };

    /// <summary>Área útil interna, com uma folga de 0,5 mm do desenho.</summary>
    private readonly record struct Box(LabelGeometry Geometry)
    {
        public int Left => Geometry.MarginLeftPoints + 4;

        public int Top => Geometry.MarginTopPoints + 4;

        public int Width => Math.Max(40, Geometry.ContentWidth - 8);

        public int Height => Math.Max(60, Geometry.ContentHeight - 8);
    }
}
