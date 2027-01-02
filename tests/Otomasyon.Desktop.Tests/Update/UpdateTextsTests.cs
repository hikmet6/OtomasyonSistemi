using Otomasyon.Desktop.Look;
using Otomasyon.Desktop.Update;

namespace Otomasyon.Desktop.Tests.Update;

public sealed class UpdateTextsTests
{
    [Fact]
    public void Every_state_has_a_sentence_of_its_own()
    {
        var sentences = Enum.GetValues<UpdateState>().Select(state => UpdateTexts.For(new UpdateStatus(state, "2027.101.903", 40))).ToList();

        Assert.Equal(sentences.Count, sentences.Distinct().Count());
        Assert.Contains("Yeni sürüm indiriliyor… %40", sentences);
        Assert.Contains("Yeni sürüm hazır: 2027.101.903. Program yeniden başlatılınca kurulur.", sentences);
    }

    /// <summary>What the program does not take from its server is not to look like a server that is only away.</summary>
    [Fact]
    public void A_refusal_is_told_from_a_hindrance() =>
        Assert.All(Enum.GetValues<UpdateState>(), state =>
        {
            var isRefusal = UpdateTexts.For(new UpdateStatus(state)).StartsWith("Güncelleme reddedildi", StringComparison.Ordinal);
            Assert.Equal(isRefusal, UpdateTexts.KindOf(state) == NoteKind.Error);
        });
}
