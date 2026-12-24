using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using NovaExplorer.Core;

namespace NovaExplorer.App;

/// <summary>
/// Un solo proceso por carpeta de datos. Al ser navegador predeterminado, Windows lanza el ejecutable con cada enlace:
/// el segundo proceso entrega la dirección al primero y termina (dos procesos se pisarían la sesión guardada).
/// </summary>
internal static class SingleInstance
{
    private const byte Ack = 1;
    private static readonly string Name = "NovaExplorer-" + Convert.ToHexString(
        SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(AppPaths.DataDir).ToUpperInvariant())))[..16];
    private static Mutex? _mutex;

    public enum Role { Primary, Delivered, Unresponsive }

    /// <summary>Se convierte en la instancia principal o entrega <paramref name="arg"/> a la que ya existe.</summary>
    public static Role Start(string? arg)
    {
        var clock = Stopwatch.StartNew();
        do
        {
            _mutex = new Mutex(false, @"Local\" + Name, out var createdNew);
            if (createdNew) return Role.Primary;
            _mutex.Dispose();
            // Si la principal se está cerrando no confirma la entrega: se reintenta hasta ocupar su lugar.
            if (TrySend(arg ?? "")) return Role.Delivered;
            Thread.Sleep(100);
        } while (clock.Elapsed < TimeSpan.FromSeconds(15));
        return Role.Unresponsive;
    }

    private static bool TrySend(string arg)
    {
        try
        {
            using var pipe = new NamedPipeClientStream(".", Name, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            pipe.Connect(1000);
            // Este proceso tiene permiso para pasar al frente (lo lanzó el usuario): se lo cede a la ventana existente.
            AllowSetForegroundWindow(-1);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            return Task.Run(async () =>
            {
                var data = Encoding.UTF8.GetBytes(arg);
                await pipe.WriteAsync(BitConverter.GetBytes(data.Length), timeout.Token);
                await pipe.WriteAsync(data, timeout.Token);
                var reply = new byte[1];
                return await pipe.ReadAsync(reply, timeout.Token) == 1 && reply[0] == Ack;
            }).GetAwaiter().GetResult();
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or OperationCanceledException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>Atiende a las demás instancias. <paramref name="open"/> recibe el argumento ("" = solo mostrar la ventana).</summary>
    public static async Task ListenAsync(Func<string, Task> open)
    {
        while (true)
        {
            try
            {
                await using var pipe = new NamedPipeServerStream(Name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync().ConfigureAwait(false);
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                var header = new byte[4];
                await pipe.ReadExactlyAsync(header, timeout.Token).ConfigureAwait(false);
                var length = BitConverter.ToInt32(header);
                if (length is < 0 or > 1 << 20) continue;
                var data = new byte[length];
                await pipe.ReadExactlyAsync(data, timeout.Token).ConfigureAwait(false);
                await open(Encoding.UTF8.GetString(data)).ConfigureAwait(false);
                await pipe.WriteAsync(new[] { Ack }, timeout.Token).ConfigureAwait(false);
                pipe.WaitForPipeDrain();
            }
            catch (Exception ex)
            {
                Diag.Log("instancia única: " + ex.Message);
                await Task.Delay(100).ConfigureAwait(false);
            }
        }
    }

    [DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(int processId);
}
