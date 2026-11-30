using System.Globalization;
using Kino.app.Models;
using Kino.app.Services;
using Kino.app.UI;

namespace Kino.app.Pages;

/// <summary>Frota: veículos, hodômetro, alerta de revisão e custo por km.</summary>
public class FrotaPage : KinoPage
{
    public FrotaPage() : base("Frota") { }

    protected override async Task<IEnumerable<View>> Montar()
    {
        var r = await ApiClient.Instance.GetAsync<List<Veiculo>>("/veiculos");
        Origem(r);
        var views = new List<View>
        {
            Ui.Titulo("Frota"),
            Ui.Botao("+ Cadastrar veículo", () => Navigation.PushAsync(new VeiculoFormPage(null))),
        };
        if (r.Data is null) { views.Add(Erro(r.Erro)); return views; }
        foreach (var v in r.Data.OrderByDescending(v => v.Ativo).ThenBy(v => v.Placa))
        {
            var topo = new Grid { ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) } };
            topo.Add(Ui.Texto($"{v.Placa} · {v.Modelo}", 15, null, true), 0, 0);
            topo.Add(!v.Ativo ? Ui.Chip("Inativo", Ui.Cinza)
                    : v.RevisaoVencida ? Ui.Chip("Revisão vencida", Ui.Vermelho)
                    : v.RevisaoEmBreve ? Ui.Chip("Revisão em breve", Ui.Ambar)
                    : Ui.Chip("Em dia", Ui.Verde), 1, 0);
            var card = Ui.Card(topo,
                Ui.Discreto($"{v.Tipo}{(v.Ano is null ? "" : $" · {v.Ano}")}"),
                Ui.Texto($"Hodômetro: {Ui.Km(v.HodometroKm)}  ·  próxima revisão: {Ui.Km(v.ProximaRevisaoKm)}", 13),
                Ui.Texto($"Custo/km: {(v.CustoPorKm is null ? "—" : Ui.Moeda(v.CustoPorKm))}  ·  {Ui.Km(v.KmRodados)} rodados", 13, Ui.Primaria, true));
            card.GestureRecognizers.Add(new TapGestureRecognizer { Command = new Command(async () => await Navigation.PushAsync(new VeiculoPage(v.Id))) });
            views.Add(card);
        }
        return views;
    }
}

public class VeiculoPage : KinoPage
{
    private readonly int _id;
    private Veiculo? _v;
    public VeiculoPage(int id) : base("Veículo") => _id = id;

    protected override async Task<IEnumerable<View>> Montar()
    {
        var r = await ApiClient.Instance.GetAsync<Veiculo>($"/veiculos/{_id}");
        Origem(r);
        if (r.Data is null) return new[] { Erro(r.Erro) };
        var v = _v = r.Data;
        var m = await ApiClient.Instance.GetAsync<List<Manutencao>>($"/veiculos/{_id}/manutencoes");
        Origem(m);
        var faltam = v.ProximaRevisaoKm - v.HodometroKm;

        var views = new List<View>
        {
            Ui.Titulo($"{v.Placa}"),
            Ui.Discreto($"{v.Modelo} · {v.Tipo}{(v.Ano is null ? "" : $" · {v.Ano}")}"),
            Ui.Grade2(
                Ui.Kpi("Hodômetro", Ui.Km(v.HodometroKm), Ui.Primaria),
                Ui.Kpi("Próxima revisão", Ui.Km(v.ProximaRevisaoKm), v.RevisaoVencida ? Ui.Vermelho : v.RevisaoEmBreve ? Ui.Ambar : null,
                       faltam > 0 ? $"faltam {faltam:N0} km" : $"vencida há {-faltam:N0} km"),
                Ui.Kpi("Custo total pago", Ui.Moeda(v.CustoTotal), Ui.Vermelho),
                Ui.Kpi("Custo por km", v.CustoPorKm is null ? "—" : Ui.Moeda(v.CustoPorKm), null, $"{Ui.Km(v.KmRodados)} rodados")),
            Ui.Botao("+ Registrar manutenção", () => Navigation.PushAsync(new ManutencaoPage(v))),
            Ui.Botao("Editar veículo", () => Navigation.PushAsync(new VeiculoFormPage(v)), contorno: true),
            Ui.Subtitulo("Histórico de manutenções"),
        };
        if (m.Data is null || m.Data.Count == 0) views.Add(Ui.Card(Ui.Discreto("Nenhuma manutenção registrada.")));
        else foreach (var x in m.Data)
            views.Add(Ui.Card(
                Ui.Texto($"{x.Descricao}", 14, null, true),
                Ui.Chip(x.Tipo, x.Tipo == "Preventiva" ? Ui.Verde : Ui.Ambar),
                Ui.Discreto($"{Ui.Data(x.Data)} · {Ui.Km(x.Km)} · {Ui.Moeda(x.Valor)}")));
        return views;
    }
}

public class VeiculoFormPage : ContentPage
{
    private readonly Veiculo? _v;
    private readonly Entry _placa, _modelo, _tipo, _ano, _hod, _intervalo;
    private readonly Switch _ativo;

