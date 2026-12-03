using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Catalog.Writing;
using Otomasyon.Modules.Identity.Contracts;

namespace Otomasyon.Modules.Catalog.Belts;

/// <summary>Reads a belt text without saving anything: the live preview of the base-code screen.</summary>
internal static class BeltCodeEndpoints
{
    public static void Map(IEndpointRouteBuilder api) =>
        api.MapGroup("/belt-codes").MapGet("/parse", ParseAsync).RequireAuthorization(PermissionPolicy.For(CatalogPermissions.ProductsView));

    private static async Task<IResult> ParseAsync(string? text, BeltProfileSource profiles, CancellationToken cancellationToken) =>
        Results.Ok(Preview(BeltCodeParser.Parse(text, await profiles.GetAsync(cancellationToken))));

    internal static BeltCodePreview Preview(BeltParseResult result)
    {
        switch (result)
        {
            case ParsedBeltCode code:
                var profile = code.Profile;
                var lengths = BeltLength.AllTypes(code.ReferenceLengthMm, profile);
                return new BeltCodePreview(
                    BeltParseKind.Code, code.CanonicalCode, profile.Id, profile.Code, profile.Kind, profile.IsActive,
                    code.LengthMm, code.LengthType, code.LengthTypeExplicit, code.ReferenceLengthMm, profile.DefaultLengthType,
                    lengths.LiMm, lengths.LwMm, lengths.LaMm, code.RibCount, code.WidthMm,
                    Message: profile.IsActive ? null : BaseCodeWriter.PassiveMessage(profile));
            case BeltSizeQuery size:
                return new BeltCodePreview(
                    BeltParseKind.SizeQuery, SizeTopWidthMm: size.TopWidthMm, SizeLengthMm: size.LengthMm, Message: BaseCodeWriter.SizeQueryMessage);
            case InchDesignation inch:
                return new BeltCodePreview(
                    BeltParseKind.InchDesignation, ProfileId: inch.Profile.Id, ProfileCode: inch.Profile.Code, BeltKind: inch.Profile.Kind,
                    Message: BaseCodeWriter.InchMessage(inch));
            case UnrecognizedBeltCode unrecognized:
                return new BeltCodePreview(BeltParseKind.Unrecognized, Message: unrecognized.Reason);
            default:
                throw new InvalidOperationException("Unknown belt parse result.");
        }
    }
}
