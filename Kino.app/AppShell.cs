using Kino.app.Pages;
using Kino.app.UI;

namespace Kino.app;

/// <summary>
/// Navegação: Shell com barra de abas (TabBar) + pilha de navegação (PushAsync) para detalhes/formulários.
/// O menu muda conforme o perfil (RBAC na interface; o backend também bloqueia com 403).
/// </summary>
public class AppShell : Shell
{
    public AppShell(string perfil)
    {
        Shell.SetBackgroundColor(this, Ui.Primaria);
        Shell.SetForegroundColor(this, Colors.White);
        Shell.SetTitleColor(this, Colors.White);
        Shell.SetTabBarBackgroundColor(this, Colors.White);
        Shell.SetTabBarForegroundColor(this, Ui.Primaria);
        Shell.SetTabBarTitleColor(this, Ui.Primaria);
        Shell.SetTabBarUnselectedColor(this, Ui.Cinza);

        var abas = new TabBar();
        if (perfil == "Admin")
        {
            abas.Items.Add(Aba("Painel", "▦", typeof(DashboardPage)));
            abas.Items.Add(Aba("Viagens", "➤", typeof(ViagensPage)));
            abas.Items.Add(Aba("Financeiro", "$", typeof(FinanceiroPage)));
            abas.Items.Add(Aba("Frota", "▣", typeof(FrotaPage)));
        }
        else
        {
            abas.Items.Add(Aba("Início", "⌂", typeof(MotoristaHomePage)));
            abas.Items.Add(Aba("Viagens", "➤", typeof(ViagensPage)));
        }
        abas.Items.Add(Aba("Perfil", "☺", typeof(PerfilPage)));
        Items.Add(abas);
    }

    private static ShellContent Aba(string titulo, string glifo, Type pagina) => new()
    {
        Title = titulo,
        Icon = new FontImageSource { Glyph = glifo, Size = 20, Color = Ui.Cinza },
        ContentTemplate = new DataTemplate(pagina),
    };
}
