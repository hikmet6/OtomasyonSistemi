using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Stock;

namespace Otomasyon.Modules.Inventory.Persistence;

internal sealed class InventoryDbContext(DbContextOptions<InventoryDbContext> options) : DbContext(options)
{
    public const string Schema = "inventory";

    /// <summary>The unique index on a location's codes; a duplicate code breaks it.</summary>
    public const string BranchCodeIndex = "IX_Bins_BranchId_Code";

    /// <summary>One balance per product, bin, batch, condition and document; a concurrent first entry of the same key breaks it.</summary>
    public const string QuantKeyIndex = "IX_StockQuants_Key";

    /// <summary>The stocked balances of a document (a reservation), found by the document alone.</summary>
    public const string DocumentStockIndex = "IX_StockQuants_Document_Stocked";

    /// <summary>One batch per product and fingerprint.</summary>
    public const string BatchFingerprintIndex = "IX_Batches_ProductId_Fingerprint";

    /// <summary>One movement per idempotency key.</summary>
    public const string IdempotencyIndex = "IX_StockMovements_CompanyId_IdempotencyKey";

    /// <summary>A movement is reversed at most once.</summary>
    public const string ReversalIndex = "IX_StockMovements_ReversesMovementId";

    /// <summary>The movements a user wrote, the latest first (Hareket Geçmişi's user filter, issue 15).</summary>
    public const string MovementUserIndex = "IX_StockMovements_CreatedBy_CreatedAt";

    public const string MovementBranchIndex = "IX_StockMovements_BranchId_CreatedAt";

    /// <summary>The goods a location took over by transfer, the latest first (T2-06, K3).</summary>
    public const string MovementTargetBranchIndex = "IX_StockMovements_ToBranchId_CreatedAt";

    /// <summary>The lines whose goods went to an order (T2-08): what a transfer brought is found from the order by it.</summary>
    public const string LineTargetDocumentIndex = "IX_StockMovementLines_ToOrder";

    public const string ConditionNameIndex ="IX_StorageConditions_CompanyId_SearchKey";

    public const string MovementsTrigger = "TR_StockMovements_Immutable";

    public const string LinesTrigger = "TR_StockMovementLines_Immutable";

    public const string BatchesTrigger = "TR_Batches_Immutable";

    public const string CostCorrectionsTrigger = "TR_BatchCostCorrections_Immutable";

    /// <summary>One correction per batch and sequence: two writes from the same price, one of them conflicts (T2-01, K10).</summary>
    public const string CostCorrectionSequenceIndex = "IX_BatchCostCorrections_BatchId_Sequence";

    /// <summary>One reason name per company and scope.</summary>
    public const string ReasonNameIndex = "IX_StockReasons_CompanyId_Scope_SearchKey";

    /// <summary>One count code per company.</summary>
    public const string CountCodeIndex = "IX_CountSessions_CompanyId_Code";

    /// <summary>At most one open count (Sayılıyor or Onay bekliyor) per shelf.</summary>
    public const string OpenCountIndex = "IX_CountSessions_OpenBin";

    /// <summary>The count code numbers (<c>SAY-000001</c>).</summary>
    public const string CountCodeSequence = "CountCodes";

    /// <summary>One receipt code per company.</summary>
    public const string ReceiptCodeIndex = "IX_GoodsReceipts_CompanyId_Code";

    /// <summary>The receipt code numbers (<c>MK-000001</c>).</summary>
    public const string ReceiptCodeSequence = "ReceiptCodes";

    /// <summary>One line per product, lot and condition in a receipt (T2-01, K3).</summary>
    public const string ReceiptLineKeyIndex = "IX_GoodsReceiptLines_ReceiptId_ProductId_LotNo_ConditionId";

    /// <summary>One discrepancy per line and kind (K8).</summary>
    public const string DiscrepancyLineIndex = "IX_GoodsReceiptDiscrepancies_LineId_Type";

    public DbSet<Bin> Bins => Set<Bin>();

    public DbSet<StorageCondition> StorageConditions => Set<StorageCondition>();

    public DbSet<Batch> Batches => Set<Batch>();

    public DbSet<BatchCostCorrection> BatchCostCorrections => Set<BatchCostCorrection>();

