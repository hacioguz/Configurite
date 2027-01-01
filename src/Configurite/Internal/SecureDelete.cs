using Microsoft.Data.Sqlite;

namespace Configurite.Internal;

/// <summary>
/// EN: Makes SQLite overwrite deleted and replaced values with zeros. By default it only marks the
///     space as free, and an old password stays readable in the file.
/// TR: SQLite'ın silinen ve değiştirilen değerlerin üzerine sıfır yazmasını sağlar. Varsayılan
///     davranış alanı yalnız boş olarak işaretler; eski parola dosyada okunur halde kalır.
/// </summary>
internal static class SecureDelete
{
    /// <summary>
    /// EN: Applies to this connection only, so call it before every write that removes a value,
    ///     and before the transaction starts.
    /// TR: Yalnız bu bağlantı için geçerlidir; değer kaldıran her yazmadan ve
    ///     transaction'dan önce çağrılmalıdır.
    /// </summary>
    public static void Enable(SqliteConnection connection)
    {
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "PRAGMA secure_delete=ON;";
        cmd.ExecuteNonQuery();
    }
}
