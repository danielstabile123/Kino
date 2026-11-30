using Kino.app.Models;
using Kino.app.Services;
using Kino.app.UI;

namespace Kino.app.Pages;

/// <summary>Painel de BI do gestor: lucro, custo por km, gráficos e potes.</summary>
public class DashboardPage : KinoPage
{
    private int _periodo; // 0 = este mês, 1 = últimos 3 meses, 2 = últimos 6 meses

    public DashboardPage() : base("Painel") { }

    protected override async Task<IEnumerable<View>> Montar()
    {
        var hoje = DateOnly.FromDateTime(DateTime.Today);
        var de = _periodo switch
        {
            1 => new DateOnly(hoje.Year, hoje.Month, 1).AddMonths(-2),
            2 => new DateOnly(hoje.Year, hoje.Month, 1).AddMonths(-5),
            _ => new DateOnly(hoje.Year, hoje.Month, 1),
        };
        var r = await ApiClient.Instance.GetAsync<Dashboard>($"/dashboard?de={de:yyyy-MM-dd}&ate={hoje:yyyy-MM-dd}&meses=6");
        Origem(r);
        if (r.Data is null) return new[] { Erro(r.Erro) };
        var d = r.Data;
        var u = ApiClient.Instance.Usuario!;

        var seletor = new Picker
        {
            ItemsSource = new[] { "Este mês", "Últimos 3 meses", "Últimos 6 meses" },
            SelectedIndex = _periodo,
            FontSize = 15,
            TextColor = Ui.Primaria,
        };
        seletor.SelectedIndexChanged += async (_, _) => { _periodo = seletor.SelectedIndex; await RecarregarAsync(); };

        var lucroCor = d.Lucro >= 0 ? Ui.Verde : Ui.Vermelho;
        var views = new List<View>
        {
            Ui.Titulo($"Olá, {u.Nome.Split(' ')[0]}"),
            new Grid
            {
                ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) },
                Children = { Ui.Discreto($"{Ui.Data(d.Periodo.De)} a {Ui.Data(d.Periodo.Ate)}"), }
            }.Also(g => g.Add(seletor, 1, 0)),

            // Destaque: lucro do período
            Ui.Card(
                Ui.Discreto("Lucro do período (receitas − despesas pagas)"),
                new Label { Text = Ui.Moeda(d.Lucro), FontSize = 32, FontAttributes = FontAttributes.Bold, TextColor = lucroCor },
                Ui.Discreto(d.Margem is null ? "Sem receitas no período" : $"Margem de {d.Margem:0.0}% sobre as receitas")),

            Ui.Grade2(
                Ui.Kpi("Receitas", Ui.Moeda(d.Receitas), Ui.Verde),
                Ui.Kpi("Despesas", Ui.Moeda(d.Despesas), Ui.Vermelho),
                Ui.Kpi("Km rodados", Ui.Km(d.KmRodados), null, $"{d.ViagensConcluidas} viagem(ns) concluída(s)"),
                Ui.Kpi("Custo por km", d.CustoPorKm is null ? "—" : Ui.Moeda(d.CustoPorKm), Ui.Vermelho, "despesas ÷ km rodados"),
                Ui.Kpi("Receita por km", d.ReceitaPorKm is null ? "—" : Ui.Moeda(d.ReceitaPorKm), Ui.Verde, "frete ÷ km rodados"),
                Ui.Kpi("Lucro por km", d.LucroPorKm is null ? "—" : Ui.Moeda(d.LucroPorKm), d.LucroPorKm >= 0 ? Ui.Verde : Ui.Vermelho)),

            Ui.Subtitulo("Evolução mensal"),
            Ui.Card(GraficoView.Mensal(d.SerieMensal), Ui.Discreto("Toque em um mês para ver os valores.", 11)),

