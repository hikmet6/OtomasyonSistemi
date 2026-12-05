using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Catalog.Equivalence;
using static Otomasyon.Modules.Catalog.Tests.Equivalence.TestDictionary;

namespace Otomasyon.Modules.Catalog.Tests.Equivalence;

/// <summary>
/// Trade codes as the brands and the market write them, read with the shipped seed (review 07, domain findings and
/// the owner's tables). An expected value is the key, or <c>?</c> for Belirsiz, or <c>?TOKEN</c> for Belirsiz with
/// TOKEN as the one undefined affix the Tanımsız Ekler queue shows.
/// </summary>
public sealed class TradeCodeTests
{
    public static TheoryData<string, string, string, string> Codes() => new()
    {
        // Snap ring with shields written together (review I1; owner's table, "İki taraf kapak + segman").
        { "Rulman/Sabit Bilyalı", "NSK", "6305ZZNR", "6305|KAPAK-2+SEGMAN" },
        { "Rulman/Sabit Bilyalı", "NTN", "6305ZZNR", "6305|KAPAK-2+SEGMAN" },
        { "Rulman/Sabit Bilyalı", "Koyo", "6305ZZNR", "6305|KAPAK-2+SEGMAN" },
        { "Rulman/Sabit Bilyalı", "ORS", "6305 ZZNR", "6305|KAPAK-2+SEGMAN" },
        { "Rulman/Sabit Bilyalı", "ORS", "6305 ZZ NR", "6305|KAPAK-2+SEGMAN" },
        { "Rulman/Sabit Bilyalı", "Nachi", "6305ZZENR", "6305|KAPAK-2+SEGMAN" },
        { "Rulman/Sabit Bilyalı", "SKF", "6305-2ZNR", "6305|KAPAK-2+SEGMAN" },
        { "Rulman/Sabit Bilyalı", "FAG", "6305-2ZR-NR", "6305|KAPAK-2+SEGMAN" },
        { "Rulman/Sabit Bilyalı", "FAG", "6305-C-2Z-NR", "6305|KAPAK-2+SEGMAN" },

        // Digits written together with the affix (review I2): one clean cut is taken, two clean cuts are Belirsiz.
        { "Rulman/Sabit Bilyalı", "ORS", "62042RS", "6204|MUHUR-2" },
        { "Rulman/Sabit Bilyalı", "ORS", "63052RS", "6305|MUHUR-2" },
        { "Rulman/Sabit Bilyalı", "ORS", "160022RS", "16002|MUHUR-2" },
        { "Rulman/Sabit Bilyalı", "ORS", "6204ZZ", "6204|KAPAK-2" },
        { "Rulman/Sabit Bilyalı", "ORS", "608ZZ", "608|KAPAK-2" },
        { "Rulman/Sabit Bilyalı", "ORS", "6082RS", "?" },
        { "Rulman/Sabit Bilyalı", "ORS", "6262RS", "?" },
        { "Rulman/Sabit Bilyalı", "ORS", "63002RS", "?" },
        { "Rulman/Sabit Bilyalı", "ORS", "62/222RS", "?" },
        { "Rulman/Sabit Bilyalı", "ORS", "62202RS", "?" },
        { "Rulman/Oynak Bilyalı", "NSK", "22062RS", "?" },
        { "Rulman/Eğik Bilyalı", "NSK", "52062RS", "?" },
        { "Rulman/Oynak Makaralı", "NSK", "22210EAE4", "22210|" },
        { "Rulman/Sabit Bilyalı", "ORS", "62/22 2RS", "62/22|MUHUR-2" },

        // Thin sections written together (fix-round review N2): 681 + 2ZZ needs two tokens, 6812 + ZZ one, so 6812 wins.
        { "Rulman/Sabit Bilyalı", "NSK", "6812ZZ", "61812|KAPAK-2" },
        { "Rulman/Sabit Bilyalı", "NTN", "6822ZZ", "61822|KAPAK-2" },
        { "Rulman/Sabit Bilyalı", "NSK", "6912ZZ", "61912|KAPAK-2" },
        { "Rulman/Sabit Bilyalı", "NSK", "6912ZZC3", "61912|C3+KAPAK-2" },

        // Five-digit families the first list missed (review M2) and the 68/69 rules past the slash (review M3).
        { "Rulman/Sabit Bilyalı", "SKF", "16101", "16101|" },
        { "Rulman/Sabit Bilyalı", "ORS", "16100 2RS", "16100|MUHUR-2" },
        { "Rulman/Oynak Bilyalı", "SKF", "11206 TN9", "11206|" },
        { "Rulman/Oynak Bilyalı", "ORS", "11306", "11306|" },
        { "Rulman/Sabit Bilyalı", "NSK", "68/500", "618/500|" },
        { "Rulman/Sabit Bilyalı", "SKF", "618/500", "618/500|" },
        { "Rulman/Sabit Bilyalı", "NSK", "69/530 ZZ", "619/530|KAPAK-2" },

        // Seals and clearances the brands write (review I6; research 3, owner's table).
        { "Rulman/Sabit Bilyalı", "Nachi", "6204-2NSE9", "6204|MUHUR-2" },
        { "Rulman/Sabit Bilyalı", "Nachi", "6204NSE9", "6204|MUHUR-1" },
        { "Rulman/Sabit Bilyalı", "Nachi", "6204-2NKE9", "6204|MUHUR-2-TEMASSIZ" },
        { "Rulman/Sabit Bilyalı", "Nachi", "6204NKE9", "6204|MUHUR-1-TEMASSIZ" },
        { "Rulman/Sabit Bilyalı", "NSK", "6204DDW", "6204|MUHUR-2" },
        { "Rulman/Sabit Bilyalı", "NSK", "6204ZZCM", "6204|CM+KAPAK-2" },
        { "Rulman/Sabit Bilyalı", "NSK", "6204DDUCM", "6204|CM+MUHUR-2" },
        { "Rulman/Sabit Bilyalı", "NTN", "6204LLUCM", "6204|CM+MUHUR-2" },
        { "Rulman/Sabit Bilyalı", "NTN", "6204C", "6204|" },
        { "Rulman/Sabit Bilyalı", "Koyo", "6205ZX", "6205|KAPAK-1" },
        { "Rulman/Sabit Bilyalı", "Koyo", "6205ZZX", "6205|KAPAK-2" },

        // Angular contact (owner's table: NSK B / BW 40°, NTN AD 25°, FAG -E 25°).
        { "Rulman/Eğik Bilyalı", "NSK", "7206BW", "7206|B40" },
        { "Rulman/Eğik Bilyalı", "SKF", "7206 BW", "7206|B40" },
        { "Rulman/Eğik Bilyalı", "ORS", "7206 BW", "7206|B40" },
        { "Rulman/Eğik Bilyalı", "NTN", "7206AD", "7206|A25" },
        { "Rulman/Eğik Bilyalı", "FAG", "7206-E-TVP", "7206|A25" },
        { "Rulman/Eğik Bilyalı", "NSK", "7206A5", "7206|A25" },

        // Tapered roller prefixes (research 6: NTN 4T- and ET-).
        { "Rulman/Konik Makaralı", "NTN", "ET-30206", "30206|" },
        { "Rulman/Konik Makaralı", "NTN", "4T-30206", "30206|" },

        // Units and accessories (owner's tables; S15 names KMT).
        { "Rulman/Yataklı Rulman", "SKF", "SY 25 TF", "SY25|" },
        { "Rulman/Yataklı Rulman", "SKF", "SY25TF", "SY25|" },
        { "Rulman/Yataklı Rulman", "SKF", "YAR 205-2F", "YAR205|" },
        { "Rulman/Yataklı Rulman", "ORS", "UCP 205", "UCP205|" },
        { "RulmanAksesuar", "SKF", "KMT 8", "KMT8|" },
        { "RulmanAksesuar", "SKF", "KM 8", "KM8|" },
        { "RulmanAksesuar", "SKF", "H 208", "H208|" },

        // S1 as seeded: W33 is neutral, so 22210 E and 22210 E W33 are one key (review M8).
        { "Rulman/Oynak Makaralı", "SKF", "22210 E", "22210|" },
        { "Rulman/Oynak Makaralı", "SKF", "22210 E W33", "22210|" },

        // Meanings neither the research note nor the owner's files confirm: Belirsiz, the queue shows the whole token.
        { "Rulman/Oynak Makaralı", "NSK", "22210EAXY9", "?XY9" },
        { "Rulman/Sabit Bilyalı", "SKF", "6204-2RSH/C3VT162", "?VT162" },
        { "Rulman/Sabit Bilyalı", "NTN", "6204ZZ/2AS", "?2AS" },
        { "Rulman/Eğik Bilyalı", "NSK", "7206BTYN", "?TYN" },
        { "Rulman/Oynak Makaralı", "Koyo", "22210RZW33", "?RZ" },
        { "Rulman/Oynak Makaralı", "NTN", "22210EAKD1C3", "?D1" },
        { "Rulman/Yataklı Rulman", "NTN", "UC205D1", "?D1" },
        { "Rulman/Sabit Bilyalı", "NSK", "6204DW", "?DW" },
        { "Rulman/Yataklı Rulman", "SKF", "SY 25 FM", "?FM" },
        { "Rulman/Eğik Bilyalı", "SKF", "7206 BEGAP", "?" },
        { "Rulman/Sabit Bilyalı", "ORS", "6205 DV", "?DV" },
    };

    [Theory]
    [MemberData(nameof(Codes))]
    public void A_trade_code_reads_as_expected_with_the_shipped_seed(string category, string brand, string designation, string expected)
    {
        var parsed = DesignationParser.Parse(
            designation, SeedDictionary.CategoryKeys[category], SeedDictionary.AllBrands.Single(b => b.Value == brand).Key, SeedDictionary.Seeded);
        var undefined = parsed.Affixes.Where(a => a.Entry is null).Select(a => a.Token).ToList();

        if (!expected.StartsWith('?'))
        {
            Assert.True(parsed.Status == ParseStatus.Parsed, $"{designation}: {parsed.Reason}");
            Assert.Equal(expected, parsed.Key);
        }
        else
        {
            Assert.Equal(ParseStatus.Ambiguous, parsed.Status);
            if (expected.Length > 1)
            {
                Assert.Equal([expected[1..]], undefined);
            }
        }
    }
}
