using Otomasyon.Modules.Identity.Contracts;

namespace Otomasyon.Web.Ui.Identity;

/// <summary>Turkish names and ordering of the single channels, for headings and pickers.</summary>
public static class ChannelNames
{
    public static readonly IReadOnlyList<Channels> Single = [Channels.Phone, Channels.Computer, Channels.DesktopApp];

    public static string Of(Channels channel) => channel switch
    {
        Channels.Phone => "Telefon",
        Channels.Computer => "Bilgisayar",
        Channels.DesktopApp => "Masaüstü",
        _ => string.Empty,
    };
}
