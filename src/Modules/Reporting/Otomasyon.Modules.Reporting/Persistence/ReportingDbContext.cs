using Microsoft.EntityFrameworkCore;

namespace Otomasyon.Modules.Reporting.Persistence;

/// <summary>
/// The Reporting module's read model (issue 15, ADR 0013): keyless entities over the read-only views of the
/// <c>reporting</c> schema. Nothing is ever written through it; queries run with no tracking.
/// </summary>
internal sealed class ReportingDbContext(DbContextOptions<ReportingDbContext> options) : DbContext(options)
{
    public const string Schema = "reporting";

    protected override void OnModelCreating(ModelBuilder builder)
    {
        builder.HasDefaultSchema(Schema);
    }
}
