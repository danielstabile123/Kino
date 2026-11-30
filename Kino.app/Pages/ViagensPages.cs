using Kino.app.Models;
using Kino.app.Services;
using Kino.app.UI;

namespace Kino.app.Pages;

public static class ViagemCards
{
    public static View Card(Viagem v, bool admin, Func<Task> abrir)
    {
        var topo = new Grid { ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) } };
        topo.Add(Ui.Texto(v.Rota, 15, null, true), 0, 0);
        topo.Add(Ui.Chip(v.StatusTexto, Ui.CorStatus(v.Status)), 1, 0);

        var linhas = new List<IView>
        {
            topo,
            Ui.Discreto($"{v.Placa} · {v.Veiculo} · saída {Ui.Data(v.Inicio)} · chegada prev. {Ui.Data(v.PrevisaoChegada)}"),
        };
        if (v.KmRodados is not null) linhas.Add(Ui.Texto($"{Ui.Km(v.KmRodados)} rodados", 13, Ui.Primaria, true));
        else if (v.KmInicial is not null) linhas.Add(Ui.Texto($"Km inicial: {Ui.Km(v.KmInicial)}", 13));
        if (admin && v.Valor is not null)
            linhas.Add(Ui.Texto($"Frete {Ui.Moeda(v.Valor)} · {v.Cliente}" + (v.Pagamento?.Status == "Pago" ? " · recebido ✔" : ""), 13));
        if (v.AguardandoSync) linhas.Add(Ui.Texto("⏳ aguardando sincronização", 12, Ui.Ambar, true));

        var c = Ui.Card(linhas.ToArray());
        c.GestureRecognizers.Add(new TapGestureRecognizer { Command = new Command(async () => await abrir()) });
        return c;
    }
}

public class ViagensPage : KinoPage
{
    private int _filtro; // 0 ativas, 1 concluídas, 2 todas
    public ViagensPage() : base("Viagens") { }

    protected override async Task<IEnumerable<View>> Montar()
    {
        var admin = ApiClient.Instance.EhAdmin;
        var r = await ApiClient.Instance.GetAsync<List<Viagem>>("/trips");
        Origem(r);
        if (r.Data is null) return new[] { Erro(r.Erro) };
        SyncService.Instance.AplicarPendencias(r.Data);

        var filtro = new Picker { ItemsSource = new[] { "Abertas (agendadas e em andamento)", "Concluídas", "Todas" }, SelectedIndex = _filtro, TextColor = Ui.Primaria };
        filtro.SelectedIndexChanged += async (_, _) => { _filtro = filtro.SelectedIndex; await RecarregarAsync(); };

        var lista = r.Data.Where(v => _filtro switch
        {
            0 => v.Status is "Agendada" or "EmAndamento",
            1 => v.Status == "Concluida",
            _ => true,
        }).OrderBy(v => v.Status == "EmAndamento" ? 0 : v.Status == "Agendada" ? 1 : 2).ThenByDescending(v => v.Inicio).ToList();

        var views = new List<View> { Ui.Titulo("Viagens"), filtro };
        if (admin) views.Add(Ui.Botao("+ Nova viagem", () => Navigation.PushAsync(new NovaViagemPage())));
        if (lista.Count == 0) views.Add(Ui.Card(Ui.Discreto("Nenhuma viagem neste filtro.")));
        views.AddRange(lista.Select(v => ViagemCards.Card(v, admin, () => Navigation.PushAsync(new ViagemDetalhePage(v.Id)))));
        return views;
    }
}

/// <summary>Detalhe da viagem: abrir (km inicial), fechar (km final), lançar despesa, registrar recebimento.</summary>
public class ViagemDetalhePage : KinoPage
{
    private readonly int _id;
    private Viagem? _v;

    public ViagemDetalhePage(int id) : base("Viagem") => _id = id;

