using BenchmarkDotNet.Attributes;
using Configurite.Encryption;
// ReSharper disable UnusedAutoPropertyAccessor.Global
// ReSharper disable NullableWarningSuppressionIsUsed

namespace Configurite.Benchmarks;

/// <summary>
/// EN: Measures the cost of a single AES-256-GCM encrypt/decrypt round-trip and PBKDF2
///     key derivation. Provides a baseline for capacity planning.
/// TR: Tek bir AES-256-GCM şifrele/çöz roundtrip'i ve PBKDF2 anahtar türetiminin maliyetini ölçer.
///     Kapasite planlaması için bir baseline sağlar.
/// </summary>
[MemoryDiagnoser]
public class EncryptionBenchmarks : IDisposable
{
    private const string Key = "ConnectionStrings:Default";

    private AesGcmConfigEncryptor _enc = null!;
    private string _ciphertext = null!;
    private byte[] _salt = null!;

    [Params(16, 256, 4096)]
    public int PayloadSizeBytes { get; set; }

    private string _payload = null!;

    [GlobalSetup]
    public void Setup()
    {
        _salt = AesGcmConfigEncryptor.GenerateSalt();
        _enc = new AesGcmConfigEncryptor("benchmark-master-key", _salt);
        _payload = new string('x', PayloadSizeBytes);
        _ciphertext = _enc.Encrypt(_payload, Key, environment: null);
    }

    [GlobalCleanup]
    public void Cleanup() => _enc.Dispose();

    [Benchmark]
    public string Encrypt() => _enc.Encrypt(_payload, Key, environment: null);

    [Benchmark]
    public string Decrypt() => _enc.Decrypt(_ciphertext, Key, environment: null);

    [Benchmark(Description = "PBKDF2 key derivation (600K iter)")]
    public AesGcmConfigEncryptor DeriveKey()
    {
        // EN: The first value derives the key — this is the one-time price per process.
        // TR: Anahtarı ilk değer türetir — bu süreç başına tek seferlik bedeldir.
        var enc = new AesGcmConfigEncryptor("benchmark-master-key", _salt);
        enc.Encrypt("x", Key, environment: null);
        enc.Dispose();
        return enc;
    }

    public void Dispose()
    {
        GC.SuppressFinalize(this);
    }
}
