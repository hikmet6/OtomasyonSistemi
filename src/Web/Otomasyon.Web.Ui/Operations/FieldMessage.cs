namespace Otomasyon.Web.Ui.Operations;

/// <summary>
/// Keeps a form's message under a number box. MudNumericField validates itself on every key and on blur, and puts its own
/// result over the <c>Error</c> and <c>ErrorText</c> it was given; nothing draws the form again on blur, so the message was
/// gone while the box was still wrong (T2-03 polish round, P-1). Given as <c>Validation</c> it is the control's own result.
/// </summary>
public static class FieldMessage
{
    /// <summary><paramref name="message"/> is asked at each validation, so it speaks of the box as it is then.</summary>
    public static Func<decimal?, string?> Keep(Func<string?> message) => _ => message();
}
