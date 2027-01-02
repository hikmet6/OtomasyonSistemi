using MudBlazor;

namespace Otomasyon.Web.Ui.Operations;

/// <summary>The question of a stock form that is left before it was saved: one for Stok Giriş, Stok Çıkış, Raf Taşı and Yeni sipariş.</summary>
public static class UnsavedForm
{
    /// <summary>False stays on the form.</summary>
    /// <param name="dialogs">Shows the question.</param>
    /// <param name="unknown">
    /// The form was sent and nobody knows yet what became of it. Told that it was not saved, the user would enter it again, and it would be written twice.
    /// </param>
    public static async Task<bool> MayLeaveFormAsync(this IDialogService dialogs, bool unknown) => await (unknown
        ? dialogs.ShowMessageBoxAsync(
            "Sonucu bilinmeyen kayıt",
            "Form kaydedilmiş olabilir; şimdi çıkarsanız sonucunu burada göremezsiniz. Yeniden girmeden önce kaydedilip kaydedilmediğine bakın. Yine de çıkılsın mı?",
            yesText: "Çık", cancelText: "Vazgeç")
        : dialogs.ShowMessageBoxAsync(
            "Kaydedilmemiş form", "Forma girdikleriniz kaydedilmedi; devam ederseniz silinirler.", yesText: "Kaydetmeden çık", cancelText: "Vazgeç")) == true;
}