    public VeiculoFormPage(Veiculo? v)
    {
        _v = v;
        Title = v is null ? "Novo veículo" : "Editar veículo";
        BackgroundColor = Ui.Fundo;
        _placa = Ui.Entrada("ABC1D23", texto: v?.Placa);
        _placa.TextTransform = TextTransform.Uppercase;
        _placa.MaxLength = 8;
        _modelo = Ui.Entrada("Ex.: Volvo FH 540", texto: v?.Modelo);
        _tipo = Ui.Entrada("Caminhão", texto: v?.Tipo ?? "Caminhão");
        _ano = Ui.Entrada("2022", Keyboard.Numeric, v?.Ano?.ToString());
        _hod = Ui.Entrada("0", Keyboard.Numeric, v?.HodometroKm.ToString());
        _intervalo = Ui.Entrada("20000", Keyboard.Numeric, (v?.IntervaloRevisaoKm ?? 20000).ToString());
        _ativo = new Switch { IsToggled = v?.Ativo ?? true, OnColor = Ui.Verde };
        var ativoLinha = new Grid { ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) } };
        ativoLinha.Add(Ui.Texto("Veículo ativo", 14), 0, 0);
        ativoLinha.Add(_ativo, 1, 0);

        Content = new ScrollView
        {
            Content = new VerticalStackLayout
            {
                Padding = 16,
                Spacing = 12,
                Children =
                {
                    Ui.Titulo(Title),
                    Ui.Card(Ui.Campo("Placa", _placa), Ui.Campo("Modelo", _modelo), Ui.Campo("Tipo", _tipo), Ui.Campo("Ano", _ano),
                            Ui.Campo("Hodômetro atual (km)", _hod), Ui.Campo("Intervalo de revisão (km)", _intervalo), ativoLinha),
                    Ui.Botao("Salvar", SalvarAsync),
                },
            },
        };
    }

    private async Task SalvarAsync()
    {
        int? Num(Entry e) => int.TryParse(e.Text?.Replace(".", ""), out var n) ? n : null;
        var corpo = new
        {
            placa = _placa.Text?.ToUpperInvariant(), modelo = _modelo.Text, tipo = _tipo.Text, ano = Num(_ano),
            hodometroKm = Num(_hod), intervaloRevisaoKm = Num(_intervalo), ativo = _ativo.IsToggled,
        };
        var r = _v is null
            ? await ApiClient.Instance.PostAsync<Veiculo>("/veiculos", corpo)
            : await ApiClient.Instance.SendAsync<Veiculo>(HttpMethod.Put, $"/veiculos/{_v.Id}", corpo);
        if (!r.Ok) { await DisplayAlertAsync("Não foi possível salvar", r.Erro, "OK"); return; }
        await DisplayAlertAsync("Pronto", "Veículo salvo.", "OK");
        await Navigation.PopAsync();
    }
}

public class ManutencaoPage : ContentPage
{
    private readonly Veiculo _v;
    private readonly Picker _tipo = new() { ItemsSource = new[] { "Preventiva", "Corretiva" }, SelectedIndex = 0 };
    private readonly Entry _desc = Ui.Entrada("Ex.: Troca de óleo e filtros");
    private readonly Entry _km, _valor = Ui.Entrada("0,00", Keyboard.Numeric);
    private readonly DatePicker _data = new() { Date = DateTime.Today, MaximumDate = DateTime.Today, Format = "dd/MM/yyyy" };
    private readonly Switch _pago = new() { IsToggled = true, OnColor = Ui.Verde };

    public ManutencaoPage(Veiculo v)
    {
        _v = v;
        Title = "Manutenção";
        BackgroundColor = Ui.Fundo;
        _km = Ui.Entrada("km", Keyboard.Numeric, v.HodometroKm.ToString());
        var pagoLinha = new Grid { ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) } };
        pagoLinha.Add(Ui.Texto("Já foi paga", 14), 0, 0);
        pagoLinha.Add(_pago, 1, 0);
        Content = new ScrollView
        {
            Content = new VerticalStackLayout
            {
                Padding = 16,
                Spacing = 12,
                Children =
                {
                    Ui.Titulo("Registrar manutenção"),
                    Ui.Discreto($"{v.Placa} · {v.Modelo} · hodômetro {Ui.Km(v.HodometroKm)}"),
                    Ui.Card(Ui.Campo("Tipo", _tipo), Ui.Campo("Descrição do serviço", _desc), Ui.Campo("Data", _data),
                            Ui.Campo("Km no hodômetro", _km), Ui.Campo("Valor (R$)", _valor), pagoLinha),
                    Ui.Discreto("O valor entra automaticamente no financeiro (categoria Manutenção) e no custo por km do veículo."),
                    Ui.Botao("Salvar manutenção", SalvarAsync),
                },
            },
        };
    }

    private async Task SalvarAsync()
    {
        decimal.TryParse(_valor.Text, NumberStyles.Number, Ui.PtBr, out var valor);
        int.TryParse(_km.Text?.Replace(".", ""), out var km);
        var r = await ApiClient.Instance.PostAsync<Manutencao>($"/veiculos/{_v.Id}/manutencoes", new
        {
            data = (_data.Date ?? DateTime.Today).ToString("yyyy-MM-dd"),
            tipo = _tipo.SelectedIndex == 0 ? "Preventiva" : "Corretiva",
            descricao = _desc.Text,
            km,
            valor,
            pago = _pago.IsToggled,
        });
        if (!r.Ok) { await DisplayAlertAsync("Não foi possível salvar", r.Erro, "OK"); return; }
        await DisplayAlertAsync("Pronto", "Manutenção registrada e lançada no financeiro.", "OK");
        await Navigation.PopAsync();
    }
}
