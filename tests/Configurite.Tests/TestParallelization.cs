// EN: Test classes clean up with SqliteConnection.ClearAllPools(), which closes connections for the
//     whole process, and some change the CONFIGURITE_MASTER_KEY variable. Run one at a time; in
//     parallel they broke each other about once in ten runs.
// TR: Test sınıfları temizlikte SqliteConnection.ClearAllPools() çağırır; bu, süreçteki bütün
//     bağlantıları kapatır. Bazıları da CONFIGURITE_MASTER_KEY değişkenini değiştirir. Sırayla
//     çalışırlar; paralelken yaklaşık on koşudan birinde birbirlerini bozuyorlardı.
[assembly: CollectionBehavior(DisableTestParallelization = true)]
