using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace Configurite.Encryption;

/// <summary>
/// EN: AES-256-GCM authenticated encryption with PBKDF2-derived data key.
///     Each ciphertext payload carries its own 12-byte nonce, so the same plaintext
///     never produces the same output twice.
/// TR: PBKDF2 ile türetilmiş veri anahtarı kullanan AES-256-GCM kimlik doğrulamalı şifreleme.
///     Her şifreli yük kendi 12 byte'lık nonce değerini taşır; aynı düz metin asla aynı çıktıyı vermez.
/// </summary>
/// <remarks>
/// EN: Payload layout (base64-encoded): <c>nonce(12) ‖ ciphertext(n) ‖ tag(16)</c>. Bound values
///     start with <c>v2:</c>; their key and environment are part of what the tag verifies, and
///     their data key uses 600 000 PBKDF2 iterations. Values without the prefix are the older,
///     unbound format with 200 000. The two data keys differ, so removing the prefix does not turn
///     a bound value into a readable unbound one.
/// TR: Yük düzeni (base64): <c>nonce(12) ‖ şifreli metin(n) ‖ tag(16)</c>. Bağlı değerler
///     <c>v2:</c> ile başlar; anahtar adı ve ortam, etiketin doğruladığı verinin parçasıdır ve veri
///     anahtarı 600 000 PBKDF2 iterasyonu kullanır. Öneksiz değerler eski, bağlı olmayan biçimdir
///     ve 200 000 kullanır. İki veri anahtarı farklıdır; öneki silmek bağlı bir değeri okunabilir
///     eski bir değere çevirmez.
/// </remarks>
public sealed class AesGcmConfigEncryptor : IConfigEncryptor, IDisposable
{
    private const int NonceSizeBytes = 12;   // GCM standard
    private const int TagSizeBytes = 16;     // GCM standard
    private const int KeySizeBytes = 32;     // AES-256
    private const int UnboundIterations = 200_000;
    private const int BoundIterations = 600_000;   // OWASP, PBKDF2-HMAC-SHA256
    private const string BoundPrefix = "v2:";      // ':' never occurs in base64

    private readonly byte[] _masterKey;
    private readonly byte[] _salt;

    // EN: Each derivation takes tens of milliseconds, so a key is derived only when a value needs it.
    // TR: Her türetme onlarca milisaniye sürer; anahtar yalnız bir değer gerektirdiğinde türetilir.
    private readonly Lazy<byte[]> _unboundDataKey;
    private readonly Lazy<byte[]> _boundDataKey;
    private bool _disposed;

    /// <summary>
    /// EN: Derives an AES-256 data key from <paramref name="masterKey"/> and <paramref name="salt"/>
    ///     using PBKDF2 (HMAC-SHA-256) on first use.
    /// TR: <paramref name="masterKey"/> ve <paramref name="salt"/> kullanarak PBKDF2
    ///     (HMAC-SHA-256) ile, ilk kullanımda bir AES-256 veri anahtarı türetir.
    /// </summary>
    /// <param name="masterKey">
    /// EN: User-supplied master key (e.g. environment variable, key file, vault secret).
    /// TR: Kullanıcı tarafından sağlanan ana anahtar (ortam değişkeni, anahtar dosyası, vault gizli değeri).
    /// </param>
    /// <param name="salt">
    /// EN: Per-database random salt (must be at least 16 bytes). Stored unencrypted in <c>Metadata</c>.
    /// TR: Veritabanı başına rastgele salt (en az 16 byte). <c>Metadata</c> tablosunda şifresiz saklanır.
    /// </param>
    public AesGcmConfigEncryptor(string masterKey, byte[] salt)
    {
        ArgumentException.ThrowIfNullOrEmpty(masterKey);
        ArgumentNullException.ThrowIfNull(salt);
        if (salt.Length < 16)
        {
            throw new ArgumentException("Salt must be at least 16 bytes.", nameof(salt));
        }

        _masterKey = Encoding.UTF8.GetBytes(masterKey);
        _salt = (byte[])salt.Clone();
        _unboundDataKey = new Lazy<byte[]>(() => DeriveKey(UnboundIterations));
        _boundDataKey = new Lazy<byte[]>(() => DeriveKey(BoundIterations));
    }

    /// <summary>
    /// EN: Returns whether <paramref name="ciphertext"/> is bound to a key and environment.
    /// TR: <paramref name="ciphertext"/> değerinin bir anahtara ve ortama bağlı olup olmadığını döndürür.
    /// </summary>
    public static bool IsBound(string ciphertext)
    {
        ArgumentNullException.ThrowIfNull(ciphertext);
        return ciphertext.StartsWith(BoundPrefix, StringComparison.Ordinal);
    }

    /// <inheritdoc />
    /// <remarks>
    /// EN: Writes the older, unbound format, kept for existing callers. Prefer the overload that
    ///     takes the key and environment.
    /// TR: Mevcut çağıranlar için tutulan eski, bağlı olmayan biçimi yazar. Anahtarı ve ortamı alan
    ///     sürümü tercih edin.
    /// </remarks>
    public string Encrypt(string plaintext)
    {
        ArgumentNullException.ThrowIfNull(plaintext);
        ObjectDisposedException.ThrowIf(_disposed, this);

        return Seal(_unboundDataKey.Value, plaintext, associatedData: []);
    }

    /// <inheritdoc />
    public string Encrypt(string plaintext, string key, string? environment)
    {
        ArgumentNullException.ThrowIfNull(plaintext);
        ArgumentException.ThrowIfNullOrEmpty(key);
        ObjectDisposedException.ThrowIf(_disposed, this);

        return BoundPrefix + Seal(_boundDataKey.Value, plaintext, DescribeRow(key, environment));
    }

