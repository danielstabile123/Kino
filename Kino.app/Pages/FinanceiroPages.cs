using System.Globalization;
using Kino.app.Models;
using Kino.app.Services;
using Kino.app.UI;

namespace Kino.app.Pages;


/// <summary>Caixa: saldo, projeção, lançamentos (pagar/receber) e acesso a dívidas.</summary>
public class FinanceiroPage : KinoPage
{
    private int _filtro; // 0 pendentes, 1 pagos, 2 todos
    private int _tipo;   // 0 todos, 1 entradas, 2 saídas

    public FinanceiroPage() : base("Financeiro") { }

    protected override async Task<IEnumerable<View>> Montar()
    {
        var saldo = await ApiClient.Instance.GetAsync<SaldoResp>("/balance");
        Origem(saldo);
        var hoje = DateTime.Today;
        var status = _filtro switch { 0 => "&status=Pendente", 1 => "&status=Pago", _ => "" };
        var tipo = _tipo switch { 1 => "&tipo=Entrada", 2 => "&tipo=Saida", _ => "" };
        // pendentes: até 60 dias à frente; pagos: últimos 60 dias
        var de = _filtro == 0 ? hoje.AddYears(-1) : hoje.AddDays(-60);
        var ate = _filtro == 0 ? hoje.AddDays(60) : hoje;
        var movs = await ApiClient.Instance.GetAsync<List<Movimentacao>>($"/transactions?de={de:yyyy-MM-dd}&ate={ate:yyyy-MM-dd}{status}{tipo}");
        Origem(movs);

        var views = new List<View>
        {
            Ui.Titulo("Financeiro"),
            Ui.Card(Ui.Discreto("Saldo atual (entradas pagas − saídas pagas)"),
                    new Label { Text = Ui.Moeda(saldo.Data?.SaldoAtual), FontSize = 30, FontAttributes = FontAttributes.Bold,
                                TextColor = (saldo.Data?.SaldoAtual ?? 0) >= 0 ? Ui.Primaria : Ui.Vermelho }),
        };

        var botoes = new Grid { ColumnSpacing = 10, ColumnDefinitions = { new(GridLength.Star), new(GridLength.Star) } };
        botoes.Add(Ui.Botao("+ Lançamento", () => Navigation.PushAsync(new NovoLancamentoPage())), 0, 0);
        botoes.Add(Ui.Botao("Dívidas", () => Navigation.PushAsync(new DividasPage()), contorno: true), 1, 0);
        views.Add(botoes);

        var fStatus = new Picker { ItemsSource = new[] { "A pagar / a receber", "Pagos (últimos 60 dias)", "Todos" }, SelectedIndex = _filtro, TextColor = Ui.Primaria };
        fStatus.SelectedIndexChanged += async (_, _) => { _filtro = fStatus.SelectedIndex; await RecarregarAsync(); };
        var fTipo = new Picker { ItemsSource = new[] { "Entradas e saídas", "Só entradas", "Só saídas" }, SelectedIndex = _tipo, TextColor = Ui.Primaria };
        fTipo.SelectedIndexChanged += async (_, _) => { _tipo = fTipo.SelectedIndex; await RecarregarAsync(); };
        var filtros = new Grid { ColumnSpacing = 10, ColumnDefinitions = { new(GridLength.Star), new(GridLength.Star) } };
        filtros.Add(fStatus, 0, 0);
        filtros.Add(fTipo, 1, 0);
        views.Add(Ui.Subtitulo("Lançamentos"));
        views.Add(filtros);

        if (movs.Data is null) { views.Add(Erro(movs.Erro)); return views; }
        var lista = _filtro == 1 ? movs.Data.OrderByDescending(m => m.DataPagamento).ToList() : movs.Data;
        if (lista.Count == 0) views.Add(Ui.Card(Ui.Discreto("Nenhum lançamento neste filtro.")));
        foreach (var m in lista.Take(80)) views.Add(CardMov(m));
        return views;
    }

