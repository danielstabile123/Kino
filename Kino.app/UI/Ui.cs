using System.Globalization;
using Microsoft.Maui.Controls.Shapes;

namespace Kino.app.UI;

/// <summary>Componentes visuais reutilizáveis (C# Markup) — mantém as telas consistentes.</summary>
public static class Ui
{
    public static readonly Color Primaria = Color.FromArgb("#1A5FD9");
    public static readonly Color Verde = Color.FromArgb("#0E9F6E");
    public static readonly Color Vermelho = Color.FromArgb("#E02424");
    public static readonly Color Ambar = Color.FromArgb("#D97706");
    public static readonly Color Cinza = Color.FromArgb("#6B7280");
    public static readonly Color Fundo = Color.FromArgb("#F3F5F9");
    public static readonly Color Linha = Color.FromArgb("#E5E7EB");

    public static readonly CultureInfo PtBr = new("pt-BR");
    public static string Moeda(decimal v) => v.ToString("C", PtBr);
    public static string Moeda(decimal? v) => v is null ? "—" : Moeda(v.Value);
    public static string Km(int? v) => v is null ? "—" : $"{v.Value.ToString("N0", PtBr)} km";
    public static string Data(DateOnly d) => d.ToString("dd/MM/yyyy", PtBr);
    public static string Data(DateOnly? d) => d is null ? "—" : Data(d.Value);

    public static Label Titulo(string t) => new() { Text = t, FontSize = 24, FontAttributes = FontAttributes.Bold, TextColor = Colors.Black };
    public static Label Subtitulo(string t) => new() { Text = t, FontSize = 17, FontAttributes = FontAttributes.Bold, TextColor = Colors.Black, Margin = new Thickness(0, 8, 0, 0) };
    public static Label Texto(string t, double size = 14, Color? cor = null, bool negrito = false) =>
        new() { Text = t, FontSize = size, TextColor = cor ?? Colors.Black, FontAttributes = negrito ? FontAttributes.Bold : FontAttributes.None };
    public static Label Discreto(string t, double size = 13) => new() { Text = t, FontSize = size, TextColor = Cinza };

    public static Border Card(params IView[] filhos)
    {
        var st = new VerticalStackLayout { Spacing = 6 };
        foreach (var f in filhos) st.Children.Add(f);
        return new Border
        {
            BackgroundColor = Colors.White,
            Stroke = Linha,
            StrokeThickness = 1,
            Padding = 14,
            StrokeShape = new RoundRectangle { CornerRadius = 14 },
            Content = st,
        };
    }

    public static Button Botao(string texto, Func<Task> acao, Color? cor = null, bool contorno = false)
    {
        var b = new Button
        {
            Text = texto,
            CornerRadius = 12,
            HeightRequest = 48,
            FontAttributes = FontAttributes.Bold,
            BackgroundColor = contorno ? Colors.White : cor ?? Primaria,
            TextColor = contorno ? cor ?? Primaria : Colors.White,
            BorderColor = cor ?? Primaria,
            BorderWidth = contorno ? 1.5 : 0,
        };
        b.Clicked += async (_, _) =>
        {
            b.IsEnabled = false;
            try { await acao(); } finally { b.IsEnabled = true; }
        };
        return b;
    }

    public static View Campo(string rotulo, View controle) => new VerticalStackLayout
    {
        Spacing = 2,
        Children = { Discreto(rotulo, 12), controle },
    };

    public static Entry Entrada(string placeholder = "", Keyboard? teclado = null, string? texto = null) =>
        new() { Placeholder = placeholder, Keyboard = teclado ?? Keyboard.Default, Text = texto, FontSize = 16 };

    /// <summary>Etiqueta colorida (status).</summary>
    public static Border Chip(string texto, Color cor) => new()
    {
        BackgroundColor = cor.WithAlpha(0.12f),
        StrokeThickness = 0,
        Padding = new Thickness(10, 3),
        StrokeShape = new RoundRectangle { CornerRadius = 10 },
        HorizontalOptions = LayoutOptions.Start,
        Content = new Label { Text = texto, TextColor = cor, FontSize = 12, FontAttributes = FontAttributes.Bold },
    };

    public static Color CorStatus(string status) => status switch
    {
        "EmAndamento" => Primaria,
        "Concluida" or "Pago" => Verde,
        "Cancelada" => Vermelho,
        "Pendente" or "Agendada" => Ambar,
        _ => Cinza,
    };

    /// <summary>Cartão de indicador (KPI) usado no dashboard.</summary>
    public static Border Kpi(string titulo, string valor, Color? cor = null, string? detalhe = null)
    {
        var c = Card(Discreto(titulo, 12),
            new Label { Text = valor, FontSize = 20, FontAttributes = FontAttributes.Bold, TextColor = cor ?? Colors.Black });
        if (detalhe is not null) ((VerticalStackLayout)c.Content!).Children.Add(Discreto(detalhe, 11));
        c.Padding = 12;
        return c;
    }

    /// <summary>Grade de 2 colunas para KPIs.</summary>
    public static Grid Grade2(params View[] itens)
    {
        var g = new Grid { ColumnSpacing = 10, RowSpacing = 10, ColumnDefinitions = { new(GridLength.Star), new(GridLength.Star) } };
        for (int i = 0; i < itens.Length; i++)
        {
            if (i % 2 == 0) g.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            g.Add(itens[i], i % 2, i / 2);
        }
        return g;
    }

    /// <summary>Barra horizontal proporcional (0–100%).</summary>
    public static Grid BarraProporcional(decimal percentual, Color cor, double altura = 10)
    {
        var p = (double)Math.Clamp(percentual, 0, 100);
        return new Grid
        {
            HeightRequest = altura,
            ColumnDefinitions = { new(new GridLength(Math.Max(p, 0.01), GridUnitType.Star)), new(new GridLength(Math.Max(100 - p, 0.01), GridUnitType.Star)) },
            Children =
            {
                new BoxView { Color = cor, CornerRadius = altura / 2 },
            },
            BackgroundColor = Linha,
        };
    }

    /// <summary>Faixa amarela "modo offline". Atualiza sozinha ao mudar a conexão.</summary>
    public static Border BannerOffline()
    {
        var lbl = new Label { TextColor = Color.FromArgb("#92400E"), FontSize = 13 };
        var b = new Border
        {
            BackgroundColor = Color.FromArgb("#FEF3C7"),
            Stroke = Color.FromArgb("#FCD34D"),
            Padding = 10,
            StrokeShape = new RoundRectangle { CornerRadius = 10 },
            Content = lbl,
            IsVisible = false,
        };
        b.BindingContext = lbl;
        return b;
    }

    public static void MostrarOffline(Border banner, bool offline, DateTime? cacheDe = null, int pendentes = 0)
    {
        var lbl = (Label)banner.Content!;
        var partes = new List<string>();
        if (offline)
            partes.Add("Sem conexão — exibindo dados salvos no aparelho" + (cacheDe is null ? "." : $" em {cacheDe:dd/MM HH:mm}."));
        if (pendentes > 0)
            partes.Add($"{pendentes} operação(ões) aguardando sincronização.");
        lbl.Text = string.Join("\n", partes);
        banner.IsVisible = partes.Count > 0;
    }
}
