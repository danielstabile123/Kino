using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Kino.app.Models;

namespace Kino.app.Services;

/// <summary>Resultado de uma chamada: dados OU erro. <c>Offline</c> = veio do cache local por falta de conexão.</summary>
public record ApiResult<T>(T? Data, string? Erro, bool Offline = false, DateTime? CacheDe = null, int Status = 0)
{
    public bool Ok => Erro is null;
    /// <summary>Falha de rede (sem resposta do servidor): a operação pode ir para a fila offline.</summary>
    public bool SemConexao => Status == 0 && Erro is not null;
}

/// <summary>
/// Cliente HTTP único do app (gateway para a API REST).
/// Guarda o token JWT (SecureStorage) e o usuário, e oferece leitura com cache para uso offline.
/// </summary>
public class ApiClient
{
    public static ApiClient Instance { get; } = new();

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    // No emulador Android, 10.0.2.2 aponta para o localhost do computador.
    // Em celular físico, informe o IP do computador (ex.: http://192.168.0.10:5000) ou a URL da nuvem na tela de login.
    public static string UrlPadrao =>
        DeviceInfo.Platform == DevicePlatform.Android && DeviceInfo.DeviceType == DeviceType.Virtual
            ? "http://10.0.2.2:5000" : "http://localhost:5000";

    private HttpClient _http;
    private string? _token;

    public Usuario? Usuario { get; private set; }
    public bool EhAdmin => Usuario?.Perfil == "Admin";
    public bool Online { get; private set; } = true;

    /// <summary>Disparado quando muda a percepção de conexão com a API (para os banners de "offline").</summary>
    public event Action<bool>? ConexaoMudou;
    /// <summary>Token expirou/foi recusado (401): o app volta para o login.</summary>
    public event Action? SessaoExpirada;

    private ApiClient() => _http = Criar(BaseUrl);

    public string BaseUrl
    {
        get => Preferences.Get("api_url", UrlPadrao);
        set
        {
            var url = value.Trim().TrimEnd('/');
            Preferences.Set("api_url", url);
            _http = Criar(url);
        }
    }

    private static HttpClient Criar(string url) =>
        new() { BaseAddress = new Uri(url), Timeout = TimeSpan.FromSeconds(12) };

    // ---------------- sessão ----------------

    public async Task<string?> LoginAsync(string email, string senha)
    {
        var r = await SendAsync<LoginResponse>(HttpMethod.Post, "/auth/login", new { email, senha });
        if (r.Data is null) return r.Erro ?? "Falha no login.";
        _token = r.Data.Token;
        Usuario = r.Data.Usuario;
        try { await SecureStorage.SetAsync("token", _token); } catch { Preferences.Set("token_fallback", _token); }
        Preferences.Set("usuario", JsonSerializer.Serialize(Usuario, Json));
        return null;
    }

    /// <summary>Restaura a sessão salva (permite abrir o app sem internet). Retorna false se não houver ou se expirou.</summary>
    public async Task<bool> RestaurarSessaoAsync()
    {
        string? token;
        try { token = await SecureStorage.GetAsync("token"); } catch { token = null; }
        token ??= Preferences.Get("token_fallback", (string?)null);
        var u = Preferences.Get("usuario", (string?)null);
        if (token is null || u is null) return false;
        if (TokenExpirado(token)) { Logout(); return false; }
        _token = token;
        Usuario = JsonSerializer.Deserialize<Usuario>(u, Json);
        return Usuario is not null;
    }

    public void Logout()
    {
        _token = null;
        Usuario = null;
        try { SecureStorage.Remove("token"); } catch { }
        Preferences.Remove("token_fallback");
        Preferences.Remove("usuario");
        LocalStore.LimparCache();
    }

    private static bool TokenExpirado(string jwt)
    {
        try
        {
            var payload = jwt.Split('.')[1].Replace('-', '+').Replace('_', '/');
            payload = payload.PadRight(payload.Length + (4 - payload.Length % 4) % 4, '=');
            using var doc = JsonDocument.Parse(Convert.FromBase64String(payload));
            var exp = DateTimeOffset.FromUnixTimeSeconds(doc.RootElement.GetProperty("exp").GetInt64());
            return exp < DateTimeOffset.UtcNow;
        }
        catch { return true; }
    }

