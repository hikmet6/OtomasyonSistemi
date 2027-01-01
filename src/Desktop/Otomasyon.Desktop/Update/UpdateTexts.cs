using Otomasyon.Desktop.Look;

namespace Otomasyon.Desktop.Update;

/// <summary>What the person reads about updates of the program.</summary>
internal static class UpdateTexts
{
    public const string Ready = "Yeni sürüm hazır";

    public const string Restart = "Yeniden başlat";

    public const string Later = "Sonra";

    public const string RestartQuestion = "Otomasyon yeniden başlatılsın mı?";

    public const string Restarting = "Yeniden başlatılıyor…";

    public const string RestartingText = "Yeni sürüm kuruluyor. Otomasyon birazdan kendiliğinden yeniden açılır.";

    public const string CheckNow = "Şimdi denetle";

    public static string LastChecked(DateTimeOffset time) => $"Son denetim: {time:dd.MM.yyyy HH:mm}";

    public static string For(UpdateStatus status) => status.State switch
    {
        UpdateState.NotChecked => "Henüz denetlenmedi.",
        UpdateState.NeverUpdates => "Bu kopya kendini güncellemez.",
        UpdateState.UpToDate => "Program sunucuyla aynı sürümde.",
        UpdateState.NothingOffered => "Sunucuda masaüstü paketi yok.",
        UpdateState.Downloading => $"Yeni sürüm indiriliyor… %{status.Percent}",
        UpdateState.Ready => $"Yeni sürüm hazır: {status.Version}. Program yeniden başlatılınca kurulur.",
        UpdateState.NotReached => "Güncelleme alınamadı: sunucuya ulaşılamadı ya da bağlantı kesildi.",
        UpdateState.NoRoomOnDisk => "Güncelleme alınamadı: diskte yer kalmadı.",
        UpdateState.Failed => "Güncelleme bu bilgisayarda alınamadı; nedeni günlükte yazar.",
        UpdateState.NotEncrypted => "Güncelleme reddedildi: sunucunun adresi https ile başlamıyor.",
        UpdateState.NoSignature => "Güncelleme reddedildi: imzası yok.",
        UpdateState.WrongSignature => "Güncelleme reddedildi: imzası bu programın anahtarına uymuyor.",
        UpdateState.Unreadable => "Güncelleme reddedildi: bilgileri okunamıyor.",
        UpdateState.NoChecksum => "Güncelleme reddedildi: paketinin SHA-256 özeti yok.",
        UpdateState.ForeignAddress => "Güncelleme reddedildi: başka bir adrese yönlendiriyor.",
        UpdateState.ForeignProgram => "Güncelleme reddedildi: paket başka bir programın.",
        UpdateState.DamagedPackage => "Güncelleme reddedildi: inen paket bozuk ya da değiştirilmiş.",
        _ => throw new ArgumentOutOfRangeException(nameof(status)),
    };

    /// <summary>Whether it is good news, a hindrance that may pass by itself, or something the program does not take from the server.</summary>
    public static NoteKind KindOf(UpdateState state) => state switch
    {
        UpdateState.NotChecked or UpdateState.NeverUpdates or UpdateState.NothingOffered or UpdateState.Downloading => NoteKind.Quiet,
        UpdateState.UpToDate or UpdateState.Ready => NoteKind.Fine,
        UpdateState.NotReached or UpdateState.NoRoomOnDisk or UpdateState.Failed => NoteKind.Warning,
        _ => NoteKind.Error,
    };
}
