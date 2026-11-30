using Kino.app.Services;
using Kino.app.UI;

namespace Kino.app.Pages;

/// <summary>Perfil: dados do usuário, servidor, status de sincronização offline e sair.</summary>
public class PerfilPage : KinoPage
{
    public PerfilPage() : base("Perfil") { }

    protected override async Task<IEnumerable<View>> Montar()
    {
        var u = ApiClient.Instance.Usuario!;
        var sync = SyncService.Instance;
        var online = await ApiClient.Instance.PingAsync();

        var views = new List<View>
        {
            Ui.Titulo(u.Nome),
            Ui.Card(
                Ui.Discreto("E-mail"), Ui.Texto(u.Email, 15),
                Ui.Discreto("Perfil de acesso"),
                Ui.Chip(u.Perfil == "Admin" ? "Administrador (gestor)" : "Motorista", Ui.Primaria),
                Ui.Discreto(u.Perfil == "Admin"
                    ? "Acesso total: painel, financeiro, frota e viagens."
                    : "Acesso às suas viagens: abrir/fechar com km e lançar despesas. Valores de frete e financeiro são restritos ao gestor.", 12)),

            Ui.Subtitulo("Conexão e sincronização"),
            Ui.Card(
                Ui.Texto(online ? "● Conectado ao servidor" : "● Sem conexão (modo offline)", 14, online ? Ui.Verde : Ui.Ambar, true),
                Ui.Discreto(ApiClient.Instance.BaseUrl, 12),
                Ui.Texto($"Operações aguardando envio: {sync.Pendentes}", 14),
                Ui.Discreto(sync.UltimaSincronizacao is null ? "Ainda não sincronizado nesta sessão."
                    : $"Última sincronização: {sync.UltimaSincronizacao:dd/MM HH:mm}", 12),
                Ui.Botao("Sincronizar agora", async () =>
                {
                    var n = await sync.SincronizarAsync();
                    await Alerta("Sincronização", sync.Pendentes == 0 ? $"Tudo em dia. {n} operação(ões) enviada(s)." : "Ainda sem conexão. Tentaremos de novo automaticamente.");
                    await RecarregarAsync();
                }, contorno: true)),
        };

        foreach (var item in sync.Itens)
        {
            var c = Ui.Card(
                Ui.Texto(item.Descricao, 14, null, true),
                Ui.Discreto($"Feito em {item.CriadoEm:dd/MM HH:mm} · {item.Tentativas} tentativa(s)", 12),
                item.Erro is null ? Ui.Chip("Aguardando", Ui.Ambar) : Ui.Texto($"Recusado pelo servidor: {item.Erro}", 13, Ui.Vermelho));
            if (item.Erro is not null)
                ((VerticalStackLayout)c.Content!).Children.Add(Ui.Botao("Descartar", async () =>
                {
                    if (await DisplayAlertAsync("Descartar", "Remover esta operação da fila?", "Descartar", "Cancelar"))
                    { await sync.DescartarAsync(item); await RecarregarAsync(); }
                }, Ui.Vermelho, contorno: true));
            views.Add(c);
        }

        views.Add(new BoxView { HeightRequest = 8, Color = Colors.Transparent });
        views.Add(Ui.Botao("Sair", async () =>
        {
            if (sync.Pendentes > 0 &&
                !await DisplayAlertAsync("Atenção", $"Há {sync.Pendentes} operação(ões) ainda não enviadas. Elas continuarão salvas no aparelho. Sair mesmo assim?", "Sair", "Cancelar"))
                return;
            ApiClient.Instance.Logout();
            App.IrPara(new LoginPage());
        }, Ui.Vermelho));
        views.Add(Ui.Discreto($"Kino v{AppInfo.Current.VersionString}", 11));
        return views;
    }
}