    protected override async Task<IEnumerable<View>> Montar()
    {
        var admin = ApiClient.Instance.EhAdmin;
        // A lista (já em cache) é a fonte offline do detalhe
        var r = await ApiClient.Instance.GetAsync<List<Viagem>>("/trips");
        Origem(r);
        _v = r.Data?.FirstOrDefault(x => x.Id == _id);
        if (_v is null) return new[] { Erro(r.Erro ?? "Viagem não encontrada.") };
        SyncService.Instance.AplicarPendencias(new[] { _v });
        var v = _v;

        var views = new List<View>
        {
            Ui.Titulo(v.Rota),
            Ui.Chip(v.StatusTexto, Ui.CorStatus(v.Status)),
        };
        if (v.AguardandoSync) views.Add(Ui.Texto("⏳ Há operações desta viagem aguardando sincronização.", 13, Ui.Ambar, true));

        var info = new List<IView>
        {
            Linha("Veículo", $"{v.Placa} · {v.Veiculo}"),
            Linha("Saída", Ui.Data(v.Inicio)),
            Linha("Previsão de chegada", Ui.Data(v.PrevisaoChegada)),
            Linha("Km inicial (hodômetro)", Ui.Km(v.KmInicial)),
            Linha("Km final (hodômetro)", Ui.Km(v.KmFinal)),
            Linha("Km rodados", Ui.Km(v.KmRodados)),
            Linha("Despesas lançadas", Ui.Moeda(v.Despesas)),
        };
        if (!string.IsNullOrEmpty(v.Local)) info.Add(Linha("Local de entrega", v.Local));
        if (admin)
        {
            info.Add(Linha("Cliente", v.Cliente ?? "—"));
            info.Add(Linha("Telefone", v.Telefone ?? "—"));
            info.Add(Linha("Valor do frete", Ui.Moeda(v.Valor)));
            info.Add(Linha("Recebimento", v.Pagamento is null ? "—" : v.Pagamento.Status == "Pago" ? $"Recebido em {Ui.Data(v.Pagamento.DataPagamento)}" : "Pendente"));
            if (v.Valor is not null && v.KmRodados is > 0)
                info.Add(Linha("Resultado da viagem", $"{Ui.Moeda(v.Valor - v.Despesas)}  ({Ui.Moeda((v.Valor - v.Despesas) / v.KmRodados)}/km)"));
        }
        views.Add(Ui.Card(info.ToArray()));

        // Ações conforme o status
        if (v.Status == "Agendada")
            views.Add(Ui.Botao("▶ Iniciar viagem (informar km inicial)", IniciarAsync));
        if (v.Status == "EmAndamento")
            views.Add(Ui.Botao("■ Encerrar viagem (informar km final)", EncerrarAsync, Ui.Verde));
        if (v.Status is "EmAndamento" or "Concluida" or "Agendada")
            views.Add(Ui.Botao("+ Lançar despesa (combustível, pedágio…)", () => Navigation.PushAsync(new DespesaViagemPage(v)), contorno: true));
        if (admin && v.Pagamento is { Status: "Pendente" })
            views.Add(Ui.Botao("Registrar recebimento do frete", ReceberAsync, Ui.Verde, contorno: true));

        if (r.Offline is false)
        {
            var desp = await ApiClient.Instance.GetAsync<List<Movimentacao>>($"/trips/{_id}/despesas");
            if (desp.Data is { Count: > 0 })
            {
                views.Add(Ui.Subtitulo("Despesas da viagem"));
                foreach (var m in desp.Data)
                    views.Add(Ui.Card(Ui.Texto($"{m.Categoria} · {Ui.Moeda(m.Valor)}", 14, null, true),
                                      Ui.Discreto($"{Ui.Data(m.DataVencimento)} · {m.FormaPagamento}")));
            }
        }
        return views;
    }