    /// <inheritdoc />
    public string Decrypt(string ciphertext)
    {
        ArgumentException.ThrowIfNullOrEmpty(ciphertext);
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (IsBound(ciphertext))
        {
            throw new CryptographicException(
                "This value is bound to its configuration key. Use the Decrypt overload that takes the key and environment.");
        }

        return Open(_unboundDataKey.Value, ciphertext, associatedData: []);
    }

    /// <inheritdoc />
    /// <exception cref="CryptographicException">
    /// EN: The master key is wrong, or the value was altered or moved here from another row.
    /// TR: Ana anahtar yanlış ya da değer değiştirilmiş veya buraya başka bir satırdan taşınmış.
    /// </exception>
    public string Decrypt(string ciphertext, string key, string? environment)
    {
        ArgumentException.ThrowIfNullOrEmpty(ciphertext);
        ArgumentException.ThrowIfNullOrEmpty(key);
        ObjectDisposedException.ThrowIf(_disposed, this);

        try
        {
            return IsBound(ciphertext)
                ? Open(_boundDataKey.Value, ciphertext[BoundPrefix.Length..], DescribeRow(key, environment))
                : Open(_unboundDataKey.Value, ciphertext, associatedData: []);
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException)
        {
            var row = environment is null ? $"'{key}'" : $"'{key}' [{environment}]";
            throw new CryptographicException(
                $"The encrypted value of {row} could not be verified. Either the master key is wrong, " +
                "or the value was altered or copied from another key or environment.",
                ex);
        }
    }

    private byte[] DeriveKey(int iterations)
        => Rfc2898DeriveBytes.Pbkdf2(_masterKey, _salt, iterations, HashAlgorithmName.SHA256, KeySizeBytes);

    /// <summary>
    /// EN: Encodes the row a value belongs to. The environment carries its length, and a missing one
    ///     is marked, so two different rows never give the same bytes. The key is upper-cased because
    ///     .NET configuration keys are case-insensitive.
    /// TR: Değerin ait olduğu satırı kodlar. Ortam uzunluğuyla yazılır, yokluğu ayrıca işaretlenir;
    ///     iki farklı satır asla aynı baytları vermez. .NET yapılandırma anahtarları büyük/küçük
    ///     harfe duyarsız olduğu için anahtar büyük harfe çevrilir.
    /// </summary>
    private static byte[] DescribeRow(string key, string? environment)
    {
        var header = "configurite/v2"u8;
        var keyBytes = Encoding.UTF8.GetBytes(key.ToUpperInvariant());
        var environmentBytes = Encoding.UTF8.GetBytes(environment ?? string.Empty);

        var row = new byte[header.Length + 1 + sizeof(int) + environmentBytes.Length + keyBytes.Length];
        header.CopyTo(row);
        var rest = row.AsSpan(header.Length);
        rest[0] = environment is null ? (byte)0 : (byte)1;
        BinaryPrimitives.WriteInt32BigEndian(rest[1..], environmentBytes.Length);
        environmentBytes.CopyTo(rest[(1 + sizeof(int))..]);
        keyBytes.CopyTo(rest[(1 + sizeof(int) + environmentBytes.Length)..]);
        return row;
    }

    private static string Seal(byte[] dataKey, string plaintext, byte[] associatedData)
    {
        var plainBytes = Encoding.UTF8.GetBytes(plaintext);
        var payload = new byte[NonceSizeBytes + plainBytes.Length + TagSizeBytes];
        var nonce = payload.AsSpan(0, NonceSizeBytes);
        RandomNumberGenerator.Fill(nonce);

        using var aes = new AesGcm(dataKey, TagSizeBytes);
        aes.Encrypt(
            nonce,
            plainBytes,
            payload.AsSpan(NonceSizeBytes, plainBytes.Length),
            payload.AsSpan(NonceSizeBytes + plainBytes.Length),
            associatedData);

        return Convert.ToBase64String(payload);
    }

    private static string Open(byte[] dataKey, string encoded, byte[] associatedData)
    {
        var payload = Convert.FromBase64String(encoded);
        if (payload.Length < NonceSizeBytes + TagSizeBytes)
        {
            throw new CryptographicException("Configurite ciphertext payload is shorter than the minimum length.");
        }

        var plainBytes = new byte[payload.Length - NonceSizeBytes - TagSizeBytes];
        using var aes = new AesGcm(dataKey, TagSizeBytes);
        aes.Decrypt(
            payload.AsSpan(0, NonceSizeBytes),
            payload.AsSpan(NonceSizeBytes, plainBytes.Length),
            payload.AsSpan(NonceSizeBytes + plainBytes.Length),
            plainBytes,
            associatedData);

        return Encoding.UTF8.GetString(plainBytes);
    }

    /// <summary>
    /// EN: Generates a fresh 32-byte salt suitable for <see cref="AesGcmConfigEncryptor"/>.
    /// TR: <see cref="AesGcmConfigEncryptor"/> için uygun 32 byte'lık taze bir salt üretir.
    /// </summary>
    public static byte[] GenerateSalt() => RandomNumberGenerator.GetBytes(32);

    /// <summary>
    /// EN: Zero-fills the master key and the derived data keys when no longer needed.
    /// TR: Ana anahtarı ve türetilmiş veri anahtarlarını artık ihtiyaç kalmadığında sıfırlarla doldurur.
    /// </summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        CryptographicOperations.ZeroMemory(_masterKey);
        foreach (var dataKey in new[] { _unboundDataKey, _boundDataKey })
        {
            if (dataKey.IsValueCreated)
            {
                CryptographicOperations.ZeroMemory(dataKey.Value);
            }
        }
    }
}