    public DbSet<StockQuant> StockQuants => Set<StockQuant>();

    public DbSet<StockMovement> StockMovements => Set<StockMovement>();

    public DbSet<StockMovementLine> StockMovementLines => Set<StockMovementLine>();

    public DbSet<CustomerOrder> CustomerOrders => Set<CustomerOrder>();

    public DbSet<StockReason> StockReasons => Set<StockReason>();

    public DbSet<CountSession> CountSessions => Set<CountSession>();

    public DbSet<CountLine> CountLines => Set<CountLine>();

    public DbSet<CountResult> CountResults => Set<CountResult>();

    public DbSet<GoodsReceipt> GoodsReceipts => Set<GoodsReceipt>();

    public DbSet<GoodsReceiptLine> GoodsReceiptLines => Set<GoodsReceiptLine>();

    public DbSet<GoodsReceiptDiscrepancy> GoodsReceiptDiscrepancies => Set<GoodsReceiptDiscrepancy>();

    /// <summary>The next count number (<c>SAY-000001</c>), the same way.</summary>
    public async Task<string> NextCountCodeAsync(CancellationToken cancellationToken) =>
        Counts.CountRules.CodeFor(await NextValueAsync(CountCodeSequence, cancellationToken));

    /// <summary>The next goods receipt number (<c>MK-000001</c>), the same way.</summary>
    public async Task<string> NextReceiptCodeAsync(CancellationToken cancellationToken) =>
        Receiving.ReceiptRules.CodeFor(await NextValueAsync(ReceiptCodeSequence, cancellationToken));

