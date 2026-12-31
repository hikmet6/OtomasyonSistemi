using System.Globalization;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Otomasyon.Infrastructure.Persistence;
using Otomasyon.Modules.Catalog.Belts;
using Otomasyon.Modules.Catalog.Equivalence;

namespace Otomasyon.Modules.Catalog.Persistence;

internal sealed class CatalogDbContext(DbContextOptions<CatalogDbContext> options) : DbContext(options)
{
    public const string Schema = "catalog";

    public DbSet<Unit> Units => Set<Unit>();

    public DbSet<Brand> Brands => Set<Brand>();

    public DbSet<Category> Categories => Set<Category>();

    public DbSet<CategoryCounter> CategoryCounters => Set<CategoryCounter>();

    public DbSet<AttributeDefinition> AttributeDefinitions => Set<AttributeDefinition>();

    public DbSet<BaseCode> BaseCodes => Set<BaseCode>();

    public DbSet<BaseCodeValue> BaseCodeValues => Set<BaseCodeValue>();

    public DbSet<BeltProfile> BeltProfiles => Set<BeltProfile>();

    public DbSet<BeltProfileEquivalence> BeltProfileEquivalences => Set<BeltProfileEquivalence>();

    public DbSet<BeltSpec> BeltSpecs => Set<BeltSpec>();

    public DbSet<Product> Products => Set<Product>();

    public DbSet<ProductAffix> ProductAffixes => Set<ProductAffix>();

    public DbSet<AffixDefinition> AffixDefinitions => Set<AffixDefinition>();

    public DbSet<EquivalenceClassRelation> EquivalenceClassRelations => Set<EquivalenceClassRelation>();

    public DbSet<BaseCodeAlias> BaseCodeAliases => Set<BaseCodeAlias>();

    public DbSet<BaseCodeRule> CodeRules => Set<BaseCodeRule>();

    public DbSet<EquivalenceOverride> EquivalenceOverrides => Set<EquivalenceOverride>();

    public DbSet<EquivalenceGroup> EquivalenceGroups => Set<EquivalenceGroup>();

    public DbSet<EquivalenceState> EquivalenceStates => Set<EquivalenceState>();

    public DbSet<EquivalenceReach> EquivalenceReaches => Set<EquivalenceReach>();

    /// <summary>
    /// The next internal-code number of a category. One UPDATE ... OUTPUT takes the row lock and reads the new
    /// value in a single statement, so however many requests race, each gets a different number. A category written
    /// without its counter row (outside the category writer) gets one first, by one atomic INSERT ... WHERE NOT EXISTS;
    /// when two requests insert it at once, the loser's primary-key violation is ignored and both go on to the UPDATE.
    /// </summary>
    public async Task<int> NextNumberAsync(Guid categoryId, CancellationToken cancellationToken)
    {
        await Database.OpenConnectionAsync(cancellationToken);
        try
        {
            if (await TakeNumberAsync(categoryId, cancellationToken) is { } number)
            {
                return number;
            }

            await AddCounterAsync(categoryId, cancellationToken);
            return await TakeNumberAsync(categoryId, cancellationToken)
                ?? throw new InvalidOperationException($"Category {categoryId} has no counter row.");
        }
        finally
        {
            await Database.CloseConnectionAsync();
        }
    }

    /// <summary>
    /// <paramref name="count"/> numbers of a category in one statement (issue 13's bulk write): the counter moves by the
    /// count under its row lock and the block below the new value is the caller's. Outside a transaction the block is
    /// taken for good: when the cards are not saved, their numbers are skipped (gaps), never given twice.
    /// </summary>
    public async Task<IReadOnlyList<int>> NextNumbersAsync(Guid categoryId, int count, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(count);
        await Database.OpenConnectionAsync(cancellationToken);
        try
        {
            if (await TakeNumberAsync(categoryId, cancellationToken, count) is not { } last)
            {
                await AddCounterAsync(categoryId, cancellationToken);
                last = await TakeNumberAsync(categoryId, cancellationToken, count)
                    ?? throw new InvalidOperationException($"Category {categoryId} has no counter row.");
            }

            return [.. Enumerable.Range(last - count + 1, count)];
        }
        finally
        {
            await Database.CloseConnectionAsync();
        }
    }

