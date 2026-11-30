using System.Text.Json;
using System.Text.RegularExpressions;

namespace Kino.app.Services;

/// <summary>Operação feita sem internet, aguardando envio.</summary>
public class OutboxItem
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Metodo { get; set; } = "POST";
    public string Rota { get; set; } = "";
    public string? Corpo { get; set; }
    public string Descricao { get; set; } = "";
    public DateTime CriadoEm { get; set; } = DateTime.Now;
    public int Tentativas { get; set; }
    /// <summary>O servidor recusou (ex.: validação). Fica na lista para o usuário ver e descartar.</summary>
    public string? Erro { get; set; }
}

public enum ResultadoEnvio { Enviado, Enfileirado, Recusado }

/// <summary>
/// Sincronização offline-first (padrão "Outbox"):
/// 1. Operações de campo (abrir/fechar viagem, despesas, lançamentos) tentam ir direto para a API;
/// 2. Sem conexão, vão para uma fila persistida no celular (outbox.json), na ordem em que foram feitas;
/// 3. Quando a conexão volta (evento do sistema, abertura do app, timer de 30 s ou botão "Sincronizar"),
///    a fila é enviada em ordem (FIFO). Cada lançamento leva um clientRef (GUID) e os endpoints de km são
///    idempotentes, então um reenvio nunca duplica dados no servidor.
/// 4. Se o servidor recusar (4xx), o item fica marcado com o erro para o usuário corrigir/descartar.
/// Conflitos: o servidor é a fonte da verdade (valida hodômetro, status da viagem etc.).
/// </summary>
public class SyncService
{
    public static SyncService Instance { get; } = new();

    private readonly SemaphoreSlim _lock = new(1, 1);
    private List<OutboxItem> _fila = new();
    private bool _carregado;
    private IDispatcherTimer? _timer;

    public event Action? Mudou;

    public IReadOnlyList<OutboxItem> Itens => _fila;
    public int Pendentes => _fila.Count(i => i.Erro is null);
    public int ComErro => _fila.Count(i => i.Erro is not null);
    public DateTime? UltimaSincronizacao { get; private set; }

    public async Task IniciarAsync()
    {
        await CarregarAsync();
        Connectivity.Current.ConnectivityChanged -= OnConectividade;
        Connectivity.Current.ConnectivityChanged += OnConectividade;
        if (_timer is null && Application.Current?.Dispatcher is { } d)
        {
            _timer = d.CreateTimer();
            _timer.Interval = TimeSpan.FromSeconds(30);
            _timer.Tick += async (_, _) => { if (Pendentes > 0) await SincronizarAsync(); };
            _timer.Start();
        }
        _ = SincronizarAsync();
    }

    private async void OnConectividade(object? s, ConnectivityChangedEventArgs e)
    {
        if (e.NetworkAccess == NetworkAccess.Internet) await SincronizarAsync();
    }

    private async Task CarregarAsync()
    {
        if (_carregado) return;
        var json = await LocalStore.LerOutboxAsync();
        _fila = json is null ? new() : JsonSerializer.Deserialize<List<OutboxItem>>(json, ApiClient.Json) ?? new();
        _carregado = true;
    }

    private Task SalvarAsync() => LocalStore.SalvarOutboxAsync(JsonSerializer.Serialize(_fila, ApiClient.Json));

    private void Notificar() => MainThread.BeginInvokeOnMainThread(() => Mudou?.Invoke());

    /// <summary>Envia agora se possível; se não houver conexão, guarda na fila. Mantém a ordem das operações.</summary>
    public async Task<(ResultadoEnvio Resultado, string? Erro)> EnviarOuEnfileirarAsync(
        HttpMethod metodo, string rota, object corpo, string descricao)
    {
        await CarregarAsync();
        var json = JsonSerializer.Serialize(corpo, ApiClient.Json);

        // Se já existe fila, tenta esvaziá-la antes, para não inverter a ordem (ex.: "encerrar" antes de "iniciar").
        if (Pendentes > 0) await SincronizarAsync();

        if (Pendentes == 0)
        {
            var r = await ApiClient.Instance.SendRawAsync(metodo, rota, json);
            if (r.Erro is null) return (ResultadoEnvio.Enviado, null);
            if (r.Status != 0) return (ResultadoEnvio.Recusado, r.Erro);
        }

        await _lock.WaitAsync();
        try
        {
            _fila.Add(new OutboxItem { Metodo = metodo.Method, Rota = rota, Corpo = json, Descricao = descricao });
            await SalvarAsync();
        }
        finally { _lock.Release(); }
        Notificar();
        return (ResultadoEnvio.Enfileirado, null);
    }

    /// <summary>Envia a fila em ordem. Para no primeiro erro de rede (tenta de novo mais tarde).</summary>
    public async Task<int> SincronizarAsync()
    {
        await CarregarAsync();
        if (!await _lock.WaitAsync(0)) return 0; // já sincronizando
        int enviados = 0;
        try
        {
            foreach (var item in _fila.Where(i => i.Erro is null).ToList())
            {
                item.Tentativas++;
                var r = await ApiClient.Instance.SendRawAsync(new HttpMethod(item.Metodo), item.Rota, item.Corpo);
                if (r.Erro is null) { _fila.Remove(item); enviados++; }
                else if (r.Status == 0 || r.Status == 401 || r.Status >= 500) break; // sem rede / sessão / servidor: tenta depois
                else item.Erro = r.Erro;                                              // recusado pela validação
                await SalvarAsync();
            }
            if (enviados > 0 || Pendentes == 0) UltimaSincronizacao = DateTime.Now;
        }
        finally { _lock.Release(); }
        Notificar();
        return enviados;
    }

    public async Task DescartarAsync(OutboxItem item)
    {
        await _lock.WaitAsync();
        try { _fila.Remove(item); await SalvarAsync(); }
        finally { _lock.Release(); }
        Notificar();
    }

    private static readonly Regex KmRe = new(@"^/trips/(\d+)/(iniciar|encerrar)$");

    /// <summary>Aplica na lista de viagens o efeito das operações ainda não enviadas (atualização otimista).</summary>
    public void AplicarPendencias(IEnumerable<Models.Viagem> viagens)
    {
        var porId = viagens.ToDictionary(v => v.Id);
        foreach (var item in _fila.Where(i => i.Erro is null))
        {
            var m = KmRe.Match(item.Rota);
            int id;
            if (m.Success) id = int.Parse(m.Groups[1].Value);
            else if (item.Rota.StartsWith("/trips/") && item.Rota.EndsWith("/despesas")) id = int.Parse(item.Rota.Split('/')[2]);
            else continue;
            if (!porId.TryGetValue(id, out var v)) continue;
            v.AguardandoSync = true;
            if (!m.Success) continue;
            var km = item.Corpo is null ? (int?)null : JsonDocument.Parse(item.Corpo).RootElement.GetProperty("km").GetInt32();
            if (m.Groups[2].Value == "iniciar") { v.Status = "EmAndamento"; v.KmInicial = km; }
            else { v.Status = "Concluida"; v.KmFinal = km; v.KmRodados = km - v.KmInicial; }
        }
    }
}