    internal async Task<long> NextValueAsync(string sequence, CancellationToken cancellationToken)
    {
        await Database.OpenConnectionAsync(cancellationToken);
        try
        {
            await using var command = Database.GetDbConnection().CreateCommand();
            command.CommandText = $"SELECT NEXT VALUE FOR [{Schema}].[{sequence}]";
            if (Database.CurrentTransaction is { } transaction)
            {
                command.Transaction = transaction.GetDbTransaction();
            }

            return Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken), System.Globalization.CultureInfo.InvariantCulture);
        }
        finally
        {
            await Database.CloseConnectionAsync();
        }
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        GuardLedger();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        GuardLedger();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    protected override void OnModelCreating(ModelBuilder builder)
    {
        builder.HasDefaultSchema(Schema);
        builder.HasSequence<long>(CountCodeSequence, Schema).StartsAt(1).IncrementsBy(1);
        builder.HasSequence<long>(ReceiptCodeSequence, Schema).StartsAt(1).IncrementsBy(1);

        builder.Entity<GoodsReceipt>(receipt =>
        {
            receipt.HasKey(r => r.Id);
            receipt.Property(r => r.Id).ValueGeneratedNever();
            receipt.Property(r => r.Code).HasMaxLength(Receiving.ReceiptRules.CodeLength).IsRequired();
            receipt.Property(r => r.ExternalNo).HasMaxLength(ReceiptLimits.ExternalNoLength);
            receipt.Property(r => r.Note).HasMaxLength(ReceiptLimits.NoteLength);
            receipt.Property(r => r.CancelReason).HasMaxLength(MovementRules.ReasonLength);
            receipt.Property(r => r.Status).HasConversion<byte>();
            receipt.Property(r => r.RowVersion).IsRowVersion();
            receipt.HasIndex(r => new { r.CompanyId, r.Code }).IsUnique().HasDatabaseName(ReceiptCodeIndex);
            receipt.HasIndex(r => new { r.BranchId, r.Status, r.CreatedAt });
            receipt.HasIndex(r => new { r.SupplierId, r.ArrivalDate });
        });

        builder.Entity<GoodsReceiptLine>(line =>
        {
            line.HasKey(l => l.Id);
            line.Property(l => l.Id).ValueGeneratedNever();
            line.Property(l => l.LotNo).HasMaxLength(MovementRules.LotLength);
            line.Property(l => l.DocumentQuantity).HasPrecision(18, 3);
            line.Property(l => l.CountedSound).HasPrecision(18, 3);
            line.Property(l => l.CountedDamaged).HasPrecision(18, 3);
            line.Property(l => l.UnitPrice).HasPrecision(18, 4);
            line.Property(l => l.Currency).HasMaxLength(3).IsFixedLength().IsUnicode(false);
            line.Property(l => l.Rate).HasPrecision(18, 6);
            line.Property(l => l.RowVersion).IsRowVersion();
            line.HasOne<GoodsReceipt>().WithMany().HasForeignKey(l => l.ReceiptId).OnDelete(DeleteBehavior.Restrict);
            line.HasOne<StorageCondition>().WithMany().HasForeignKey(l => l.ConditionId).OnDelete(DeleteBehavior.Restrict);
            // NULL lots are equal here (no filter): one line per product and condition without a lot, too.
            line.HasIndex(l => new { l.ReceiptId, l.ProductId, l.LotNo, l.ConditionId }).IsUnique().HasFilter(null).HasDatabaseName(ReceiptLineKeyIndex);
            // The open receipts that name a card (IStockUsage) and the in-control quantities.
            line.HasIndex(l => l.ProductId);
            line.ToTable(t => t.HasCheckConstraint(
                "CK_GoodsReceiptLines_Quantities",
                "[DocumentQuantity] >= 0 AND ([CountedSound] IS NULL OR [CountedSound] >= 0) AND ([CountedDamaged] IS NULL OR [CountedDamaged] >= 0)"));
        });

        builder.Entity<GoodsReceiptDiscrepancy>(discrepancy =>
        {
            discrepancy.HasKey(d => d.Id);
            discrepancy.Property(d => d.Id).ValueGeneratedNever();
            discrepancy.Property(d => d.Type).HasConversion<byte>();
            discrepancy.Property(d => d.Status).HasConversion<byte>();
            discrepancy.Property(d => d.Quantity).HasPrecision(18, 3);
            discrepancy.Property(d => d.Note).HasMaxLength(MovementRules.ReasonLength);
            discrepancy.Property(d => d.RowVersion).IsRowVersion();
            discrepancy.HasOne<GoodsReceipt>().WithMany().HasForeignKey(d => d.ReceiptId).OnDelete(DeleteBehavior.Restrict);
            discrepancy.HasOne<GoodsReceiptLine>().WithMany().HasForeignKey(d => d.LineId).OnDelete(DeleteBehavior.Restrict);
            discrepancy.HasIndex(d => new { d.LineId, d.Type }).IsUnique().HasDatabaseName(DiscrepancyLineIndex);
            discrepancy.HasIndex(d => new { d.ReceiptId, d.Status });
            discrepancy.ToTable(t => t.HasCheckConstraint("CK_GoodsReceiptDiscrepancies_Quantity", "[Quantity] > 0"));
        });

        PutawayModel.Configure(builder);
        PickingModel.Configure(builder);
        SaleModel.Configure(builder);
        CountTaskModel.Configure(builder);
        TransferModel.Configure(builder);
        DistributionListModel.Configure(builder);
        CountRoundModel.Configure(builder);
        NotificationModel.Configure(builder);

        builder.Entity<CountSession>(count =>
        {
            count.HasKey(c => c.Id);
            count.Property(c => c.Id).ValueGeneratedNever();
            count.Property(c => c.Code).HasMaxLength(Counts.CountRules.CodeLength).IsRequired();
            count.Property(c => c.Status).HasConversion<byte>();
            count.Property(c => c.Note).HasMaxLength(CountLimits.NoteLength);
            count.Property(c => c.ReturnNote).HasMaxLength(CountLimits.NoteLength);
            count.Property(c => c.ReasonText).HasMaxLength(MovementRules.ReasonLength);
            count.Property(c => c.ApprovalKey).HasMaxLength(MovementRules.KeyLength);
            // A shelf that was ever counted keeps its counts: it cannot be deleted (it has history anyway).
            count.HasOne<Bin>().WithMany().HasForeignKey(c => c.BinId).OnDelete(DeleteBehavior.Restrict);
            count.HasIndex(c => new { c.CompanyId, c.Code }).IsUnique().HasDatabaseName(CountCodeIndex);
            // One open count per shelf, whatever races: the start's lock update and this index agree.
            count.HasIndex(c => c.BinId).IsUnique()
                .HasFilter($"[Status] IN ({(byte)CountStatus.Counting}, {(byte)CountStatus.PendingApproval})").HasDatabaseName(OpenCountIndex);
            count.HasIndex(c => new { c.BranchId, c.Status, c.CreatedAt });
            // A shelf's last approved count ("Son sayım", the uncounted shelves).
            count.HasIndex(c => new { c.BinId, c.Status, c.ReviewedAt });
        });

        builder.Entity<CountLine>(line =>
        {
            line.HasKey(l => l.Id);
            line.Property(l => l.Id).ValueGeneratedNever();
            line.Property(l => l.Quantity).HasPrecision(18, 3);
            line.Property(l => l.EnteredQuantity).HasPrecision(18, 3);
            line.HasOne<CountSession>().WithMany().HasForeignKey(l => l.SessionId).OnDelete(DeleteBehavior.Restrict);
            line.HasOne<StorageCondition>().WithMany().HasForeignKey(l => l.ConditionId).OnDelete(DeleteBehavior.Restrict);
            line.HasIndex(l => l.SessionId);
            line.ToTable(t => t.HasCheckConstraint("CK_CountLines_Quantity", "[Quantity] > 0"));
        });

        builder.Entity<CountResult>(result =>
        {
            result.HasKey(r => new { r.SessionId, r.ProductId, r.ConditionId });
            result.Property(r => r.SystemQuantity).HasPrecision(18, 3);
            result.Property(r => r.CountedQuantity).HasPrecision(18, 3);
            result.HasOne<CountSession>().WithMany().HasForeignKey(r => r.SessionId).OnDelete(DeleteBehavior.Restrict);
            result.HasOne<StorageCondition>().WithMany().HasForeignKey(r => r.ConditionId).OnDelete(DeleteBehavior.Restrict);
            result.HasIndex(r => r.ProductId);
            result.ToTable(t => t.HasCheckConstraint("CK_CountResults_Quantities", "[SystemQuantity] >= 0 AND [CountedQuantity] >= 0"));
        });

        OrderModel.Configure(builder);

        builder.Entity<StockReason>(reason =>
        {
            reason.HasKey(r => r.Id);
            reason.Property(r => r.Id).ValueGeneratedNever();
            reason.Property(r => r.Name).HasMaxLength(Operations.StockReasonRules.NameLength).IsRequired();
            reason.Property(r => r.SearchKey).HasMaxLength(Operations.StockReasonRules.NameLength).IsRequired();
            reason.Property(r => r.Scope).HasConversion<byte>();
            reason.Property(r => r.RowVersion).IsRowVersion();
            reason.HasIndex(r => new { r.CompanyId, r.Scope, r.SearchKey }).IsUnique().HasDatabaseName(ReasonNameIndex);
        });

        builder.Entity<Bin>(bin =>
        {
            bin.HasKey(b => b.Id);
            bin.Property(b => b.Code).HasMaxLength(BinRules.CodeLength).IsRequired();
            // A binary collation keeps the database's order the ordinal order NaturalCode builds the key for; the default
            // collation would weigh '-' and '.' differently.
            bin.Property(b => b.SortKey).HasMaxLength(BinRules.SortKeyLength).IsRequired().UseCollation("Latin1_General_100_BIN2");
            bin.Property(b => b.Note).HasMaxLength(BinRules.NoteLength);
            bin.Property(b => b.RowVersion).IsConcurrencyToken().HasMaxLength(BinRules.RowVersionLength).IsFixedLength()
                .HasDefaultValueSql("CAST(CRYPT_GEN_RANDOM(8) AS binary(8))");
            bin.HasIndex(b => new { b.BranchId, b.Code }).IsUnique().HasDatabaseName(BranchCodeIndex);
            bin.HasIndex(b => new { b.BranchId, b.Kind, b.SortKey });
        });

        builder.Entity<StorageCondition>(condition =>
        {
            condition.HasKey(c => c.Id);
            condition.Property(c => c.Id).ValueGeneratedNever();
            condition.Property(c => c.Name).HasMaxLength(StorageConditionRules.NameLength).IsRequired();
            condition.Property(c => c.SearchKey).HasMaxLength(StorageConditionRules.NameLength).IsRequired();
            condition.Property(c => c.RowVersion).IsRowVersion();
            condition.HasIndex(c => new { c.CompanyId, c.SearchKey }).IsUnique().HasDatabaseName(ConditionNameIndex);
            condition.HasIndex(c => c.CompanyId).IsUnique().HasFilter("[IsDefault] = 1").HasDatabaseName("IX_StorageConditions_Default");
            condition.HasIndex(c => c.CompanyId).IsUnique().HasFilter("[IsUnspecified] = 1").HasDatabaseName("IX_StorageConditions_Unspecified");
            condition.ToTable(t => t.HasCheckConstraint(
                "CK_StorageConditions_Priority", $"[Priority] BETWEEN {StorageConditionRules.MinPriority} AND {StorageConditionRules.MaxPriority}"));
        });

        builder.Entity<Batch>(batch =>
        {
            batch.HasKey(b => b.Id);
            batch.Property(b => b.Id).ValueGeneratedNever();
            batch.Property(b => b.LotNo).HasMaxLength(MovementRules.LotLength);
            batch.Property(b => b.SourceDocumentKind).HasConversion<byte>();
            batch.Property(b => b.UnitCost).HasPrecision(BasePrice.Precision, BasePrice.Decimals);
            batch.Property(b => b.CostCurrency).HasMaxLength(3).IsFixedLength().IsUnicode(false);
            batch.Property(b => b.CostRate).HasPrecision(18, 6);
            batch.Property(b => b.Fingerprint).HasMaxLength(32).IsFixedLength().IsRequired();
            batch.HasIndex(b => new { b.ProductId, b.Fingerprint }).IsUnique().HasDatabaseName(BatchFingerprintIndex);
            batch.HasIndex(b => new { b.ProductId, b.ReceiptDate });
            batch.ToTable(t => t.HasTrigger(BatchesTrigger));
        });

        builder.Entity<BatchCostCorrection>(correction =>
        {
            correction.HasKey(c => c.Id);
            correction.Property(c => c.Id).ValueGeneratedNever();
            correction.Property(c => c.UnitCost).HasPrecision(BasePrice.Precision, BasePrice.Decimals);
            correction.Property(c => c.Currency).HasMaxLength(3).IsFixedLength().IsUnicode(false).IsRequired();
            correction.Property(c => c.Rate).HasPrecision(18, 6);
            correction.Property(c => c.PreviousUnitCost).HasPrecision(BasePrice.Precision, BasePrice.Decimals);
            correction.Property(c => c.PreviousCurrency).HasMaxLength(3).IsFixedLength().IsUnicode(false);
            correction.Property(c => c.PreviousRate).HasPrecision(18, 6);
            correction.HasOne<Batch>().WithMany().HasForeignKey(c => c.BatchId).OnDelete(DeleteBehavior.Restrict);
            correction.HasIndex(c => new { c.BatchId, c.Sequence }).IsUnique().HasDatabaseName(CostCorrectionSequenceIndex);
            correction.ToTable(t =>
            {
                t.HasTrigger(CostCorrectionsTrigger);
                t.HasCheckConstraint("CK_BatchCostCorrections_Values", "[Sequence] > 0 AND [UnitCost] >= 0");
            });
        });

        builder.Entity<StockQuant>(quant =>
        {
            quant.HasKey(q => q.Id);
            quant.Property(q => q.Id).ValueGeneratedNever();
            quant.Property(q => q.BinKind).HasConversion<byte>();
            quant.Property(q => q.DocumentKind).HasConversion<byte>();
            quant.Property(q => q.Quantity).HasPrecision(18, 3);
            quant.Property(q => q.RowVersion).IsRowVersion();
            quant.HasOne<Bin>().WithMany().HasForeignKey(q => q.BinId).OnDelete(DeleteBehavior.Restrict);
            quant.HasOne<Batch>().WithMany().HasForeignKey(q => q.BatchId).OnDelete(DeleteBehavior.Restrict);
            quant.HasOne<StorageCondition>().WithMany().HasForeignKey(q => q.ConditionId).OnDelete(DeleteBehavior.Restrict);
            quant.HasIndex(q => new { q.ProductId, q.BinId, q.BatchId, q.ConditionId, q.DocumentKind, q.DocumentId })
                .IsUnique().HasDatabaseName(QuantKeyIndex);
            // One scan answers a product's stock per location (search, issue 08).
            quant.HasIndex(q => q.ProductId).HasFilter("[Quantity] > 0").HasDatabaseName("IX_StockQuants_ProductId_Stocked")
                .IncludeProperties(q => new { q.BranchId, q.BinKind, q.ConditionId, q.Quantity });
            // A bin's contents and whether a bin holds stock.
            quant.HasIndex(q => q.BinId).HasFilter("[Quantity] > 0").HasDatabaseName("IX_StockQuants_BinId_Stocked")
                .IncludeProperties(q => new { q.ProductId, q.BatchId, q.ConditionId, q.Quantity });
            // What a document still holds: a reservation's Kalan and the repair of its open or closed state (ADR 0009).
            quant.HasIndex(q => new { q.DocumentKind, q.DocumentId }).HasFilter("[DocumentKind] <> 0 AND [Quantity] > 0")
                .HasDatabaseName(DocumentStockIndex).IncludeProperties(q => new { q.ProductId, q.Quantity });
            quant.ToTable(t => t.HasCheckConstraint("CK_StockQuants_Quantity", "[Quantity] >= 0"));
        });

        builder.Entity<StockMovement>(movement =>
        {
            movement.HasKey(m => m.Id);
            movement.Property(m => m.Id).ValueGeneratedNever();
            movement.Property(m => m.Kind).HasConversion<byte>();
            movement.Property(m => m.Reason).HasMaxLength(MovementRules.ReasonLength);
            movement.Property(m => m.Note).HasMaxLength(MovementRules.NoteLength);
            movement.Property(m => m.DocumentKind).HasConversion<byte>();
            movement.Property(m => m.IdempotencyKey).HasMaxLength(MovementRules.KeyLength);
            movement.Property(m => m.RequestHash).HasMaxLength(32).IsFixedLength();
            movement.HasMany(m => m.Lines).WithOne().HasForeignKey(l => l.MovementId).OnDelete(DeleteBehavior.Restrict);
            movement.HasIndex(m => new { m.CompanyId, m.IdempotencyKey }).IsUnique()
                .HasFilter("[IdempotencyKey] IS NOT NULL").HasDatabaseName(IdempotencyIndex);
            movement.HasIndex(m => m.ReversesMovementId).IsUnique().HasFilter("[ReversesMovementId] IS NOT NULL").HasDatabaseName(ReversalIndex);
            movement.HasIndex(m => m.CreatedAt);
            movement.HasIndex(m => new { m.DocumentKind, m.DocumentId });
            // A customer's last sale price (issue 11) and the customer reports of issue 15.
            movement.HasIndex(m => new { m.PartyId, m.CreatedAt }).HasFilter("[PartyId] IS NOT NULL");
            // Hareket Geçmişi's user filter (issue 15): who wrote what, the latest first.
            movement.HasIndex(m => new { m.CreatedBy, m.CreatedAt }).HasFilter("[CreatedBy] IS NOT NULL").HasDatabaseName(MovementUserIndex);
            // Hareket Geçmişi by location (issue 15, review 15 I-2): a location's movements, the latest first, with their writers.
            movement.HasIndex(m => new { m.BranchId, m.CreatedAt }).IsDescending(false, true).IncludeProperties(m => m.CreatedBy)
                .HasFilter("[BranchId] IS NOT NULL").HasDatabaseName(MovementBranchIndex);
            // The other side of a transfer's receipt (T2-06): few movements have one.
            movement.HasIndex(m => new { m.ToBranchId, m.CreatedAt }).IsDescending(false, true)
                .HasFilter("[ToBranchId] IS NOT NULL").HasDatabaseName(MovementTargetBranchIndex);
            movement.ToTable(t => t.HasTrigger(MovementsTrigger));
        });

        builder.Entity<StockMovementLine>(line =>
        {
            line.HasKey(l => l.Id);
            line.Property(l => l.Id).ValueGeneratedNever();
            line.Property(l => l.Quantity).HasPrecision(18, 3);
            line.Property(l => l.EnteredQuantity).HasPrecision(18, 3);
            line.Property(l => l.FromDocumentKind).HasConversion<byte>();
            line.Property(l => l.ToDocumentKind).HasConversion<byte>();
            line.Property(l => l.UnitPrice).HasPrecision(BasePrice.Precision, BasePrice.Decimals);
            line.Property(l => l.PriceCurrency).HasMaxLength(3).IsFixedLength().IsUnicode(false);
            line.Property(l => l.PriceRate).HasPrecision(18, 6);
            line.HasOne<Bin>().WithMany().HasForeignKey(l => l.FromBinId).OnDelete(DeleteBehavior.Restrict);
            line.HasOne<Bin>().WithMany().HasForeignKey(l => l.ToBinId).OnDelete(DeleteBehavior.Restrict);
            line.HasOne<Batch>().WithMany().HasForeignKey(l => l.BatchId).OnDelete(DeleteBehavior.Restrict);
            line.HasOne<StorageCondition>().WithMany().HasForeignKey(l => l.FromConditionId).OnDelete(DeleteBehavior.Restrict);
            line.HasOne<StorageCondition>().WithMany().HasForeignKey(l => l.ToConditionId).OnDelete(DeleteBehavior.Restrict);
            line.HasIndex(l => new { l.ProductId, l.Id });
            line.HasIndex(l => l.FromBinId).HasFilter("[FromBinId] IS NOT NULL");
            line.HasIndex(l => l.ToBinId).HasFilter("[ToBinId] IS NOT NULL");
            // What came into an order's areas, also under another document: a transfer taken over (T2-08).
            line.HasIndex(l => l.ToDocumentId).HasFilter("[ToDocumentKind] IN (1, 2)").HasDatabaseName(LineTargetDocumentIndex)
                .IncludeProperties(l => l.MovementId);
            line.HasIndex(l => new { l.MovementId, l.LineNo }).IsUnique();
            line.ToTable(t =>
            {
                t.HasTrigger(LinesTrigger);
                t.HasCheckConstraint("CK_StockMovementLines_Quantity", "[Quantity] > 0");
                t.HasCheckConstraint("CK_StockMovementLines_Place", "[FromBinId] IS NOT NULL OR [ToBinId] IS NOT NULL");
            });
        });
    }

    /// <summary>
    /// The ledger is append-only (ADR 0003), and so are batches, whose supplier, date and cost are the trace (S3): a changed or
    /// removed movement, line or batch fails the save before it reaches the database.
    /// </summary>
    private void GuardLedger()
    {
        foreach (var entry in ChangeTracker.Entries())
        {
            if (entry.Entity is StockMovement or StockMovementLine && entry.State is EntityState.Modified or EntityState.Deleted)
            {
                throw new InvalidOperationException("Stock movements cannot be changed or deleted; post a reversal instead.");
            }

            if (entry.Entity is Batch && entry.State is EntityState.Modified or EntityState.Deleted)
            {
                throw new InvalidOperationException("A batch cannot be changed or deleted; its supplier, date and cost are the trace.");
            }

            if (entry.Entity is BatchCostCorrection && entry.State is EntityState.Modified or EntityState.Deleted)
            {
                throw new InvalidOperationException("A cost correction cannot be changed or deleted; write a new one instead.");
            }

            if (entry.Entity is CustomerOrderEvent && entry.State is EntityState.Modified or EntityState.Deleted)
            {
                throw new InvalidOperationException("The history of an order cannot be changed or deleted.");
            }

            if (entry.Entity is DeliveryNote && entry.State is EntityState.Modified or EntityState.Deleted)
            {
                throw new InvalidOperationException("A delivery slip cannot be changed or deleted; undoing its movement marks it cancelled.");
            }

            if (entry.Entity is TransferDispatchSlip && entry.State is EntityState.Modified or EntityState.Deleted)
            {
                throw new InvalidOperationException("A dispatch slip cannot be changed or deleted; it went with the vehicle.");
            }

            if (entry.Entity is SalePriceCorrection && entry.State is EntityState.Modified or EntityState.Deleted)
            {
                throw new InvalidOperationException("A sale price correction cannot be changed or deleted; write a new one instead.");
            }
        }
    }
}