    private static View Linha(string rotulo, string valor)
    {
        var g = new Grid { ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) } };
        g.Add(Ui.Discreto(rotulo), 0, 0);
        g.Add(Ui.Texto(valor, 14, null, true), 1, 0);
        return g;
    }

    private async Task<int?> PedirKm(string titulo, string msg, int? sugestao)
    {
        var txt = await DisplayPromptAsync(titulo, msg, "Confirmar", "Cancelar", "Ex.: 120350", 7, Keyboard.Numeric, sugestao?.ToString() ?? "");
        if (txt is null) return null;
        if (int.TryParse(txt.Replace(".", "").Trim(), out var km) && km >= 0) return km;
        await Alerta("Valor inválido", "Digite somente números (km do hodômetro).");
        return null;
    }

    private async Task IniciarAsync()
    {
        var km = await PedirKm("Iniciar viagem", "Informe a quilometragem atual do hodômetro:", null);
        if (km is null) return;
        var (res, erro) = await SyncService.Instance.EnviarOuEnfileirarAsync(HttpMethod.Post, $"/trips/{_id}/iniciar",
            new { km }, $"Iniciar viagem {_v!.Rota} (km {km:N0})");
        await Informar(res, erro, "Viagem iniciada. Boa viagem!");
        await RecarregarAsync();
    }

    private async Task EncerrarAsync()
    {
        var km = await PedirKm("Encerrar viagem", $"Km inicial: {_v!.KmInicial:N0}\nInforme a quilometragem final do hodômetro:", _v.KmInicial);
        if (km is null) return;
        if (km < _v.KmInicial) { await Alerta("Km inválido", "O km final não pode ser menor que o km inicial."); return; }
        var ok = await DisplayAlertAsync("Confirmar", $"Encerrar com {km - _v.KmInicial:N0} km rodados?", "Encerrar", "Voltar");
        if (!ok) return;
        var (res, erro) = await SyncService.Instance.EnviarOuEnfileirarAsync(HttpMethod.Post, $"/trips/{_id}/encerrar",
            new { km }, $"Encerrar viagem {_v.Rota} (km {km:N0})");
        await Informar(res, erro, $"Viagem encerrada: {km - _v.KmInicial:N0} km rodados.");
        await RecarregarAsync();
    }

    private async Task ReceberAsync()
    {
        var r = await ApiClient.Instance.PostAsync<object>($"/trips/{_id}/pagamento", new { dataPagamento = DateTime.Today.ToString("yyyy-MM-dd") });
        await Alerta(r.Ok ? "Pronto" : "Erro", r.Ok ? "Recebimento registrado com a data de hoje." : r.Erro!);
        await RecarregarAsync();
    }
}

/// <summary>Despesa da viagem — funciona offline (vai para a fila com um clientRef).</summary>
public class DespesaViagemPage : ContentPage
{
    private readonly Viagem _v;
    private readonly Picker _cat = new() { Title = "Categoria" };
    private readonly Picker _forma = new() { Title = "Forma de pagamento" };
    private readonly Entry _valor = Ui.Entrada("0,00", Keyboard.Numeric);
    private readonly Entry _desc = Ui.Entrada("Opcional (ex.: Posto Graal km 450)");
    private readonly DatePicker _data = new() { Date = DateTime.Today, MaximumDate = DateTime.Today, Format = "dd/MM/yyyy" };
    private OpcoesDespesa? _op;

    public DespesaViagemPage(Viagem v)
    {
        _v = v;
        Title = "Nova despesa";
        BackgroundColor = Ui.Fundo;
        Content = new ScrollView
        {
            Content = new VerticalStackLayout
            {
                Padding = 16,
                Spacing = 12,
                Children =
                {
                    Ui.Titulo("Lançar despesa"),
                    Ui.Discreto($"{v.Rota} · {v.Placa}"),
                    Ui.Card(
                        Ui.Campo("Categoria", _cat),
                        Ui.Campo("Valor (R$)", _valor),
                        Ui.Campo("Forma de pagamento", _forma),
                        Ui.Campo("Data", _data),
                        Ui.Campo("Descrição", _desc)),
                    Ui.Botao("Salvar despesa", SalvarAsync),
                },
            },
        };
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        var r = await ApiClient.Instance.GetAsync<OpcoesDespesa>("/trips/opcoes-despesa");
        _op = r.Data;
        if (_op is null) { await DisplayAlertAsync("Erro", r.Erro ?? "Sem opções.", "OK"); return; }
        _cat.ItemsSource = _op.Categorias.Select(c => c.Nome).ToList();
        _forma.ItemsSource = _op.Formas.Select(c => c.Nome).ToList();
        _cat.SelectedIndex = Math.Max(0, _op.Categorias.FindIndex(c => c.Nome == "Combustível"));
        _forma.SelectedIndex = Math.Max(0, _op.Formas.FindIndex(c => c.Nome == "Cartão de débito"));
    }

