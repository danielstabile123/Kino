using Kino.app.Services;
using Kino.app.UI;

namespace Kino.app.Pages;

/// <summary>Tela inicial: restaura a sessão salva (funciona sem internet) ou abre o login.</summary>
public class InicioPage : ContentPage
{
    public InicioPage()
    {
        BackgroundColor = Ui.Primaria;
        Content = new VerticalStackLayout
        {
            VerticalOptions = LayoutOptions.Center,
            Spacing = 16,
            Children =
            {
                new Label { Text = "kino", FontSize = 52, FontAttributes = FontAttributes.Bold, TextColor = Colors.White, HorizontalOptions = LayoutOptions.Center },
                new ActivityIndicator { IsRunning = true, Color = Colors.White },
            },
        };
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (await ApiClient.Instance.RestaurarSessaoAsync())
        {
            await SyncService.Instance.IniciarAsync();
            App.IrPara(new AppShell(ApiClient.Instance.Usuario!.Perfil));
        }
        else App.IrPara(new LoginPage());
    }
}

public class LoginPage : ContentPage
{
    private readonly Entry _email = Ui.Entrada("E-mail", Keyboard.Email);
    private readonly Entry _senha = new() { Placeholder = "Senha", IsPassword = true, FontSize = 16 };
    private readonly Entry _url = Ui.Entrada("http://192.168.0.10:5000", Keyboard.Url, ApiClient.Instance.BaseUrl);
    private readonly Label _erro = new() { TextColor = Ui.Vermelho, IsVisible = false };
    private readonly ActivityIndicator _carregando = new() { IsRunning = false, IsVisible = false, Color = Ui.Primaria };

    public LoginPage(string? aviso = null)
    {
        BackgroundColor = Colors.White;
        _senha.Completed += async (_, _) => await EntrarAsync();
        _email.Text = Preferences.Get("ultimo_email", "");

        var servidor = new VerticalStackLayout
        {
            IsVisible = false,
            Spacing = 6,
            Children =
            {
                Ui.Campo("Endereço do servidor (API)", _url),
                Ui.Discreto("Emulador: http://10.0.2.2:5000 · Celular na mesma rede Wi-Fi: http://IP-DO-COMPUTADOR:5000", 11),
                Ui.Botao("Testar conexão", TestarAsync, contorno: true),
            },
        };
        var mostrar = new Label
        {
            Text = "⚙ Configurar servidor",
            TextColor = Ui.Primaria,
            FontSize = 13,
            HorizontalOptions = LayoutOptions.Center,
            Margin = new Thickness(0, 12, 0, 0),
        };
        mostrar.GestureRecognizers.Add(new TapGestureRecognizer { Command = new Command(() => servidor.IsVisible = !servidor.IsVisible) });

        Content = new ScrollView
        {
            Content = new VerticalStackLayout
            {
                Padding = new Thickness(28, 70, 28, 28),
                Spacing = 14,
                Children =
                {
                    new Label { Text = "kino", FontSize = 52, FontAttributes = FontAttributes.Bold, TextColor = Ui.Primaria },
                    Ui.Discreto("Gestão Financeira e Logística", 15),
                    new BoxView { HeightRequest = 18, Color = Colors.Transparent },
                    Ui.Campo("E-mail", _email),
                    Ui.Campo("Senha", _senha),
                    _erro,
                    Ui.Botao("Entrar", EntrarAsync),
                    _carregando,
                    mostrar,
                    servidor,
                },
            },
        };
        if (aviso is not null) Mostrar(aviso);
    }

    private async Task TestarAsync()
    {
        ApiClient.Instance.BaseUrl = _url.Text ?? "";
        var ok = await ApiClient.Instance.PingAsync();
        await DisplayAlertAsync("Servidor", ok ? "Conexão OK ✔" : $"Não foi possível acessar {ApiClient.Instance.BaseUrl}.", "OK");
    }

    private async Task EntrarAsync()
    {
        _erro.IsVisible = false;
        if (string.IsNullOrWhiteSpace(_email.Text) || string.IsNullOrEmpty(_senha.Text))
        {
            Mostrar("Informe e-mail e senha.");
            return;
        }
        if (!string.IsNullOrWhiteSpace(_url.Text) && _url.Text.Trim().TrimEnd('/') != ApiClient.Instance.BaseUrl)
            ApiClient.Instance.BaseUrl = _url.Text;

        _carregando.IsVisible = _carregando.IsRunning = true;
        var erro = await ApiClient.Instance.LoginAsync(_email.Text.Trim(), _senha.Text);
        _carregando.IsVisible = _carregando.IsRunning = false;

        if (erro is not null)
        {
            Mostrar(erro == "Sem conexão com o servidor."
                ? "Sem conexão com o servidor. O primeiro login precisa de internet; depois o app funciona offline."
                : erro);
            return;
        }
        Preferences.Set("ultimo_email", _email.Text.Trim());
        await SyncService.Instance.IniciarAsync();
        App.IrPara(new AppShell(ApiClient.Instance.Usuario!.Perfil));
    }

    private void Mostrar(string msg) { _erro.Text = msg; _erro.IsVisible = true; }
}