    private View CardMov(Movimentacao m)
    {
        var entrada = m.Tipo == "Entrada";
        var vencido = m.Status == "Pendente" && m.DataVencimento < DateOnly.FromDateTime(DateTime.Today);
        var topo = new Grid { ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) } };
        topo.Add(Ui.Texto(m.Descricao, 14, null, true), 0, 0);
        topo.Add(Ui.Texto((entrada ? "+ " : "− ") + Ui.Moeda(m.Valor), 14, entrada ? Ui.Verde : Ui.Vermelho, true), 1, 0);
        var info = m.Status == "Pago"
            ? $"{m.Categoria} · pago em {Ui.Data(m.DataPagamento)} · {m.FormaPagamento}"
            : $"{m.Categoria} · vence {Ui.Data(m.DataVencimento)} · {m.FormaPagamento}";
        var card = Ui.Card(topo, Ui.Discreto(info), Ui.Chip(vencido ? "Vencido" : m.Status, vencido ? Ui.Vermelho : Ui.CorStatus(m.Status)));
        if (m.Status == "Pendente")
            card.GestureRecognizers.Add(new TapGestureRecognizer { Command = new Command(async () => await PagarAsync(m)) });
        return card;
    }

    private async Task PagarAsync(Movimentacao m)
    {
        var acao = m.Tipo == "Entrada" ? "recebido" : "pago";
        if (!await DisplayAlertAsync("Baixar lançamento", $"Marcar \"{m.Descricao}\" ({Ui.Moeda(m.Valor)}) como {acao} hoje?", "Confirmar", "Cancelar")) return;
        var (res, erro) = await SyncService.Instance.EnviarOuEnfileirarAsync(HttpMethod.Post, $"/transactions/{m.Id}/pagar",
            new { dataPagamento = DateTime.Today.ToString("yyyy-MM-dd") }, $"Baixa: {m.Descricao}");
        await Informar(res, erro, $"Lançamento marcado como {acao}.");
        await RecarregarAsync();
    }
}

/// <summary>Novo lançamento (entrada ou saída). Funciona offline (clientRef).</summary>
public class NovoLancamentoPage : ContentPage
{
    private readonly Picker _tipo = new() { ItemsSource = new[] { "Saída (despesa)", "Entrada (receita)" }, SelectedIndex = 0 };
    private readonly Picker _cat = new() { Title = "Categoria" };
    private readonly Picker _forma = new() { Title = "Forma de pagamento" };
    private readonly Picker _veiculo = new() { Title = "(opcional)" };
    private readonly Entry _valor = Ui.Entrada("0,00", Keyboard.Numeric);
    private readonly Entry _desc = Ui.Entrada("Ex.: Seguro do caminhão");
    private readonly DatePicker _venc = new() { Date = DateTime.Today, Format = "dd/MM/yyyy" };
    private readonly Switch _pago = new() { IsToggled = true, OnColor = Ui.Verde };
    private List<Categoria> _cats = new();
    private List<Opcao> _formas = new();
    private List<Veiculo> _veiculos = new();

    public record Categoria(int Id, string Nome, string Tipo, bool Ativo);

