using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

namespace Tiquetes.Tests.Support;

/// <summary>El programa de verdad, manejado por sus menús en modo texto como lo haría una persona.</summary>
public sealed partial class ConsoleProgram : IAsyncDisposable
{
    public const string RootPassword = "clave-de-prueba";

    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    private readonly Process _process;
    private readonly StringBuilder _output = new();
    private readonly Task _reading;
    private int _seen;

    private ConsoleProgram(Process process)
    {
        _process = process;
        _reading = ReadAsync();
    }

    public static ConsoleProgram Start(string connectionString)
    {
        var program = Path.Combine(AppContext.BaseDirectory, "sistema-gestor-de-tiquetes-aereos.dll");
        var start = new ProcessStartInfo("dotnet", [program])
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            StandardInputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            StandardOutputEncoding = Encoding.UTF8
        };
        start.Environment["MYSQL_CONNECTION"] = connectionString;
        start.Environment["ROOT_PASSWORD"] = RootPassword;
        return new ConsoleProgram(Process.Start(start)!);
    }

    public async Task SignInAsync(string username, string password)
    {
        await AnswerAsync("Elige una opción", "1");
        await AnswerAsync("Usuario:", username);
        await AnswerAsync("Contraseña:", password);
        await AnswerAsync($"Bienvenido {username}", "");
    }

    /// <summary>Espera a que aparezca <paramref name="prompt"/> y escribe la respuesta.</summary>
    public async Task AnswerAsync(string prompt, string answer)
    {
        await ReadUntilAsync(prompt);
        await _process.StandardInput.WriteLineAsync(answer);
    }

    /// <summary>Elige en el menú que esté en pantalla la opción con ese texto.</summary>
    public async Task ChooseAsync(string label)
    {
        var screen = await ReadUntilAsync("Elige una opción:");
        var option = MenuOption().Matches(screen).LastOrDefault(m => m.Groups["label"].Value.Contains(label))
            ?? throw new InvalidOperationException($"«{label}» no está en el menú:\n{screen}");
        await _process.StandardInput.WriteLineAsync(option.Groups["number"].Value);
    }

    /// <summary>Devuelve lo que se imprimió desde la última lectura hasta <paramref name="text"/>.</summary>
    public async Task<string> ReadUntilAsync(string text)
    {
        var deadline = Stopwatch.StartNew();
        while (true)
        {
            var closed = _reading.IsCompleted;
            lock (_output)
            {
                var pending = _output.ToString(_seen, _output.Length - _seen);
                var at = pending.IndexOf(text, StringComparison.Ordinal);
                if (at >= 0)
                {
                    _seen += at + text.Length;
                    return pending[..at];
                }

                if (closed || deadline.Elapsed > Patience)
                    throw new InvalidOperationException($"No apareció «{text}». Lo último en pantalla:\n{pending}");
            }

            await Task.Delay(20);
        }
    }

    public void CloseInput() => _process.StandardInput.Close();

    public async Task<int> WaitForExitAsync()
    {
        await _process.WaitForExitAsync().WaitAsync(Patience);
        return _process.ExitCode;
    }

    public async ValueTask DisposeAsync()
    {
        if (!_process.HasExited)
            _process.Kill();
        await _reading;
        _process.Dispose();
    }

    private async Task ReadAsync()
    {
        var buffer = new char[4096];
        int count;
        while ((count = await _process.StandardOutput.ReadAsync(buffer)) > 0)
        {
            lock (_output)
                _output.Append(buffer, 0, count);
        }
    }

    [GeneratedRegex(@"^\s+(?<number>\d+)\. (?<label>.+?)\r?$", RegexOptions.Multiline)]
    private static partial Regex MenuOption();
}
