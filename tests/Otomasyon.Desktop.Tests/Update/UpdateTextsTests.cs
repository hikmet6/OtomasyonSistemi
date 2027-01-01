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
}