    public NovoLancamentoPage()
    {
        Title = "Novo lançamento";
        BackgroundColor = Ui.Fundo;
        _tipo.SelectedIndexChanged += (_, _) => FiltrarCategorias();
        var pagoLinha = new Grid { ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) } };
        pagoLinha.Add(Ui.Texto("Já foi pago/recebido (na data acima)", 14), 0, 0);
        pagoLinha.Add(_pago, 1, 0);
        Content = new ScrollView
        {
            Content = new VerticalStackLayout
            {
                Padding = 16,
                Spacing = 12,
                Children =
                {
                    Ui.Titulo("Novo lançamento"),
                    Ui.Card(Ui.Campo("Tipo", _tipo), Ui.Campo("Descrição", _desc), Ui.Campo("Valor (R$)", _valor),
                            Ui.Campo("Categoria", _cat), Ui.Campo("Forma de pagamento", _forma),
                            Ui.Campo("Data (vencimento)", _venc), pagoLinha,
                            Ui.Campo("Veículo (para custo por km)", _veiculo)),
                    Ui.Botao("Salvar", SalvarAsync),
                },
            },
        };
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        _cats = (await ApiClient.Instance.GetAsync<List<Categoria>>("/categorias?ativas=true")).Data ?? new();
        _formas = (await ApiClient.Instance.GetAsync<List<Opcao>>("/formas-pagamento?ativas=true")).Data ?? new();
        _veiculos = (await ApiClient.Instance.GetAsync<List<Veiculo>>("/veiculos?ativos=true")).Data ?? new();
        _forma.ItemsSource = _formas.Select(f => f.Nome).ToList();
        _forma.SelectedIndex = Math.Max(0, _formas.FindIndex(f => f.Nome == "PIX"));
        _veiculo.ItemsSource = new[] { "Nenhum" }.Concat(_veiculos.Select(v => $"{v.Placa} · {v.Modelo}")).ToList();
        _veiculo.SelectedIndex = 0;
        FiltrarCategorias();
    }

    private List<Categoria> CatsDoTipo => _cats.Where(c => c.Tipo == (_tipo.SelectedIndex == 0 ? "Saida" : "Entrada")).ToList();

    private void FiltrarCategorias()
    {
        _cat.ItemsSource = CatsDoTipo.Select(c => c.Nome).ToList();
        _cat.SelectedIndex = CatsDoTipo.Count > 0 ? 0 : -1;
    }

    private async Task SalvarAsync()
    {
        if (!decimal.TryParse(_valor.Text, NumberStyles.Number, Ui.PtBr, out var valor) || valor <= 0)
        { await DisplayAlertAsync("Valor inválido", "Informe um valor maior que zero (ex.: 1250,00).", "OK"); return; }
        if (_cat.SelectedIndex < 0 || _forma.SelectedIndex < 0)
        { await DisplayAlertAsync("Campos obrigatórios", "Selecione categoria e forma de pagamento.", "OK"); return; }
        var data = (_venc.Date ?? DateTime.Today).ToString("yyyy-MM-dd");
        var corpo = new
        {
            tipo = _tipo.SelectedIndex == 0 ? "Saida" : "Entrada",
            valor = Math.Round(valor, 2),
            descricao = _desc.Text?.Trim(),
            categoriaId = CatsDoTipo[_cat.SelectedIndex].Id,
            formaPagamentoId = _formas[_forma.SelectedIndex].Id,
            dataVencimento = data,
            status = _pago.IsToggled ? "Pago" : "Pendente",
            dataPagamento = _pago.IsToggled ? data : null,
            veiculoId = _veiculo.SelectedIndex > 0 ? _veiculos[_veiculo.SelectedIndex - 1].Id : (int?)null,
            clientRef = Guid.NewGuid().ToString(),
        };
        var (res, erro) = await SyncService.Instance.EnviarOuEnfileirarAsync(HttpMethod.Post, "/transactions", corpo,
            $"Lançamento: {corpo.descricao} {Ui.Moeda(valor)}");
        if (res == ResultadoEnvio.Recusado) { await DisplayAlertAsync("Não foi possível salvar", erro, "OK"); return; }
        await DisplayAlertAsync(res == ResultadoEnvio.Enviado ? "Pronto" : "Salvo no aparelho",
            res == ResultadoEnvio.Enviado ? "Lançamento registrado." : "Sem conexão: será enviado quando a internet voltar.", "OK");
        await Navigation.PopAsync();
    }
}

public class DividasPage : KinoPage
{
    public DividasPage() : base("Dívidas") { }