    private async Task<int?> TakeNumberAsync(Guid categoryId, CancellationToken cancellationToken, int count = 1)
    {
        await using var command = CounterCommand(
            $"UPDATE [{Schema}].[CategoryCounters] SET [LastNumber] = [LastNumber] + {count.ToString(CultureInfo.InvariantCulture)} OUTPUT inserted.[LastNumber] WHERE [CategoryId] = @id",
            categoryId);
        var number = await command.ExecuteScalarAsync(cancellationToken);
        return number is null ? null : Convert.ToInt32(number, CultureInfo.InvariantCulture);
    }

    private async Task AddCounterAsync(Guid categoryId, CancellationToken cancellationToken)
    {
        await using var command = CounterCommand(
            $"INSERT INTO [{Schema}].[CategoryCounters] ([CategoryId], [LastNumber]) SELECT @id, 0 " +
            $"WHERE NOT EXISTS (SELECT 1 FROM [{Schema}].[CategoryCounters] WITH (UPDLOCK, HOLDLOCK) WHERE [CategoryId] = @id)",
            categoryId);
        try
        {
            await command.ExecuteNonQueryAsync(cancellationToken);
        }
        catch (SqlException exception) when (SqlErrors.IsUniqueViolation(exception))
        {
            // Another request opened the counter row between the check and the insert: it is there now.
        }
    }

    private System.Data.Common.DbCommand CounterCommand(string sql, Guid categoryId)
    {
        var command = Database.GetDbConnection().CreateCommand();
        command.CommandText = sql;
        command.Transaction = Database.CurrentTransaction?.GetDbTransaction();
        var id = command.CreateParameter();
        id.ParameterName = "@id";
        id.Value = categoryId;
        command.Parameters.Add(id);
        return command;
    }

    /// <summary>
    /// A unique search-key index skips the empty key: rows written before the key existed carry it until the
    /// startup backfill (<see cref="CatalogModule.InitializeCatalogModuleAsync"/>) folds their names. A name is never
    /// empty, so every saved row is covered.
    /// </summary>
    private const string FoldedKeysOnly = "[NameSearchKey] <> N''";

