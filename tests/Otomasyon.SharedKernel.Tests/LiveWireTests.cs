using System.Text.Json;
using Otomasyon.SharedKernel.Live;

namespace Otomasyon.SharedKernel.Tests;

/// <summary>
/// The live signal on the wire (issue 17, K2): thin (ids only), camelCase JSON with numbered topics that are never
/// renumbered, read by the source-generated context the trimmed WebAssembly client uses, and tolerant of what a newer
/// server may add.
/// </summary>
public sealed class LiveWireTests
{
    private static readonly Guid Product = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid Bin = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly Guid Branch = Guid.Parse("33333333-3333-3333-3333-333333333333");
    private static readonly Guid Document = Guid.Parse("44444444-4444-4444-4444-444444444444");

    [Fact]
    public void The_topic_numbers_never_change()
    {
        Assert.Equal(1, (int)LiveTopic.Stock);
        Assert.Equal(2, (int)LiveTopic.Reservations);
        Assert.Equal(3, (int)LiveTopic.Counts);
        Assert.Equal(4, (int)LiveTopic.Devices);
        Assert.Equal(5, (int)LiveTopic.Catalog);
        Assert.Equal(6, (int)LiveTopic.Access);
        Assert.Equal(7, (int)LiveTopic.Receiving);
        Assert.Equal(8, (int)LiveTopic.Putaway);
        Assert.Equal(9, (int)LiveTopic.Picking);
        Assert.Equal(10, (int)LiveTopic.Transfers);
        Assert.Equal(11, (int)LiveTopic.Notifications);
        Assert.Equal(12, (int)LiveTopic.Jobs);
        Assert.Equal(13, (int)LiveTopic.Quotes);
        Assert.Equal(14, (int)LiveTopic.PartyCrm);
        Assert.Equal(14, Enum.GetValues<LiveTopic>().Length);
    }

    [Fact]
    public void The_wire_names_are_fixed()
    {
        Assert.Equal("/api/live", LiveWire.Path);
        Assert.Equal("changed", LiveWire.ChangedMethod);
        Assert.Equal(50, LiveWire.MaxIds);
    }

    [Fact]
    public void A_signal_is_camel_case_json_with_its_topic_as_a_number_and_ids_only()
    {
        var signal = new LiveSignal(LiveTopic.Stock, [Product], [Bin], [Branch], Document);

        var json = JsonSerializer.Serialize(signal, LiveJsonContext.Default.LiveSignal);

        Assert.Equal(
            "{\"topic\":1,\"productIds\":[\"11111111-1111-1111-1111-111111111111\"],\"binIds\":[\"22222222-2222-2222-2222-222222222222\"]," +
            "\"branchIds\":[\"33333333-3333-3333-3333-333333333333\"],\"documentId\":\"44444444-4444-4444-4444-444444444444\",\"wide\":false}",
            json);
    }

    [Fact]
    public void The_source_generated_context_writes_what_the_web_defaults_write()
    {
        var signal = new LiveSignal(LiveTopic.Counts, [Product], [], [Branch], null, Wide: false);

        var generated = JsonSerializer.Serialize(signal, LiveJsonContext.Default.LiveSignal);
        var reflected = JsonSerializer.Serialize(signal, new JsonSerializerOptions(JsonSerializerDefaults.Web));

        Assert.Equal(reflected, generated);
    }

    [Fact]
    public void The_user_filter_is_not_on_the_wire()
    {
        var everybody = new LiveSignal(LiveTopic.Notifications, [], [], [Branch]);
        var personal = everybody with { OnlyUserId = Guid.NewGuid() };

        var json = JsonSerializer.Serialize(personal, LiveJsonContext.Default.LiveSignal);

        Assert.Equal(JsonSerializer.Serialize(everybody, LiveJsonContext.Default.LiveSignal), json);
        Assert.Null(JsonSerializer.Deserialize($"{json[..^1]},\"onlyUserId\":\"{Guid.NewGuid()}\"}}", LiveJsonContext.Default.LiveSignal)!.OnlyUserId);
    }

