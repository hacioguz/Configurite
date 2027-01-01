namespace Configurite.Encryption;

/// <summary>
/// EN: Encrypts and decrypts configuration values. Implementations are expected to be
///     thread-safe so a single instance can serve concurrent reads.
/// TR: Yapılandırma değerlerini şifreler ve çözer. Uygulamaların thread-safe olması beklenir;
///     tek bir örnek eşzamanlı okumalara hizmet edebilmelidir.
/// </summary>
public interface IConfigEncryptor
{
    /// <summary>
    /// EN: Encrypts <paramref name="plaintext"/> and returns a self-contained, base64-encoded payload
    ///     (nonce ‖ ciphertext ‖ tag) that can be stored as a single string column.
    /// TR: <paramref name="plaintext"/> değerini şifreler ve tek bir string sütuna saklanabilen,
    ///     kendi kendine yeten base64 yükü (nonce ‖ şifreli metin ‖ tag) döndürür.
    /// </summary>
    string Encrypt(string plaintext);

    /// <summary>
    /// EN: Decrypts a payload produced by <see cref="Encrypt(string)"/>. Throws if the payload was tampered
    ///     with or the wrong master key is configured.
    /// TR: <see cref="Encrypt(string)"/> tarafından üretilen yükü çözer. Yük değiştirilmişse veya yanlış
    ///     ana anahtar yapılandırılmışsa hata fırlatır.
    /// </summary>
    string Decrypt(string ciphertext);

    /// <summary>
    /// EN: Encrypts <paramref name="plaintext"/> for one configuration key in one environment. The
    ///     result can only be decrypted for that same key and environment, so copying it to another
    ///     row does not reveal it there.
    /// TR: <paramref name="plaintext"/> değerini tek bir ortamdaki tek bir yapılandırma anahtarı için
    ///     şifreler. Sonuç yalnız aynı anahtar ve ortam için çözülebilir; başka bir satıra
    ///     kopyalanması değeri orada açığa çıkarmaz.
    /// </summary>
    /// <param name="plaintext">
    /// EN: The value to protect.
    /// TR: Korunacak değer.
    /// </param>
    /// <param name="key">
    /// EN: The configuration key the value belongs to; letter case does not matter.
    /// TR: Değerin ait olduğu yapılandırma anahtarı; büyük/küçük harf fark etmez.
    /// </param>
    /// <param name="environment">
    /// EN: The environment of the row, or <see langword="null"/> for a global one. Case matters.
    /// TR: Satırın ortamı; genel satır için <see langword="null"/>. Büyük/küçük harf önemlidir.
    /// </param>
    string Encrypt(string plaintext, string key, string? environment)
        => throw new NotSupportedException("This encryptor cannot bind a value to its key.");

    /// <summary>
    /// EN: Decrypts a value read from the row of <paramref name="key"/> and
    ///     <paramref name="environment"/>. Values written by older releases, which are not bound to
    ///     a row, are decrypted too.
    /// TR: <paramref name="key"/> ve <paramref name="environment"/> satırından okunan değeri çözer.
    ///     Eski sürümlerin yazdığı, bir satıra bağlı olmayan değerler de çözülür.
    /// </summary>
    string Decrypt(string ciphertext, string key, string? environment)
        => throw new NotSupportedException("This encryptor cannot bind a value to its key.");
}