    protected override void OnModelCreating(ModelBuilder builder)
    {
        builder.HasDefaultSchema(Schema);

        builder.Entity<Unit>(unit =>
        {
            unit.HasKey(u => u.Id);
            unit.Property(u => u.Id).ValueGeneratedNever();
            unit.Property(u => u.Name).HasMaxLength(DefinitionRules.NameLength).IsRequired();
            unit.Property(u => u.Symbol).HasMaxLength(DefinitionRules.SymbolLength).IsRequired();
            unit.Property(u => u.NameSearchKey).HasMaxLength(DefinitionRules.NameLength).IsRequired();
            unit.Property(u => u.RowVersion).IsRowVersion();
            unit.HasIndex(u => new { u.CompanyId, u.NameSearchKey }).IsUnique().HasFilter(FoldedKeysOnly);
        });

        builder.Entity<Brand>(brand =>
        {
            brand.HasKey(b => b.Id);
            brand.Property(b => b.Id).ValueGeneratedNever();
            brand.Property(b => b.Name).HasMaxLength(DefinitionRules.NameLength).IsRequired();
            brand.Property(b => b.NameSearchKey).HasMaxLength(DefinitionRules.NameLength).IsRequired();
            brand.Property(b => b.RowVersion).IsRowVersion();
            brand.HasIndex(b => new { b.CompanyId, b.NameSearchKey }).IsUnique().HasFilter(FoldedKeysOnly);
        });

        builder.Entity<Category>(category =>
        {
            category.HasKey(c => c.Id);
            category.Property(c => c.Id).ValueGeneratedNever();
            category.Property(c => c.Name).HasMaxLength(DefinitionRules.NameLength).IsRequired();
            category.Property(c => c.NameSearchKey).HasMaxLength(DefinitionRules.NameLength).IsRequired();
            category.HasIndex(c => c.NameSearchKey);
            category.Property(c => c.CodePrefix).HasMaxLength(CategoryRules.PrefixMaxLength).IsRequired();
            category.Property(c => c.RowVersion).IsRowVersion();
            category.HasIndex(c => new { c.CompanyId, c.CodePrefix }).IsUnique();
            category.HasOne<Category>().WithMany().HasForeignKey(c => c.ParentId).OnDelete(DeleteBehavior.Restrict);
            category.HasMany(c => c.Attributes).WithOne().HasForeignKey(a => a.CategoryId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<CategoryCounter>(counter =>
        {
            counter.HasKey(c => c.CategoryId);
            counter.HasOne<Category>().WithOne().HasForeignKey<CategoryCounter>(c => c.CategoryId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<AttributeDefinition>(attribute =>
        {
            attribute.HasKey(a => a.Id);
            attribute.Property(a => a.Id).ValueGeneratedNever();
            attribute.Property(a => a.Name).HasMaxLength(DefinitionRules.NameLength).IsRequired();
            attribute.Property(a => a.Unit).HasMaxLength(DefinitionRules.SymbolLength);
        });

        builder.Entity<BaseCode>(baseCode =>
        {
            baseCode.HasKey(b => b.Id);
            baseCode.Property(b => b.RowVersion).IsRowVersion();
            baseCode.Property(b => b.Id).ValueGeneratedNever();
            baseCode.Property(b => b.Code).HasMaxLength(BaseCodeRules.CodeLength).IsRequired();
            baseCode.Property(b => b.CanonicalCode).HasMaxLength(BaseCodeRules.CodeLength).IsRequired();
            baseCode.HasIndex(b => new { b.CompanyId, b.CategoryId, b.CanonicalCode }).IsUnique();
            baseCode.HasOne<Category>().WithMany().HasForeignKey(b => b.CategoryId).OnDelete(DeleteBehavior.Restrict);
            baseCode.HasMany(b => b.Values).WithOne().HasForeignKey(v => v.BaseCodeId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<BaseCodeValue>(value =>
        {
            value.HasKey(v => new { v.BaseCodeId, v.AttributeId });
            value.Property(v => v.NumberValue).HasPrecision(18, 4);
            value.Property(v => v.TextValue).HasMaxLength(BaseCodeRules.TextValueLength);
            value.HasOne<AttributeDefinition>().WithMany().HasForeignKey(v => v.AttributeId).OnDelete(DeleteBehavior.Restrict);
            // Numeric values are searched by range, attribute by attribute.
            value.HasIndex(v => new { v.AttributeId, v.NumberValue });
        });

        builder.Entity<Product>(product =>
        {
            product.HasKey(p => p.Id);
            product.Property(p => p.Id).ValueGeneratedNever();
            // Set by the card writer on every save, not by SQL Server: the recompute and other bulk writes of engine fields
            // must not make an open editor stale (review 07 I1).
            product.Property(p => p.RowVersion).IsConcurrencyToken().HasMaxLength(ProductRules.RowVersionLength).IsFixedLength()
                .HasDefaultValueSql("CAST(CRYPT_GEN_RANDOM(8) AS binary(8))");
            product.Property(p => p.InternalCode).HasMaxLength(ProductRules.InternalCodeLength).IsRequired();
            product.Property(p => p.Designation).HasMaxLength(ProductRules.DesignationLength).IsRequired();
            product.Property(p => p.NormalizedDesignation).HasMaxLength(ProductRules.DesignationLength).IsRequired();
            product.Property(p => p.Name).HasMaxLength(ProductRules.NameLength).IsRequired();
            product.Property(p => p.NameSearchKey).HasMaxLength(ProductRules.NameLength).IsRequired();
            product.HasIndex(p => p.NameSearchKey);
            product.Property(p => p.ListPrice).HasPrecision(18, 4);
            product.Property(p => p.Currency).HasMaxLength(3);
            product.Property(p => p.Note).HasMaxLength(ProductRules.NoteLength);
            product.HasIndex(p => new { p.CompanyId, p.InternalCode }).IsUnique();
            product.HasIndex(p => p.NormalizedDesignation);
            product.HasIndex(p => p.BaseCodeId);
            product.HasOne<Category>().WithMany().HasForeignKey(p => p.CategoryId).OnDelete(DeleteBehavior.Restrict);
            product.HasOne<BaseCode>().WithMany().HasForeignKey(p => p.BaseCodeId).OnDelete(DeleteBehavior.Restrict);
            product.HasOne<Brand>().WithMany().HasForeignKey(p => p.BrandId).OnDelete(DeleteBehavior.Restrict);
            product.HasOne<Unit>().WithMany().HasForeignKey(p => p.UnitId).OnDelete(DeleteBehavior.Restrict);
            product.HasMany(p => p.Barcodes).WithOne().HasForeignKey(b => b.ProductId).OnDelete(DeleteBehavior.Cascade);
            product.HasMany(p => p.AltCodes).WithOne().HasForeignKey(a => a.ProductId).OnDelete(DeleteBehavior.Cascade);
            product.HasMany(p => p.Units).WithOne().HasForeignKey(u => u.ProductId).OnDelete(DeleteBehavior.Cascade);
            product.HasMany(p => p.LocationLevels).WithOne().HasForeignKey(l => l.ProductId).OnDelete(DeleteBehavior.Cascade);
            product.Property(p => p.EquivalenceKey).HasMaxLength(EquivalenceRules.KeyLength);
            product.Property(p => p.EquivalenceBase).HasMaxLength(EquivalenceRules.BaseLength);
            product.HasIndex(p => new { p.CompanyId, p.EquivalenceRootCategoryId, p.EquivalenceKey }).HasFilter("[EquivalenceKey] IS NOT NULL");
            product.HasIndex(p => new { p.CompanyId, p.EquivalenceRootCategoryId, p.EquivalenceBase });
            // The recompute reads the cards whose key is older than the current version.
            product.HasIndex(p => p.KeyVersion);
            product.HasOne<EquivalenceGroup>().WithMany().HasForeignKey(p => p.EquivalenceGroupId).OnDelete(DeleteBehavior.SetNull);
            product.HasMany(p => p.Affixes).WithOne().HasForeignKey(a => a.ProductId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<ProductAffix>(affix =>
        {
            affix.HasKey(a => new { a.ProductId, a.Ordinal });
            affix.Property(a => a.Token).HasMaxLength(EquivalenceRules.ProductTokenLength).IsRequired();
            affix.Property(a => a.ClassCodes).HasMaxLength(EquivalenceRules.ClassCodesLength).IsRequired();
            affix.HasOne<AffixDefinition>().WithMany().HasForeignKey(a => a.AffixDefinitionId).OnDelete(DeleteBehavior.SetNull);
            // The undefined-affix queue groups the rows without a dictionary entry by token.
            affix.HasIndex(a => new { a.AffixDefinitionId, a.Token });
        });

        builder.Entity<AffixDefinition>(affix =>
        {
            affix.HasKey(a => a.Id);
            affix.Property(a => a.Id).ValueGeneratedNever();
            affix.Property(a => a.RowVersion).IsRowVersion();
            affix.Property(a => a.Token).HasMaxLength(EquivalenceRules.TokenLength).IsRequired();
            affix.Property(a => a.ClassCodes).HasMaxLength(EquivalenceRules.ClassCodesLength).IsRequired();
            affix.Property(a => a.Description).HasMaxLength(EquivalenceRules.DescriptionLength);
            affix.Ignore(a => a.Classes);
            affix.HasIndex(a => new { a.CompanyId, a.CategoryId, a.Position, a.Token, a.BrandId }).IsUnique().HasFilter("[BrandId] IS NOT NULL");
            affix.HasIndex(a => new { a.CompanyId, a.CategoryId, a.Position, a.Token })
                .IsUnique().HasFilter("[BrandId] IS NULL").HasDatabaseName("IX_AffixDefinitions_CompanyId_CategoryId_Position_Token_NoBrand");
            affix.HasOne<Category>().WithMany().HasForeignKey(a => a.CategoryId).OnDelete(DeleteBehavior.Restrict);
            affix.HasOne<Brand>().WithMany().HasForeignKey(a => a.BrandId).OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<EquivalenceClassRelation>(relation =>
        {
            relation.HasKey(r => r.Id);
            relation.Property(r => r.Id).ValueGeneratedNever();
            relation.Property(r => r.ClassA).HasMaxLength(EquivalenceRules.ClassLength).IsRequired();
            relation.Property(r => r.ClassB).HasMaxLength(EquivalenceRules.ClassLength).IsRequired();
            relation.Property(r => r.Note).HasMaxLength(EquivalenceRules.NoteLength);
            relation.HasIndex(r => new { r.CompanyId, r.ClassA, r.ClassB }).IsUnique();
            relation.ToTable(t => t.HasCheckConstraint("CK_EquivalenceClassRelations_Ordered", "[ClassA] COLLATE Latin1_General_BIN2 < [ClassB] COLLATE Latin1_General_BIN2"));
        });

        builder.Entity<BaseCodeAlias>(alias =>
        {
            alias.HasKey(a => a.Id);
            alias.Property(a => a.Id).ValueGeneratedNever();
            alias.Property(a => a.RowVersion).IsRowVersion();
            alias.Property(a => a.FromCode).HasMaxLength(BaseCodeRules.CodeLength).IsRequired();
            alias.Property(a => a.ToCode).HasMaxLength(BaseCodeRules.CodeLength).IsRequired();
            alias.Property(a => a.Note).HasMaxLength(EquivalenceRules.NoteLength);
            alias.HasIndex(a => new { a.CompanyId, a.CategoryId, a.FromCode }).IsUnique();
            alias.HasOne<Category>().WithMany().HasForeignKey(a => a.CategoryId).OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<BaseCodeRule>(rule =>
        {
            rule.ToTable("BaseCodeRules");
            rule.HasKey(r => r.Id);
            rule.Property(r => r.Id).ValueGeneratedNever();
            rule.Property(r => r.RowVersion).IsRowVersion();
            rule.Property(r => r.FromPattern).HasMaxLength(EquivalenceRules.PatternLength).IsRequired();
            rule.Property(r => r.ToPattern).HasMaxLength(EquivalenceRules.PatternLength).IsRequired();
            rule.Property(r => r.Note).HasMaxLength(EquivalenceRules.NoteLength);
            rule.HasIndex(r => new { r.CompanyId, r.CategoryId, r.FromPattern }).IsUnique();
            rule.HasOne<Category>().WithMany().HasForeignKey(r => r.CategoryId).OnDelete(DeleteBehavior.Restrict);
        });

        // Two foreign keys to the same table cannot both cascade in SQL Server; cards are deactivated, never deleted.
        builder.Entity<EquivalenceOverride>(pair =>
        {
            pair.HasKey(o => o.Id);
            pair.Property(o => o.Id).ValueGeneratedNever();
            pair.Property(o => o.RowVersion).IsRowVersion();
            pair.Property(o => o.Note).HasMaxLength(EquivalenceRules.NoteLength);
            pair.HasIndex(o => new { o.ProductAId, o.ProductBId }).IsUnique();
            pair.HasIndex(o => o.ProductBId);
            pair.HasOne<Product>().WithMany().HasForeignKey(o => o.ProductAId).OnDelete(DeleteBehavior.Restrict);
            pair.HasOne<Product>().WithMany().HasForeignKey(o => o.ProductBId).OnDelete(DeleteBehavior.Restrict);
            pair.ToTable(t => t.HasCheckConstraint("CK_EquivalenceOverrides_Ordered", "[ProductAId] < [ProductBId]"));
        });

        builder.Entity<EquivalenceGroup>(group =>
        {
            group.HasKey(g => g.Id);
            group.Property(g => g.Id).ValueGeneratedNever();
            group.Property(g => g.RowVersion).IsRowVersion();
            group.Property(g => g.Name).HasMaxLength(EquivalenceRules.GroupNameLength).IsRequired();
            group.Property(g => g.NameSearchKey).HasMaxLength(EquivalenceRules.GroupNameLength).IsRequired();
            group.HasIndex(g => new { g.CompanyId, g.NameSearchKey }).IsUnique();
            group.Property(g => g.Note).HasMaxLength(EquivalenceRules.NoteLength);
        });

        builder.Entity<EquivalenceState>(state =>
        {
            state.HasKey(s => s.Id);
            state.Property(s => s.Id).ValueGeneratedNever();
            state.HasData(new EquivalenceState { Id = EquivalenceState.SingleId, Version = 0 });
        });

        // One row per (category, brand) pair; the nulls (every category, every brand) are one pair too, so the index has no filter.
        builder.Entity<EquivalenceReach>(reach =>
        {
            reach.HasKey(r => r.Id);
            reach.HasIndex(r => new { r.CategoryId, r.BrandId }).IsUnique().HasFilter(null).IncludeProperties(r => r.Version);
        });

        // A barcode belongs to one card only: the unique index is what makes two simultaneous saves safe.
        builder.Entity<ProductBarcode>(barcode =>
        {
            barcode.HasKey(b => b.Id);
            barcode.Property(b => b.Id).ValueGeneratedNever();
            barcode.Property(b => b.Barcode).HasMaxLength(ProductRules.BarcodeLength).IsRequired();
            barcode.HasIndex(b => b.Barcode).IsUnique();
        });

        builder.Entity<ProductAltCode>(altCode =>
        {
            altCode.HasKey(a => a.Id);
            altCode.Property(a => a.Id).ValueGeneratedNever();
            altCode.Property(a => a.Code).HasMaxLength(ProductRules.AltCodeLength).IsRequired();
            altCode.Property(a => a.NormalizedCode).HasMaxLength(ProductRules.AltCodeLength).IsRequired();
            altCode.HasIndex(a => a.NormalizedCode);
        });

        builder.Entity<ProductUnitLink>(link =>
        {
            link.HasKey(u => new { u.ProductId, u.UnitId });
            link.Property(u => u.Factor).HasPrecision(18, 6);
            link.HasOne<Unit>().WithMany().HasForeignKey(u => u.UnitId).OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<ProductLocationLevel>(level =>
        {
            level.HasKey(l => new { l.ProductId, l.BranchId });
            level.Property(l => l.Min).HasPrecision(18, 4);
            level.Property(l => l.Max).HasPrecision(18, 4);
        });

        builder.Entity<BeltProfile>(profile =>
        {
            profile.HasKey(p => p.Id);
            profile.Property(p => p.Id).ValueGeneratedNever();
            profile.Property(p => p.RowVersion).IsRowVersion();
            profile.Property(p => p.Code).HasMaxLength(BeltProfileRules.CodeLength).IsRequired();
            profile.Property(p => p.CanonicalCode).HasMaxLength(BeltProfileRules.CodeLength).IsRequired();
            profile.HasIndex(p => new { p.CompanyId, p.CanonicalCode }).IsUnique();
            profile.Property(p => p.TopWidthMm).HasPrecision(6, 2);
            profile.Property(p => p.HeightMm).HasPrecision(6, 2);
            profile.Property(p => p.EffectiveOffsetMm).HasPrecision(7, 2);
            profile.Property(p => p.OuterOffsetMm).HasPrecision(7, 2);
            profile.Property(p => p.Note).HasMaxLength(BeltProfileRules.NoteLength);
        });

        // Two foreign keys to the same table cannot both cascade in SQL Server; deleting a profile removes its pairs first.
        builder.Entity<BeltProfileEquivalence>(pair =>
        {
            pair.HasKey(e => new { e.ProfileAId, e.ProfileBId });
            pair.HasOne<BeltProfile>().WithMany().HasForeignKey(e => e.ProfileAId).OnDelete(DeleteBehavior.Restrict);
            pair.HasOne<BeltProfile>().WithMany().HasForeignKey(e => e.ProfileBId).OnDelete(DeleteBehavior.Restrict);
            pair.ToTable(t => t.HasCheckConstraint("CK_BeltProfileEquivalences_Ordered", "[ProfileAId] < [ProfileBId]"));
        });

        builder.Entity<BeltSpec>(spec =>
        {
            spec.HasKey(s => s.BaseCodeId);
            spec.HasOne<BaseCode>().WithOne(b => b.Belt).HasForeignKey<BeltSpec>(s => s.BaseCodeId).OnDelete(DeleteBehavior.Cascade);
            spec.HasOne(s => s.Profile).WithMany().HasForeignKey(s => s.ProfileId).OnDelete(DeleteBehavior.Restrict);
            // A size or belt-code search picks the profiles first, then the length.
            spec.HasIndex(s => new { s.ProfileId, s.ReferenceLengthMm });
        });
    }
}
