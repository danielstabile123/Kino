using Kino.app.Services;
using Kino.app.UI;

namespace Kino.app.Pages;

/// <summary>
/// Página base: rolagem com "puxar para atualizar", faixa de modo offline e recarga ao aparecer.
/// As telas implementam <see cref="Montar"/> (constrói o conteúdo a partir dos dados da API).
/// </summary>
public abstract class KinoPage : ContentPage
{
    protected readonly VerticalStackLayout Corpo = new() { Padding = 16, Spacing = 12 };
    protected readonly Border Banner = Ui.BannerOffline();
    private readonly RefreshView _refresh;
    private bool _offline;
    private DateTime? _cacheDe;

    protected KinoPage(string titulo)
    {
        Title = titulo;
        BackgroundColor = Ui.Fundo;
        _refresh = new RefreshView { Content = new ScrollView { Content = Corpo }, RefreshColor = Ui.Primaria };
        _refresh.Refreshing += async (_, _) =>
        {
            await SyncService.Instance.SincronizarAsync();
            await RecarregarAsync();
            _refresh.IsRefreshing = false;
        };
        Content = _refresh;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        SyncService.Instance.Mudou += AtualizarBanner;
        await RecarregarAsync();
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        SyncService.Instance.Mudou -= AtualizarBanner;
    }

    /// <summary>Marca a origem dos dados (servidor ou cache local) para a faixa de offline.</summary>
    protected void Origem<T>(ApiResult<T> r)
    {
        if (r.Offline) { _offline = true; _cacheDe = r.CacheDe; }
    }

    public async Task RecarregarAsync()
    {
        _offline = false;
        _cacheDe = null;
        Corpo.Children.Clear();
        Corpo.Children.Add(Banner);
        Corpo.Children.Add(new ActivityIndicator { IsRunning = true, Color = Ui.Primaria, Margin = 30 });
        try
        {
            var filhos = await Montar();
            Corpo.Children.Clear();
            Corpo.Children.Add(Banner);
            foreach (var f in filhos) Corpo.Children.Add(f);
        }
        catch (Exception ex)
        {
            Corpo.Children.Clear();
            Corpo.Children.Add(Ui.Card(Ui.Texto("Não foi possível carregar.", 15, Ui.Vermelho, true), Ui.Discreto(ex.Message)));
        }
        AtualizarBanner();
    }

    private void AtualizarBanner() =>
        Ui.MostrarOffline(Banner, _offline, _cacheDe, SyncService.Instance.Pendentes);

    protected abstract Task<IEnumerable<View>> Montar();

    protected static View Erro(string? msg) =>
        Ui.Card(Ui.Texto("Não foi possível carregar", 15, Ui.Vermelho, true), Ui.Discreto(msg ?? ""));

    protected Task Alerta(string titulo, string msg) => DisplayAlertAsync(titulo, msg, "OK");

    /// <summary>Mensagem padrão após uma operação que pode ter ido para a fila offline.</summary>
    protected async Task Informar(ResultadoEnvio r, string? erro, string sucesso)
    {
        switch (r)
        {
            case ResultadoEnvio.Enviado: await Alerta("Pronto", sucesso); break;
            case ResultadoEnvio.Enfileirado:
                await Alerta("Salvo no aparelho", "Você está sem conexão. A operação foi guardada e será enviada automaticamente quando a internet voltar.");
                break;
            default: await Alerta("Não foi possível salvar", erro ?? "Erro."); break;
        }
    }
}