    private async Task SalvarAsync()
    {
        if (_op is null || _cat.SelectedIndex < 0 || _forma.SelectedIndex < 0) return;
        if (!decimal.TryParse(_valor.Text?.Replace("R$", "").Trim(), System.Globalization.NumberStyles.Number, Ui.PtBr, out var valor) || valor <= 0)
        {
            await DisplayAlertAsync("Valor inválido", "Informe um valor maior que zero (ex.: 350,90).", "OK");
            return;
        }
        var cat = _op.Categorias[_cat.SelectedIndex];
        var corpo = new
        {
            categoriaId = cat.Id,
            formaPagamentoId = _op.Formas[_forma.SelectedIndex].Id,
            valor = Math.Round(valor, 2),
            descricao = string.IsNullOrWhiteSpace(_desc.Text) ? null : _desc.Text.Trim(),
            data = DateOnly.FromDateTime(_data.Date ?? DateTime.Today).ToString("yyyy-MM-dd"),
            clientRef = Guid.NewGuid().ToString(), // garante que o reenvio offline não duplica
        };
        var (res, erro) = await SyncService.Instance.EnviarOuEnfileirarAsync(HttpMethod.Post, $"/trips/{_v.Id}/despesas",
            corpo, $"Despesa {cat.Nome} {Ui.Moeda(valor)} ({_v.Placa})");
        if (res == ResultadoEnvio.Recusado) { await DisplayAlertAsync("Não foi possível salvar", erro, "OK"); return; }
        await DisplayAlertAsync(res == ResultadoEnvio.Enviado ? "Pronto" : "Salvo no aparelho",
            res == ResultadoEnvio.Enviado ? "Despesa lançada." : "Sem conexão: a despesa será enviada quando a internet voltar.", "OK");
        await Navigation.PopAsync();
    }
}

/// <summary>Cadastro de viagem (Admin): escolhe veículo e motorista; com valor, gera o frete a receber.</summary>
public class NovaViagemPage : ContentPage
{
    private readonly Picker _veiculo = new() { Title = "Veículo" };
    private readonly Picker _motorista = new() { Title = "Motorista" };
    private readonly Entry _oc = Ui.Entrada("Cidade"), _ouf = Ui.Entrada("UF"), _dc = Ui.Entrada("Cidade"), _duf = Ui.Entrada("UF");
    private readonly DatePicker _ini = new() { Date = DateTime.Today, Format = "dd/MM/yyyy" };
    private readonly DatePicker _prev = new() { Date = DateTime.Today.AddDays(1), Format = "dd/MM/yyyy" };
    private readonly Entry _cliente = Ui.Entrada("Nome do cliente"), _tel = Ui.Entrada("(00) 00000-0000", Keyboard.Telephone);
    private readonly Entry _local = Ui.Entrada("Endereço de entrega"), _valor = Ui.Entrada("0,00", Keyboard.Numeric);
    private List<Veiculo> _veiculos = new();
    private List<Opcao> _motoristas = new();

    public NovaViagemPage()
    {
        Title = "Nova viagem";
        BackgroundColor = Ui.Fundo;
        _ouf.MaxLength = _duf.MaxLength = 2;
        Content = new ScrollView
        {
            Content = new VerticalStackLayout
            {
                Padding = 16,
                Spacing = 12,
                Children =
                {
                    Ui.Titulo("Nova viagem"),
                    Ui.Card(Ui.Campo("Veículo", _veiculo), Ui.Campo("Motorista", _motorista)),
                    Ui.Card(Ui.Campo("Origem", Linha(_oc, _ouf)), Ui.Campo("Destino", Linha(_dc, _duf)),
                            Ui.Campo("Data de saída", _ini), Ui.Campo("Previsão de chegada", _prev)),
                    Ui.Card(Ui.Campo("Cliente", _cliente), Ui.Campo("Telefone", _tel), Ui.Campo("Local de entrega", _local),
                            Ui.Campo("Valor do frete (R$) — gera 'a receber' no financeiro", _valor)),
                    Ui.Botao("Salvar viagem", SalvarAsync),
                },
            },
        };
    }

    private static Grid Linha(Entry cidade, Entry uf)
    {
        var g = new Grid { ColumnSpacing = 8, ColumnDefinitions = { new(GridLength.Star), new(new GridLength(70)) } };
        g.Add(cidade, 0, 0);
        g.Add(uf, 1, 0);
        return g;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        var v = await ApiClient.Instance.GetAsync<List<Veiculo>>("/veiculos?ativos=true");
        var m = await ApiClient.Instance.GetAsync<List<Opcao>>("/usuarios/motoristas");
        _veiculos = v.Data ?? new();
        _motoristas = m.Data ?? new();
        _veiculo.ItemsSource = _veiculos.Select(x => $"{x.Placa} · {x.Modelo} ({x.HodometroKm:N0} km)").ToList();
        _motorista.ItemsSource = _motoristas.Select(x => x.Nome).ToList();
        if (_veiculos.Count > 0) _veiculo.SelectedIndex = 0;
        if (_motoristas.Count > 0) _motorista.SelectedIndex = 0;
    }

