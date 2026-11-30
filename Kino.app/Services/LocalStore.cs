using System.Security.Cryptography;
using System.Text;

namespace Kino.app.Services;

/// <summary>
/// Persistência local (offline) em arquivos JSON dentro da pasta privada do app (FileSystem.AppDataDirectory).
/// - cache/: última resposta de cada consulta GET (por usuário), usada quando não há conexão;
/// - outbox.json: fila de operações feitas sem internet, enviadas pelo SyncService quando a conexão volta.
/// </summary>
public static class LocalStore
{
    private static readonly SemaphoreSlim Lock = new(1, 1);
    private static string Root => FileSystem.AppDataDirectory;
    private static string CacheDir => Path.Combine(Root, "cache");
    public static string OutboxFile => Path.Combine(Root, "outbox.json");

    private static string Key(string chave)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(chave));
        return Convert.ToHexString(hash)[..32] + ".json";
    }

    public static async Task SalvarCacheAsync(string chave, string json)
    {
        await Lock.WaitAsync();
        try
        {
            Directory.CreateDirectory(CacheDir);
            await File.WriteAllTextAsync(Path.Combine(CacheDir, Key(chave)), json);
            await File.WriteAllTextAsync(Path.Combine(CacheDir, Key(chave) + ".ts"), DateTime.Now.ToString("O"));
        }
        finally { Lock.Release(); }
    }

    public static async Task<(string? Json, DateTime? SalvoEm)> LerCacheAsync(string chave)
    {
        var f = Path.Combine(CacheDir, Key(chave));
        if (!File.Exists(f)) return (null, null);
        var json = await File.ReadAllTextAsync(f);
        DateTime? ts = File.Exists(f + ".ts") && DateTime.TryParse(await File.ReadAllTextAsync(f + ".ts"), out var d) ? d : null;
        return (json, ts);
    }

    public static void LimparCache()
    {
        try { if (Directory.Exists(CacheDir)) Directory.Delete(CacheDir, true); } catch { /* ignora */ }
    }

    public static async Task<string?> LerOutboxAsync() =>
        File.Exists(OutboxFile) ? await File.ReadAllTextAsync(OutboxFile) : null;

    /// <summary>Grava em arquivo temporário e renomeia: não corrompe a fila se o app fechar no meio.</summary>
    public static async Task SalvarOutboxAsync(string json)
    {
        await Lock.WaitAsync();
        try
        {
            var tmp = OutboxFile + ".tmp";
            await File.WriteAllTextAsync(tmp, json);
            File.Move(tmp, OutboxFile, overwrite: true);
        }
        finally { Lock.Release(); }
    }
}