    [Fact]
    public void A_signal_reads_back_the_same()
    {
        var signal = new LiveSignal(LiveTopic.Reservations, [Product], [Bin], [Branch], Document);

        var read = JsonSerializer.Deserialize(JsonSerializer.Serialize(signal, LiveJsonContext.Default.LiveSignal), LiveJsonContext.Default.LiveSignal)!;

        Assert.Equal(LiveTopic.Reservations, read.Topic);
        Assert.Equal([Product], read.ProductIds);
        Assert.Equal([Bin], read.BinIds);
        Assert.Equal([Branch], read.BranchIds);
        Assert.Equal(Document, read.DocumentId);
        Assert.False(read.Wide);
    }

    [Fact]
    public void Unknown_fields_and_topics_of_a_newer_server_are_read_without_failing()
    {
        const string Newer = "{\"topic\":42,\"productIds\":[],\"quantity\":5,\"note\":{\"x\":1},\"wide\":true}";

        var read = JsonSerializer.Deserialize(Newer, LiveJsonContext.Default.LiveSignal)!;

        Assert.Equal(42, (int)read.Topic);
        Assert.True(read.Wide);
        Assert.Empty(read.ProductIds);
        Assert.Empty(read.BinIds);
        Assert.Empty(read.BranchIds);
        Assert.Null(read.DocumentId);
    }

    [Fact]
    public void More_ids_than_the_cap_make_the_signal_wide_with_empty_lists_but_the_locations_stay()
    {
        var many = Enumerable.Range(0, LiveWire.MaxIds + 1).Select(_ => Guid.NewGuid()).ToList();

        var products = new LiveSignal(LiveTopic.Stock, many, [Bin], [Branch]);
        var bins = new LiveSignal(LiveTopic.Stock, [Product], many, [Branch]);
        var atCap = new LiveSignal(LiveTopic.Stock, many[..LiveWire.MaxIds], [Bin], [Branch]);

        Assert.True(products.Wide);
        Assert.Empty(products.ProductIds);
        Assert.Empty(products.BinIds);
        Assert.Equal([Branch], products.BranchIds);
        Assert.True(bins.Wide);
        Assert.Empty(bins.ProductIds);
        Assert.Empty(bins.BinIds);
        Assert.False(atCap.Wide);
        Assert.Equal(LiveWire.MaxIds, atCap.ProductIds.Count);
    }

    [Fact]
    public void A_wide_signal_touches_everything_an_empty_one_nothing()
    {
        var wide = LiveSignal.Everything(LiveTopic.Stock);
        var empty = new LiveSignal(LiveTopic.Stock, [], [], []);
        var some = new LiveSignal(LiveTopic.Stock, [Product], [Bin], [Branch]);

        Assert.True(wide.Wide);
        Assert.True(wide.TouchesProduct(Product) && wide.TouchesBin(Bin) && wide.TouchesBranch(Branch));
        Assert.False(empty.TouchesProduct(Product) || empty.TouchesBin(Bin) || empty.TouchesBranch(Branch));
        Assert.True(some.TouchesProduct(Product) && some.TouchesBin(Bin) && some.TouchesBranch(Branch));
        Assert.False(some.TouchesProduct(Bin) || some.TouchesBin(Product) || some.TouchesBranch(Product));
    }

    [Fact]
    public void The_null_publisher_takes_anything_and_does_nothing()
    {
        ILiveSignals signals = NullLiveSignals.Instance;

        signals.Publish(LiveSignal.Everything(LiveTopic.Catalog));
        signals.Publish(LiveSignal.Everything(LiveTopic.Stock), LivePace.Bulk);
    }
}

/// <summary>Without a host that sends them, modules publish into nothing (module tests, tools).</summary>
public sealed class LiveInfrastructureTests
{
    [Fact]
    public void The_infrastructure_alone_registers_the_null_publisher_and_a_host_may_replace_it()
    {
        var services = new Microsoft.Extensions.DependencyInjection.ServiceCollection();
        Otomasyon.Infrastructure.InfrastructureServices.AddOtomasyonInfrastructure(services);

        var descriptor = Assert.Single(services, d => d.ServiceType == typeof(ILiveSignals));
        Assert.Equal(typeof(NullLiveSignals), descriptor.ImplementationType);
        Assert.Equal(Microsoft.Extensions.DependencyInjection.ServiceLifetime.Singleton, descriptor.Lifetime);
    }
}