    private async Task SalvarAsync()
    {
        decimal? valor = null;
        if (!string.IsNullOrWhiteSpace(_valor.Text))
        {
            if (!decimal.TryParse(_valor.Text, System.Globalization.NumberStyles.Number, Ui.PtBr, out var x) || x <= 0)
            { await DisplayAlertAsync("Valor inválido", "Informe o valor do frete (ex.: 4500,00).", "OK"); return; }
            valor = x;
        }
        if (_veiculo.SelectedIndex < 0) { await DisplayAlertAsync("Veículo", "Cadastre/selecione um veículo.", "OK"); return; }
        var corpo = new
        {
            veiculoId = _veiculos[_veiculo.SelectedIndex].Id,
            motoristaId = _motorista.SelectedIndex >= 0 ? _motoristas[_motorista.SelectedIndex].Id : (int?)null,
            origemCidade = _oc.Text, origemUf = _ouf.Text, destinoCidade = _dc.Text, destinoUf = _duf.Text,
            inicio = (_ini.Date ?? DateTime.Today).ToString("yyyy-MM-dd"), previsaoChegada = (_prev.Date ?? DateTime.Today).ToString("yyyy-MM-dd"),
            cliente = _cliente.Text, telefone = _tel.Text, local = _local.Text, valor,
        };
        var r = await ApiClient.Instance.PostAsync<Viagem>("/trips", corpo);
        if (!r.Ok) { await DisplayAlertAsync("Não foi possível salvar", r.SemConexao ? "Cadastro de viagens exige conexão." : r.Erro, "OK"); return; }
        await DisplayAlertAsync("Pronto", "Viagem cadastrada e atribuída ao motorista.", "OK");
        await Navigation.PopAsync();
    }
}

/// <summary>Início do motorista: viagem atual, próximas e km do mês.</summary>
public class MotoristaHomePage : KinoPage
{
    public MotoristaHomePage() : base("Início") { }

    protected override async Task<IEnumerable<View>> Montar()
    {
        var u = ApiClient.Instance.Usuario!;
        var r = await ApiClient.Instance.GetAsync<List<Viagem>>("/trips");
        Origem(r);
        if (r.Data is null) return new[] { Erro(r.Erro) };
        SyncService.Instance.AplicarPendencias(r.Data);
        var hoje = DateOnly.FromDateTime(DateTime.Today);
        var mes = r.Data.Where(v => v.Status == "Concluida" && v.PrevisaoChegada.Month == hoje.Month && v.PrevisaoChegada.Year == hoje.Year).ToList();

        var views = new List<View>
        {
            Ui.Titulo($"Olá, {u.Nome.Split(' ')[0]}"),
            Ui.Discreto("Suas viagens e quilometragem."),
            Ui.Grade2(
                Ui.Kpi("Km rodados no mês", Ui.Km(mes.Sum(v => v.KmRodados ?? 0)), Ui.Primaria),
                Ui.Kpi("Viagens concluídas no mês", mes.Count.ToString(), Ui.Verde)),
        };
        var atual = r.Data.FirstOrDefault(v => v.Status == "EmAndamento");
        views.Add(Ui.Subtitulo("Viagem atual"));
        views.Add(atual is null ? Ui.Card(Ui.Discreto("Nenhuma viagem em andamento."))
                                : ViagemCards.Card(atual, false, () => Navigation.PushAsync(new ViagemDetalhePage(atual.Id))));
        var prox = r.Data.Where(v => v.Status == "Agendada").OrderBy(v => v.Inicio).ToList();
        views.Add(Ui.Subtitulo("Próximas viagens"));
        if (prox.Count == 0) views.Add(Ui.Card(Ui.Discreto("Nenhuma viagem agendada.")));
        views.AddRange(prox.Select(v => ViagemCards.Card(v, false, () => Navigation.PushAsync(new ViagemDetalhePage(v.Id)))));
        return views;
    }
}
