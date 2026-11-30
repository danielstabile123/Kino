using Kino.app.Pages;
using Kino.app.Services;

namespace Kino.app;

public partial class App : Application
{
    public App()
    {
        InitializeComponent();
        UserAppTheme = AppTheme.Light;
        // 401 (token expirado): volta para o login
        ApiClient.Instance.SessaoExpirada += () =>
        {
            if (Windows.Count > 0 && Windows[0].Page is not LoginPage)
            {
                ApiClient.Instance.Logout();
                Windows[0].Page = new LoginPage("Sua sessão expirou. Entre novamente.");
            }
        };
    }

    protected override Window CreateWindow(IActivationState? activationState) => new(new InicioPage());

    protected override async void OnResume()
    {
        base.OnResume();
        await SyncService.Instance.SincronizarAsync();
    }

    /// <summary>Troca a página raiz conforme a sessão.</summary>
    public static void IrPara(Page p) => Current!.Windows[0].Page = p;
}
