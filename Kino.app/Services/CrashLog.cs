namespace Kino.app.Services;

/// <summary>
/// Registro de falhas: se o app fechar por erro, o detalhe é salvo em arquivo e exibido na próxima abertura
/// (útil para diagnosticar problemas no celular do usuário sem cabo/depurador).
/// </summary>
public static class CrashLog
{
    private static string Arquivo => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "kino-crash.txt");

    public static void Registrar()
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Salvar(e.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, e) => { Salvar(e.Exception); e.SetObserved(); };
#if ANDROID
        Android.Runtime.AndroidEnvironment.UnhandledExceptionRaiser += (_, e) => Salvar(e.Exception);
#endif
    }

    public static void Salvar(Exception? ex)
    {
        if (ex is null) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Arquivo)!);
            File.WriteAllText(Arquivo,
                $"{DateTime.Now:dd/MM/yyyy HH:mm:ss}\n{DeviceInfo.Manufacturer} {DeviceInfo.Model} · Android {DeviceInfo.VersionString}\n\n{ex}");
        }
        catch { /* nunca falhar ao registrar a falha */ }
    }

    public static string? Ler()
    {
        try { return File.Exists(Arquivo) ? File.ReadAllText(Arquivo) : null; } catch { return null; }
    }

    public static void Limpar()
    {
        try { File.Delete(Arquivo); } catch { }
    }
}
