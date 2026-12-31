namespace Otomasyon.Modules.Jobs;

/// <summary>The only error texts a run stores: written for people, the detail goes to the log.</summary>
internal static class JobRunErrors
{
    public const string Failed = "İş tamamlanamadı. Silinenler silinmiş olarak kalır; kalanlar sonraki çalışmada silinir.";
    public const string Stopped = "Sunucu kapanırken yarıda kaldı.";
    public const string Stale = "Sunucu ya da bağlantı beklenmedik biçimde durduğu için yarıda kaldı.";
    public const string BadSetting = "Kayıtlı süre geçerli değil; ayarı açıp yeniden kaydedin.";
}
