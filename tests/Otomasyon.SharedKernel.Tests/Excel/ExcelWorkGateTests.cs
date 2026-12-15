using Otomasyon.Infrastructure.Excel;

namespace Otomasyon.SharedKernel.Tests.Excel;

public sealed class ExcelWorkGateTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Work_beyond_the_slots_waits_then_gets_none_and_a_released_slot_is_free_again()
    {
        var gate = new ExcelWorkGate(2, TimeSpan.FromMilliseconds(50));

        using var first = await gate.EnterAsync(Ct);
        var second = await gate.EnterAsync(Ct);
        var third = await gate.EnterAsync(Ct);

        Assert.NotNull(first);
        Assert.NotNull(second);
        Assert.Null(third);

        second!.Dispose();
        second.Dispose();
        using var fourth = await gate.EnterAsync(Ct);
        Assert.NotNull(fourth);
        Assert.Null(await gate.EnterAsync(Ct));
    }
}
