namespace Configurite.Cli.Commands;

/// <summary>
/// EN: Reads a master key given on the command line. <c>--name-file &lt;path&gt;</c> reads a file and
///     <c>--name-file -</c> reads one line from standard input; neither exposes the key. The older
///     <c>--name &lt;key&gt;</c> form still works but prints a warning.
/// TR: Komut satırında verilen ana anahtarı okur. <c>--ad-file &lt;yol&gt;</c> dosyadan,
///     <c>--ad-file -</c> standart girdiden bir satır okur; ikisi de anahtarı açığa çıkarmaz. Eski
///     <c>--ad &lt;anahtar&gt;</c> biçimi çalışmaya devam eder ama uyarı yazar.
/// </summary>
internal static class KeyInput
{
    private const string StandardInput = "-";

    public static string? Read(Args args, string name, TextWriter stderr)
    {
        var value = args.Single(name);
        var file = args.Single(name + "-file");

        if (file is null)
        {
            if (value is not null)
            {
                stderr.WriteLine(
                    $"warning: --{name} exposes the key in the process list and shell history. " +
                    $"Use --{name}-file <path>, or --{name}-file - to read it from standard input.");
            }
            return value;
        }

        if (value is not null)
        {
            throw new ArgumentException($"use either --{name} or --{name}-file, not both");
        }

        // EN: Trimmed like ~/.configurite/master.key, so a trailing newline is not part of the key.
        // TR: ~/.configurite/master.key gibi kırpılır; sondaki satır sonu anahtara dahil olmaz.
        var key = (file == StandardInput ? Console.In.ReadLine() : File.ReadAllText(file))?.Trim();
        return string.IsNullOrEmpty(key)
            ? throw new ArgumentException($"--{name}-file did not contain a key")
            : key;
    }

    public static string Require(Args args, string name, TextWriter stderr)
    {
        var key = Read(args, name, stderr);
        return string.IsNullOrEmpty(key)
            ? throw new ArgumentException($"option --{name}-file is required")
            : key;
    }
}
