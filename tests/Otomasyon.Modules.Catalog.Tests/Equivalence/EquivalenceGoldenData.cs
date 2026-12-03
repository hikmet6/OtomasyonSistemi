using static Otomasyon.Modules.Catalog.Tests.Equivalence.TestDictionary;

namespace Otomasyon.Modules.Catalog.Tests.Equivalence;

/// <summary>
/// The owner's "Örnek Ürünler" sheet (Rulman_Kod_Esdegerlik_Tablosu.xlsx), written into the code: every code in a
/// row is the same product, and two rows are never the same product. "—" cells are left out. FAG's Generation C
/// letter (-C) is neutral on deep groove ball bearings (owner ruling S12), so both FAG spellings are in the rows.
/// </summary>
internal static class EquivalenceGoldenData
{
    public sealed record Card(Guid Brand, string Designation, Guid Category)
    {
        public override string ToString() => $"{Brands[Brand]} {Designation}";
    }

    public sealed record Row(string Name, string Key, IReadOnlyList<Card> Cards);

    public static readonly IReadOnlyList<Row> Rows =
    [
        new("6204 açık", "6204|", Cards(SabitBilyali, (SKF, "6204"), (FAG, "6204-C"), (NSK, "6204"), (NTN, "6204"), (Koyo, "6204"), (Nachi, "6204"), (ORS, "6204"))),
        new("6204 iki taraf kauçuk keçe", "6204|MUHUR-2", Cards(
            SabitBilyali, (SKF, "6204-2RSH"), (SKF, "6204-2RS1"), (FAG, "6204-C-2HRS"), (FAG, "6204-2RSR"), (NSK, "6204DDU"), (NTN, "6204LLU"), (Koyo, "6204-2RS"),
            (Nachi, "6204-2NSE"), (ORS, "6204 2RS"))),
        new("6204 iki taraf metal kapak", "6204|KAPAK-2", Cards(
            SabitBilyali, (SKF, "6204-2Z"), (FAG, "6204-C-2Z"), (FAG, "6204-2ZR"), (NSK, "6204ZZ"), (NTN, "6204ZZ"), (Koyo, "6204ZZ"), (Nachi, "6204ZZE"), (ORS, "6204 ZZ"))),
        new("6204 kapaklı, C3 boşluk", "6204|C3+KAPAK-2", Cards(
            SabitBilyali, (SKF, "6204-2Z/C3"), (FAG, "6204-C-2Z-C3"), (NSK, "6204ZZC3"), (NTN, "6204ZZC3"), (Koyo, "6204ZZC3"), (Nachi, "6204ZZE C3"), (ORS, "6204 ZZ C3"))),
        new("6308 segman kanalı + segman", "6308|SEGMAN", Cards(
            SabitBilyali, (SKF, "6308 NR"), (FAG, "6308-NR"), (NSK, "6308NR"), (NTN, "6308NR"), (Koyo, "6308NR"), (Nachi, "6308NR"), (ORS, "6308 NR"))),
        new("62/22 iki taraf keçe", "62/22|MUHUR-2", Cards(
            SabitBilyali, (SKF, "62/22-2RS1"), (FAG, "62/22-2RSR"), (NSK, "62/22DDU"), (NTN, "62/22LLU"), (Koyo, "62/22-2RS"))),
        new("61806 ince kesitli", "61806|", Cards(
            SabitBilyali, (SKF, "61806"), (FAG, "61806"), (NSK, "6806"), (NTN, "6806"), (Koyo, "6806"), (Nachi, "6806"), (ORS, "6806"))),
        new("NU 206 silindirik makaralı", "NU206|", Cards(
            SilindirikMakarali, (SKF, "NU 206 ECP"), (FAG, "NU206-E-XL-TVP2"), (NSK, "NU206ET"), (NTN, "NU206ET2"), (Koyo, "NU206R"))),
        new("7206 eğik bilyalı 40°", "7206|B40", Cards(
            EgikBilyali, (SKF, "7206 BECBP"), (FAG, "7206-B-XL-TVP"), (NSK, "7206BW"), (NTN, "7206B"), (Koyo, "7206B"))),
        new("22210 oynak makaralı", "22210|", Cards(OynakMakarali, (SKF, "22210 E"), (FAG, "22210-E1-XL"), (NSK, "22210EAE4"))),
        new("22210 oynak makaralı, konik delik", "22210|K12", Cards(OynakMakarali, (SKF, "22210 EK"), (FAG, "22210-E1-XL-K"), (NSK, "22210EAKE4"))),
        new("30206 konik makaralı", "30206|", Cards(
            KonikMakarali, (SKF, "30206 J2/Q"), (FAG, "30206-XL"), (NSK, "HR30206J"), (NTN, "4T-30206"), (Koyo, "30206JR"), (Nachi, "E30206J"),
            (ORS, "30206"))),
        new("51206 eksenel bilyalı", "51206|", Cards(
            Eksenel, (SKF, "51206"), (FAG, "51206"), (NSK, "51206"), (NTN, "51206"), (Koyo, "51206"), (Nachi, "51206"))),
    ];

    public static IEnumerable<Card> AllCards => Rows.SelectMany(r => r.Cards);

    private static Card[] Cards(Guid category, params (Guid Brand, string Designation)[] cards) =>
        [.. cards.Select(c => new Card(c.Brand, c.Designation, category))];
}