            Ui.Subtitulo("Caixa"),
            Ui.Grade2(
                Ui.Kpi("Saldo atual", Ui.Moeda(d.SaldoAtual), d.SaldoAtual >= 0 ? Ui.Primaria : Ui.Vermelho),
                Ui.Kpi("Viagens em andamento", d.ViagensEmAndamento.ToString()),
                Ui.Kpi("A receber", Ui.Moeda(d.AReceber), Ui.Verde, "lançamentos pendentes"),
                Ui.Kpi("A pagar", Ui.Moeda(d.APagar), Ui.Vermelho, "inclui parcelas futuras")),
        };

        // Despesas por categoria
        views.Add(Ui.Subtitulo("Para onde vai o dinheiro"));
        var cat = new List<IView>();
        foreach (var c in d.DespesasPorCategoria)
        {
            cat.Add(new Grid
            {
                ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) },
                Children = { Ui.Texto(c.Categoria, 13) },
            }.Also(g => g.Add(Ui.Texto($"{Ui.Moeda(c.Valor)}  ({c.Percentual:0.#}%)", 13, null, true), 1, 0)));
            cat.Add(Ui.BarraProporcional(c.Percentual, Ui.Vermelho, 8));
        }
        if (cat.Count == 0) cat.Add(Ui.Discreto("Sem despesas no período."));
        views.Add(Ui.Card(cat.ToArray()));

        // Potes
        views.Add(Ui.Subtitulo("Potes (divisão do lucro)"));
        views.Add(Potes(d));

        // Por veículo
        if (d.PorVeiculo.Count > 0)
        {
            views.Add(Ui.Subtitulo("Desempenho por veículo"));
            foreach (var v in d.PorVeiculo)
                views.Add(Ui.Card(
                    Ui.Texto($"{v.Placa} · {v.Modelo}", 15, null, true),
                    Ui.Discreto($"{Ui.Km(v.Km)} rodados · custo/km {(v.CustoPorKm is null ? "—" : Ui.Moeda(v.CustoPorKm))}"),
                    Ui.Texto($"Receitas {Ui.Moeda(v.Receitas)}  ·  Despesas {Ui.Moeda(v.Despesas)}", 13),
                    Ui.Texto($"Lucro {Ui.Moeda(v.Lucro)}", 14, v.Lucro >= 0 ? Ui.Verde : Ui.Vermelho, true)));
        }
        return views;
    }

    private static View Potes(Dashboard d)
    {
        var faixa = new Grid { HeightRequest = 16, ColumnSpacing = 0 };
        var col = 0;
        foreach (var p in d.Potes)
        {
            faixa.ColumnDefinitions.Add(new ColumnDefinition(new GridLength((double)p.Percentual, GridUnitType.Star)));
            faixa.Add(new BoxView { Color = Color.FromArgb(p.Cor) }, col++, 0);
        }
        if (d.PoteLivre.Percentual > 0)
        {
            faixa.ColumnDefinitions.Add(new ColumnDefinition(new GridLength((double)d.PoteLivre.Percentual, GridUnitType.Star)));
            faixa.Add(new BoxView { Color = Ui.Linha }, col, 0);
        }

        var itens = new List<IView>
        {
            Ui.Discreto(d.Lucro > 0
                ? $"Sugestão de destino para o lucro de {Ui.Moeda(d.Lucro)}:"
                : "Sem lucro no período: nada a distribuir. Percentuais configurados:"),
            faixa,
        };
        foreach (var p in d.Potes)
            itens.Add(new Grid
            {
                ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) },
                Children = { GraficoView.Item(Color.FromArgb(p.Cor), $"{p.Nome} ({p.Percentual:0.#}%)") },
            }.Also(g => g.Add(Ui.Texto(Ui.Moeda(p.Valor), 13, null, true), 1, 0)));
        if (d.PoteLivre.Percentual > 0)
            itens.Add(new Grid
            {
                ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) },
                Children = { GraficoView.Item(Ui.Cinza, $"Livre ({d.PoteLivre.Percentual:0.#}%)") },
            }.Also(g => g.Add(Ui.Texto(Ui.Moeda(d.PoteLivre.Valor), 13, null, true), 1, 0)));
        return Ui.Card(itens.ToArray());
    }
}

internal static class ViewExt
{
    /// <summary>Permite configurar um objeto inline (ex.: adicionar filhos em colunas da Grid).</summary>
    public static T Also<T>(this T obj, Action<T> acao) { acao(obj); return obj; }
}