    // ---------------- chamadas ----------------

    /// <summary>GET com cache: online grava a resposta; sem conexão devolve a última cópia salva (Offline = true).</summary>
    public async Task<ApiResult<T>> GetAsync<T>(string path)
    {
        var chave = $"{Usuario?.Id}:{path}";
        var r = await SendRawAsync(HttpMethod.Get, path, null);
        if (r.Erro is null && r.Texto is not null)
        {
            await LocalStore.SalvarCacheAsync(chave, r.Texto);
            return new(Desserializar<T>(r.Texto), null, Status: r.Status);
        }
        if (r.Status == 0)
        {
            var (json, quando) = await LocalStore.LerCacheAsync(chave);
            if (json is not null) return new(Desserializar<T>(json), null, Offline: true, CacheDe: quando);
        }
        return new(default, r.Erro, Status: r.Status);
    }

    public Task<ApiResult<T>> PostAsync<T>(string path, object body) => SendAsync<T>(HttpMethod.Post, path, body);

    public async Task<ApiResult<T>> SendAsync<T>(HttpMethod method, string path, object? body)
    {
        var json = body is null ? null : body as string ?? JsonSerializer.Serialize(body, Json);
        var r = await SendRawAsync(method, path, json);
        if (r.Erro is not null) return new(default, r.Erro, Status: r.Status);
        return new(string.IsNullOrWhiteSpace(r.Texto) ? default : Desserializar<T>(r.Texto), null, Status: r.Status);
    }

    /// <summary>Envio "cru" usado também pela fila offline (corpo já serializado).</summary>
    public async Task<(string? Texto, string? Erro, int Status)> SendRawAsync(HttpMethod method, string path, string? jsonBody)
    {
        try
        {
            using var req = new HttpRequestMessage(method, path);
            if (_token is not null) req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _token);
            if (jsonBody is not null) req.Content = new StringContent(jsonBody, Encoding.UTF8, "application/json");

            using var resp = await _http.SendAsync(req);
            var text = await resp.Content.ReadAsStringAsync();
            MarcarOnline(true);
            if (resp.StatusCode == HttpStatusCode.Unauthorized && _token is not null && path != "/auth/login")
            {
                MainThread.BeginInvokeOnMainThread(() => SessaoExpirada?.Invoke());
                return (null, "Sessão expirada. Faça login novamente.", 401);
            }
            if (!resp.IsSuccessStatusCode) return (null, ExtrairErro(text, (int)resp.StatusCode), (int)resp.StatusCode);
            return (text, null, (int)resp.StatusCode);
        }
        catch (Exception ex) when (ex is TaskCanceledException or HttpRequestException or IOException or WebException)
        {
            MarcarOnline(false);
            return (null, "Sem conexão com o servidor.", 0);
        }
    }

    public async Task<bool> PingAsync()
    {
        var r = await SendRawAsync(HttpMethod.Get, "/health", null);
        return r.Erro is null;
    }

    private void MarcarOnline(bool online)
    {
        if (Online == online) return;
        Online = online;
        MainThread.BeginInvokeOnMainThread(() => ConexaoMudou?.Invoke(online));
    }

    private static T? Desserializar<T>(string json) => JsonSerializer.Deserialize<T>(json, Json);

    /// <summary>Mostra a mensagem amigável da API: { erro, detalhes:[{campo,mensagem}] }.</summary>
    private static string ExtrairErro(string body, int status)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            if (root.TryGetProperty("detalhes", out var det) && det.ValueKind == JsonValueKind.Array && det.GetArrayLength() > 0)
                return string.Join("\n", det.EnumerateArray().Select(d => d.GetProperty("mensagem").GetString()));
            if (root.TryGetProperty("erro", out var e) && e.GetString() is { } msg) return msg;
        }
        catch { /* corpo não é JSON */ }
        return status == 403 ? "Acesso negado para o seu perfil." : $"Erro {status}.";
    }
}