    protected override async Task<IEnumerable<View>> Montar()
    {
        var r = await ApiClient.Instance.GetAsync<List<Divida>>("/debts");
        Origem(r);
        var views = new List<View>
        {
            Ui.Titulo("Dívidas e financiamentos"),
            Ui.Botao("+ Nova dívida (gera parcelas)", () => Navigation.PushAsync(new NovaDividaPage())),
        };
        if (r.Data is null) { views.Add(Erro(r.Erro)); return views; }
        if (r.Data.Count == 0) views.Add(Ui.Card(Ui.Discreto("Nenhuma dívida cadastrada.")));
        foreach (var d in r.Data)
        {
            var pagas = d.ParcelasPagas ?? 0;
            var pct = d.QtdParcelas > 0 ? pagas * 100m / d.QtdParcelas : 0;
            var restante = (d.ParcelasPendentes ?? 0) * d.ValorParcela;
            views.Add(Ui.Card(
                Ui.Texto(d.Descricao, 15, null, true),
                Ui.Discreto($"{d.QtdParcelas}× {Ui.Moeda(d.ValorParcela)} · total {Ui.Moeda(d.TotalParcelas)}"),
                Ui.BarraProporcional(pct, Ui.Verde, 10),
                Ui.Texto($"{pagas} de {d.QtdParcelas} parcelas pagas · falta {Ui.Moeda(restante)}", 13),
                Ui.Discreto($"Quitação antecipada: {Ui.Moeda(d.ValorQuitacaoAntecipada)}" +
                            (restante > d.ValorQuitacaoAntecipada ? $" (economia de {Ui.Moeda(restante - d.ValorQuitacaoAntecipada)})" : ""))));
        }
        return views;
    }
}

public class NovaDividaPage : ContentPage
{
    private readonly Entry _desc = Ui.Entrada("Ex.: Financiamento caminhão");
    private readonly Entry _parcela = Ui.Entrada("0,00", Keyboard.Numeric);
    private readonly Entry _qtd = Ui.Entrada("12", Keyboard.Numeric);
    private readonly Entry _quit = Ui.Entrada("0,00", Keyboard.Numeric);
    private readonly DatePicker _venc = new() { Date = DateTime.Today.AddMonths(1), Format = "dd/MM/yyyy" };

    public NovaDividaPage()
    {
        Title = "Nova dívida";
        BackgroundColor = Ui.Fundo;
        Content = new ScrollView
        {
            Content = new VerticalStackLayout
            {
                Padding = 16,
                Spacing = 12,
                Children =
                {
                    Ui.Titulo("Nova dívida"),
                    Ui.Discreto("Ao salvar, o Kino gera automaticamente uma saída pendente por parcela (mensal). Se algo falhar, nada é gravado."),
                    Ui.Card(Ui.Campo("Descrição", _desc), Ui.Campo("Valor da parcela (R$)", _parcela),
                            Ui.Campo("Quantidade de parcelas", _qtd), Ui.Campo("Vencimento da 1ª parcela", _venc),
                            Ui.Campo("Valor para quitação antecipada (R$)", _quit)),
                    Ui.Botao("Salvar e gerar parcelas", SalvarAsync),
                },
            },
        };
    }

    private async Task SalvarAsync()
    {
        decimal.TryParse(_parcela.Text, NumberStyles.Number, Ui.PtBr, out var parcela);
        decimal.TryParse(_quit.Text, NumberStyles.Number, Ui.PtBr, out var quit);
        int.TryParse(_qtd.Text, out var qtd);
        var r = await ApiClient.Instance.PostAsync<Divida>("/debts", new
        {
            descricao = _desc.Text,
            valorParcela = parcela,
            qtdParcelas = qtd,
            primeiroVencimento = (_venc.Date ?? DateTime.Today).ToString("yyyy-MM-dd"),
            valorQuitacaoAntecipada = quit,
        });
        if (!r.Ok) { await DisplayAlertAsync("Não foi possível salvar", r.Erro, "OK"); return; }
        await DisplayAlertAsync("Pronto", $"Dívida criada com {qtd} parcelas.", "OK");
        await Navigation.PopAsync();
    }
}
