using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Warehouse.Application.Common.Interfaces;
using Warehouse.Domain.Entities;
using Warehouse.Domain.Enums;
using Warehouse.Domain.Common;
using Warehouse.Infrastructure.Identity;
using Warehouse.Infrastructure.Persistence.Auditing;

namespace Warehouse.Infrastructure.Persistence;

public sealed class ApplicationDbContext
    : IdentityDbContext<ApplicationUser, IdentityRole<Guid>, Guid>
{
    private readonly ICurrentUserContext? _currentUserContext;
    private readonly TimeProvider _timeProvider;

    public ApplicationDbContext(DbContextOptions<ApplicationDbContext> options)
        : this(options, null, TimeProvider.System)
    {
    }

    public ApplicationDbContext(
        DbContextOptions<ApplicationDbContext> options,
        ICurrentUserContext? currentUserContext,
        TimeProvider timeProvider)
        : base(options)
    {
        _currentUserContext = currentUserContext;
        _timeProvider = timeProvider;
    }

    public DbSet<AuditTrail> AuditTrails => Set<AuditTrail>();

    public DbSet<UnitOfMeasure> UnitsOfMeasure => Set<UnitOfMeasure>();

    public DbSet<Supplier> Suppliers => Set<Supplier>();

    public DbSet<Invoice> Invoices => Set<Invoice>();

    public DbSet<StorageWarehouse> Warehouses => Set<StorageWarehouse>();

    public DbSet<Person> People => Set<Person>();

    public DbSet<Product> Products => Set<Product>();

    public DbSet<GoodsReceipt> GoodsReceipts => Set<GoodsReceipt>();

    public DbSet<GoodsReceiptItem> GoodsReceiptItems => Set<GoodsReceiptItem>();

    public DbSet<Department> Departments => Set<Department>();
    public DbSet<DepartmentDelivery> DepartmentDeliveries => Set<DepartmentDelivery>();
    public DbSet<DepartmentDeliveryItem> DepartmentDeliveryItems => Set<DepartmentDeliveryItem>();
    public DbSet<DepartmentReceipt> DepartmentReceipts => Set<DepartmentReceipt>();
    public DbSet<DepartmentReceiptItem> DepartmentReceiptItems => Set<DepartmentReceiptItem>();

    public DbSet<StockMovement> StockMovements => Set<StockMovement>();
    public DbSet<WarehouseStockBalance> WarehouseStockBalances => Set<WarehouseStockBalance>();

    public DbSet<GoodsIssueDestination> GoodsIssueDestinations => Set<GoodsIssueDestination>();

    public DbSet<GoodsIssue> GoodsIssues => Set<GoodsIssue>();

    public DbSet<GoodsIssueItem> GoodsIssueItems => Set<GoodsIssueItem>();

    internal DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();

    public override int SaveChanges() => SaveChanges(acceptAllChangesOnSuccess: true);

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        var pendingAuditEntries = OnBeforeSaveChanges();
        var result = base.SaveChanges(acceptAllChangesOnSuccess);

        if (pendingAuditEntries.Count > 0)
        {
            OnAfterSaveChanges(pendingAuditEntries);
            base.SaveChanges(acceptAllChangesOnSuccess);
        }

        return result;
    }

    public override Task<int> SaveChangesAsync(
        CancellationToken cancellationToken = default) =>
        SaveChangesAsync(acceptAllChangesOnSuccess: true, cancellationToken);

    public override async Task<int> SaveChangesAsync(
        bool acceptAllChangesOnSuccess,
        CancellationToken cancellationToken = default)
    {
        var pendingAuditEntries = OnBeforeSaveChanges();
        var result = await base.SaveChangesAsync(
            acceptAllChangesOnSuccess,
            cancellationToken);

        if (pendingAuditEntries.Count > 0)
        {
            OnAfterSaveChanges(pendingAuditEntries);
            await base.SaveChangesAsync(
                acceptAllChangesOnSuccess,
                cancellationToken);
        }

        return result;
    }

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);
        builder.Entity<Department>(entity =>
        {
            entity.ToTable("Departments", "Business");
            entity.HasKey(value => value.Id);
            entity.Property(value => value.ConcurrencyStamp).HasDefaultValueSql("NEWID()").IsConcurrencyToken();
            entity.Property(value => value.Title).HasMaxLength(200).IsRequired();
            entity.Property(value => value.Description).HasMaxLength(1000);
            entity.HasIndex(value => value.Title).IsUnique();
        });
        builder.Entity<DepartmentDelivery>(entity =>
        {
            entity.ToTable("DepartmentDeliveries", "Business");
            entity.HasKey(value => value.Id);
            entity.Property(value => value.ConcurrencyStamp).HasDefaultValueSql("NEWID()").IsConcurrencyToken();
            entity.Property(value => value.DocumentNumber).HasMaxLength(100).IsRequired();
            entity.Property(value => value.Description).HasMaxLength(1000);
            entity.HasIndex(value => value.DocumentNumber).IsUnique();
            entity.HasIndex(value => value.Date);
            entity.HasOne(value => value.Warehouse).WithMany().HasForeignKey(value => value.WarehouseId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(value => value.Department).WithMany().HasForeignKey(value => value.DepartmentId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(value => value.ReceiverPerson).WithMany().HasForeignKey(value => value.ReceiverPersonId).OnDelete(DeleteBehavior.Restrict);
            entity.HasMany(value => value.Items).WithOne(value => value.DepartmentDelivery).HasForeignKey(value => value.DepartmentDeliveryId).OnDelete(DeleteBehavior.Cascade);
            entity.Navigation(value => value.Items).HasField("_items").UsePropertyAccessMode(PropertyAccessMode.Field);
        });
        builder.Entity<DepartmentDeliveryItem>(entity =>
        {
            entity.ToTable("DepartmentDeliveryItems", "Business");
            entity.HasKey(value => value.Id);
            entity.Property(value => value.Quantity).HasPrecision(18, 3);
            entity.Property(value => value.AssetNumber).HasMaxLength(100);
            entity.Property(value => value.Description).HasMaxLength(1000);
            entity.HasOne(value => value.Product).WithMany().HasForeignKey(value => value.ProductId).OnDelete(DeleteBehavior.Restrict);
        });
        builder.Entity<DepartmentReceipt>(entity =>
        {
            entity.ToTable("DepartmentReceipts", "Business");
            entity.HasKey(value => value.Id);
            entity.Property(value => value.ConcurrencyStamp).HasDefaultValueSql("NEWID()").IsConcurrencyToken();
            entity.Property(value => value.DocumentNumber).HasMaxLength(100).IsRequired();
            entity.Property(value => value.Description).HasMaxLength(1000);
            entity.HasIndex(value => value.DocumentNumber).IsUnique();
            entity.HasIndex(value => value.Date);
            entity.HasOne(value => value.Warehouse).WithMany().HasForeignKey(value => value.WarehouseId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(value => value.Department).WithMany().HasForeignKey(value => value.DepartmentId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(value => value.DelivererPerson).WithMany().HasForeignKey(value => value.DelivererPersonId).OnDelete(DeleteBehavior.Restrict);
            entity.HasMany(value => value.Items).WithOne(value => value.DepartmentReceipt).HasForeignKey(value => value.DepartmentReceiptId).OnDelete(DeleteBehavior.Cascade);
            entity.Navigation(value => value.Items).HasField("_items").UsePropertyAccessMode(PropertyAccessMode.Field);
        });
        builder.Entity<DepartmentReceiptItem>(entity =>
        {
            entity.ToTable("DepartmentReceiptItems", "Business");
            entity.HasKey(value => value.Id);
            entity.Property(value => value.Quantity).HasPrecision(18, 3);
            entity.Property(value => value.AssetNumber).HasMaxLength(100);
            entity.Property(value => value.Description).HasMaxLength(1000);
            entity.HasOne(value => value.Product).WithMany().HasForeignKey(value => value.ProductId).OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<StockMovement>(entity =>
        {
            entity.ToTable("StockMovements", "Business", table =>
                table.HasCheckConstraint("CK_StockMovements_Nonzero", "[QuantityDelta] <> 0"));
            entity.HasKey(movement => movement.Id);
            entity.Property(movement => movement.QuantityDelta).HasPrecision(18, 3);
            entity.Property(movement => movement.MovementType).HasConversion<string>().HasMaxLength(32);
            entity.Property(movement => movement.Description).HasMaxLength(1000);
            entity.HasIndex(movement => movement.OperationId).IsUnique();
            entity.HasIndex(movement => new { movement.WarehouseId, movement.ProductId, movement.MovementType });
            entity.HasIndex(movement => new { movement.SourceDocumentId, movement.MovementType, movement.SourceLineId });
            entity.HasOne(movement => movement.Product).WithMany().HasForeignKey(movement => movement.ProductId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(movement => movement.Warehouse).WithMany().HasForeignKey(movement => movement.WarehouseId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(movement => movement.ReversedMovement).WithMany().HasForeignKey(movement => movement.ReversedMovementId).OnDelete(DeleteBehavior.Restrict);
        });
        builder.Entity<WarehouseStockBalance>(entity =>
        {
            entity.ToTable("WarehouseStockBalances", "Business");
            entity.HasKey(stock => stock.Id);
            entity.Property(stock => stock.Quantity).HasPrecision(18, 3);
            entity.Property(stock => stock.RowVersion).IsRowVersion();
            entity.HasIndex(stock => new { stock.WarehouseId, stock.ProductId }).IsUnique();
            entity.HasOne(stock => stock.Product).WithMany().HasForeignKey(stock => stock.ProductId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(stock => stock.Warehouse).WithMany().HasForeignKey(stock => stock.WarehouseId).OnDelete(DeleteBehavior.Restrict);
        });
        builder.HasDefaultSchema("Identity");
        builder.Entity<ApplicationUser>(entity =>
        {
            entity.ToTable("Users");
            entity.Property(user => user.FullName).HasMaxLength(200);
            entity.Property(user => user.ProfileImage).HasColumnType("varbinary(max)");
        });
        builder.Entity<IdentityRole<Guid>>().ToTable("Roles");
        builder.Entity<IdentityUserRole<Guid>>().ToTable("UserRoles");
        builder.Entity<IdentityUserClaim<Guid>>().ToTable("UserClaims");
        builder.Entity<IdentityUserLogin<Guid>>().ToTable("UserLogins");
        builder.Entity<IdentityRoleClaim<Guid>>().ToTable("RoleClaims");
        builder.Entity<IdentityUserToken<Guid>>().ToTable("UserTokens");

        builder.Entity<RefreshToken>(entity =>
        {
            entity.ToTable("RefreshTokens");
            entity.HasKey(token => token.Id);
            entity.Property(token => token.TokenHash).HasMaxLength(64).IsRequired();
            entity.Property(token => token.SecurityStamp).HasMaxLength(256).IsRequired();
            entity.Property(token => token.ConcurrencyStamp).HasMaxLength(256).IsRequired();
            entity.Property(token => token.ReplacedByTokenHash).HasMaxLength(64);
            entity.HasIndex(token => token.TokenHash).IsUnique();
            entity.HasIndex(token => new { token.UserId, token.RevokedAtUtc });
            entity.HasOne(token => token.User)
                .WithMany()
                .HasForeignKey(token => token.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<AuditTrail>(entity =>
        {
            entity.ToTable("AuditTrails", "Audit");
            entity.HasKey(audit => audit.Id);
            entity.Property(audit => audit.Action)
                .HasConversion<string>()
                .HasMaxLength(16);
            entity.Property(audit => audit.TableName).HasMaxLength(128).IsRequired();
            entity.Property(audit => audit.UserName)
                .HasMaxLength(256)
                .HasDefaultValue("System")
                .IsRequired();
            entity.Property(audit => audit.PrimaryKey).IsRequired();
            entity.HasIndex(audit => audit.OccurredAtUtc);
            entity.HasIndex(audit => new { audit.UserId, audit.OccurredAtUtc });
            entity.HasIndex(audit => new { audit.TableName, audit.OccurredAtUtc });
        });

        builder.Entity<UnitOfMeasure>(entity =>
        {
            entity.ToTable("UnitsOfMeasure", "Business");
            entity.HasKey(item => item.Id);
            entity.Property(item => item.ConcurrencyStamp)
                .HasDefaultValueSql("NEWID()")
                .IsConcurrencyToken();
            entity.Property(item => item.Title).HasMaxLength(200).IsRequired();
            entity.Property(item => item.Description).HasMaxLength(1000);
            entity.HasIndex(item => item.Title);
        });

        builder.Entity<Supplier>(entity =>
        {
            entity.ToTable("Suppliers", "Business");
            entity.HasKey(item => item.Id);
            entity.Property(item => item.ConcurrencyStamp)
                .HasDefaultValueSql("NEWID()")
                .IsConcurrencyToken();
            entity.Property(item => item.Title).HasMaxLength(200).IsRequired();
            entity.Property(item => item.Description).HasMaxLength(1000);
            entity.HasIndex(item => item.Title);
        });

        builder.Entity<Invoice>(entity =>
        {
            entity.ToTable("Invoices", "Business");
            entity.HasKey(invoice => invoice.Id);
            entity.Property(invoice => invoice.InvoiceNumber).HasMaxLength(100).IsRequired();
            entity.Property(invoice => invoice.CreatedAtUtc).HasDefaultValueSql("SYSUTCDATETIME()").IsRequired();
            entity.HasIndex(invoice => new { invoice.CreatedAtUtc, invoice.Id });
            entity.Property(invoice => invoice.Description).HasMaxLength(1000);
            entity.Property(invoice => invoice.Price).HasPrecision(18, 2);
            entity.Property(invoice => invoice.InvoiceDate).HasColumnType("date");
            entity.Property(invoice => invoice.FinanceDeliveryDate).HasColumnType("date");
            entity.Property(invoice => invoice.ReceiptDate).HasColumnType("date");
            entity.Property(invoice => invoice.ProcessingStatus)
                .HasConversion<string>()
                .HasMaxLength(32)
                .HasDefaultValue(InvoiceProcessingStatus.UnderReview)
                .IsRequired();
            entity.HasIndex(invoice => new { invoice.InvoiceNumber, invoice.SupplierId, invoice.ReceiptDate }).IsUnique();
            entity.HasIndex(invoice => invoice.SupplierId);
            entity.HasOne(invoice => invoice.Supplier)
                .WithMany(supplier => supplier.Invoices)
                .HasForeignKey(invoice => invoice.SupplierId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<StorageWarehouse>(entity =>
        {
            entity.ToTable("Warehouses", "Business");
            entity.HasKey(item => item.Id);
            entity.Property(item => item.ConcurrencyStamp)
                .HasDefaultValueSql("NEWID()")
                .IsConcurrencyToken();
            entity.Property(item => item.Title).HasMaxLength(200).IsRequired();
            entity.Property(item => item.Description).HasMaxLength(1000);
            entity.HasIndex(item => item.Title);
        });

        builder.Entity<Person>(entity =>
        {
            entity.ToTable("People", "Business");
            entity.HasKey(person => person.Id);
            entity.Property(person => person.ConcurrencyStamp)
                .HasDefaultValueSql("NEWID()")
                .IsConcurrencyToken();
            entity.Property(person => person.FullName).HasMaxLength(200).IsRequired();
            entity.Property(person => person.NormalizedFullName).HasMaxLength(200).IsRequired();
            entity.Property(person => person.PhoneNumber).HasMaxLength(32).IsRequired();
            entity.HasIndex(person => person.NormalizedFullName).IsUnique();
            entity.HasIndex(person => person.FullName);
            entity.HasIndex(person => person.PhoneNumber);
        });

        builder.Entity<Product>(entity =>
        {
            entity.ToTable("Products", "Business");
            entity.HasKey(product => product.Id);
            entity.Property(product => product.ConcurrencyStamp)
                .HasDefaultValueSql("NEWID()")
                .IsConcurrencyToken();
            entity.Property(product => product.Title).HasMaxLength(200).IsRequired();
            entity.Property(product => product.NormalizedTitle).HasMaxLength(200).IsRequired();
            entity.Property(product => product.Code).HasMaxLength(100).IsRequired();
            entity.Property(product => product.NormalizedCode).HasMaxLength(100).IsRequired();
            entity.Property(product => product.Description).HasMaxLength(1000);
            entity.HasIndex(product => product.NormalizedCode)
                .IsUnique()
                .HasFilter("[Code] <> N'-'");
            entity.HasIndex(product => product.NormalizedTitle);
            entity.HasIndex(product => product.Title);
            entity.HasIndex(product => product.UnitOfMeasureId);
            entity.HasOne(product => product.UnitOfMeasure)
                .WithMany()
                .HasForeignKey(product => product.UnitOfMeasureId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<GoodsReceipt>(entity =>
        {
            entity.ToTable("GoodsReceipts", "Business");
            entity.HasKey(receipt => receipt.Id);
            entity.Property(receipt => receipt.ConcurrencyStamp)
                .HasDefaultValueSql("NEWID()")
                .IsConcurrencyToken();
            entity.Property(receipt => receipt.Description).HasMaxLength(1000);
            entity.Property(receipt => receipt.PageNumber).HasMaxLength(100).IsRequired();
            entity.HasIndex(receipt => receipt.EnteredAtUtc);
            entity.HasIndex(receipt => receipt.PageNumber);
            entity.HasIndex(receipt => receipt.DelivererId);
            entity.HasOne(receipt => receipt.Deliverer)
                .WithMany(person => person.GoodsReceipts)
                .HasForeignKey(receipt => receipt.DelivererId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<GoodsReceiptItem>(entity =>
        {
            entity.ToTable("GoodsReceiptItems", "Business");
            entity.HasKey(item => item.Id);
            entity.Property(item => item.Quantity).HasPrecision(18, 3).IsRequired();
            entity.Property(item => item.Price).HasPrecision(18, 2);
            entity.Property(item => item.SortOrder).IsRequired();
            entity.Property(item => item.RequestNumber).HasMaxLength(100);
            entity.Property(item => item.Description).HasMaxLength(1000);
            entity.Property(item => item.InvoiceStatus)
                .HasConversion<string>()
                .HasMaxLength(32)
                .IsRequired(false);
            entity.Property(item => item.ReceiptNumber).HasMaxLength(100);
            entity.HasIndex(item => item.ProductId);
            entity.HasIndex(item => item.WarehouseId);
            entity.HasIndex(item => item.InvoiceId);
            entity.HasIndex(item => item.GoodsIssueItemId);
            entity.HasIndex(item => new { item.GoodsReceiptId, item.ProductId });
            entity.HasOne(item => item.GoodsReceipt)
                .WithMany(receipt => receipt.Items)
                .HasForeignKey(item => item.GoodsReceiptId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(item => item.Product)
                .WithMany(product => product.GoodsReceiptItems)
                .HasForeignKey(item => item.ProductId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(item => item.Warehouse)
                .WithMany(warehouse => warehouse.GoodsReceiptItems)
                .HasForeignKey(item => item.WarehouseId)
                .IsRequired(false)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(item => item.Invoice)
                .WithMany(invoice => invoice.GoodsReceiptItems)
                .HasForeignKey(item => item.InvoiceId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(item => item.Supplier)
                .WithMany()
                .HasForeignKey(item => item.SupplierId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(item => item.GoodsIssueItem)
                .WithMany(issueItem => issueItem.GoodsReceiptItems)
                .HasForeignKey(item => item.GoodsIssueItemId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<GoodsIssueDestination>(entity =>
        {
            entity.ToTable("GoodsIssueDestinations", "Business");
            entity.HasKey(item => item.Id);
            entity.Property(item => item.ConcurrencyStamp)
                .HasDefaultValueSql("NEWID()")
                .IsConcurrencyToken();
            entity.Property(item => item.Title).HasMaxLength(200).IsRequired();
            entity.Property(item => item.Description).HasMaxLength(1000);
            entity.HasIndex(item => item.Title).IsUnique();
        });

        builder.Entity<GoodsIssue>(entity =>
        {
            entity.ToTable("GoodsIssues", "Business");
            entity.HasKey(issue => issue.Id);
            entity.Property(issue => issue.ConcurrencyStamp)
                .HasDefaultValueSql("NEWID()")
                .IsConcurrencyToken();
            entity.Property(issue => issue.IssueNumber).HasMaxLength(100).IsRequired();
            entity.Property(issue => issue.Description).HasMaxLength(1000);
            entity.HasIndex(issue => issue.IssueNumber).IsUnique();
            entity.HasIndex(issue => issue.IssuedAtUtc);
            entity.HasIndex(issue => issue.IssuerId);
            entity.HasOne(issue => issue.Issuer)
                .WithMany(person => person.GoodsIssues)
                .HasForeignKey(issue => issue.IssuerId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        builder.Entity<GoodsIssueItem>(entity =>
        {
            entity.ToTable("GoodsIssueItems", "Business");
            entity.HasKey(item => item.Id);
            entity.Property(item => item.ProductCode).HasMaxLength(100).IsRequired();
            entity.Property(item => item.Quantity).HasPrecision(18, 3).IsRequired();
            entity.Property(item => item.AssetNumber).HasMaxLength(100);
            entity.Property(item => item.ExitReason).HasMaxLength(1000);
            entity.Property(item => item.ExitReasonType)
                .HasConversion<string>()
                .HasMaxLength(32)
                .HasDefaultValue(GoodsIssueExitReason.Other)
                .IsRequired();
            entity.Property(item => item.IsReturnable).HasDefaultValue(true).IsRequired();
            entity.Property(item => item.Description).HasMaxLength(1000);
            entity.Property(item => item.DeliveringUnit).HasMaxLength(200);
            entity.Property(item => item.SortOrder).IsRequired();
            entity.HasIndex(item => item.GoodsIssueId);
            entity.HasIndex(item => item.ProductId);
            entity.HasIndex(item => item.DestinationId);
            entity.HasIndex(item => item.ShippingLocationId);
            entity.HasOne(item => item.GoodsIssue)
                .WithMany(issue => issue.Items)
                .HasForeignKey(item => item.GoodsIssueId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(item => item.Product)
                .WithMany(product => product.GoodsIssueItems)
                .HasForeignKey(item => item.ProductId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(item => item.Destination)
                .WithMany(destination => destination.GoodsIssueItems)
                .HasForeignKey(item => item.DestinationId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(item => item.ShippingLocation)
                .WithMany(supplier => supplier.GoodsIssueShippingItems)
                .HasForeignKey(item => item.ShippingLocationId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        foreach (var entityType in builder.Model.GetEntityTypes()
                     .Where(entity => typeof(AuditableEntity).IsAssignableFrom(entity.ClrType) &&
                         entity.GetSchema() != "Identity"))
        {
            var entity = builder.Entity(entityType.ClrType);
            entity.Property<DateTimeOffset?>(nameof(AuditableEntity.CreatedOn)).HasColumnType("datetimeoffset");
            entity.Property<string>(nameof(AuditableEntity.CreatedBy)).HasMaxLength(256);
            entity.Property<DateTimeOffset?>(nameof(AuditableEntity.LastModifiedOn)).HasColumnType("datetimeoffset");
            entity.Property<string>(nameof(AuditableEntity.LastModifiedBy)).HasMaxLength(256);
        }
    }

    private void SetAuditProperties()
    {
        var now = _timeProvider.GetUtcNow();
        var userId = _currentUserContext?.UserId?.ToString();
        foreach (var entry in ChangeTracker.Entries<AuditableEntity>()
                     .Where(entry => entry.Metadata.GetSchema() != "Identity" &&
                         entry.State is EntityState.Added or EntityState.Modified))
        {
            if (entry.State == EntityState.Added)
            {
                entry.Property(entity => entity.CreatedOn).CurrentValue = now;
                entry.Property(entity => entity.CreatedBy).CurrentValue = userId;
            }
            else
            {
                var createdOn = entry.Property(entity => entity.CreatedOn);
                createdOn.CurrentValue = createdOn.OriginalValue;
                createdOn.IsModified = false;
                var createdBy = entry.Property(entity => entity.CreatedBy);
                createdBy.CurrentValue = createdBy.OriginalValue;
                createdBy.IsModified = false;
            }
            entry.Property(entity => entity.LastModifiedOn).CurrentValue = now;
            entry.Property(entity => entity.LastModifiedBy).CurrentValue = userId;
        }
    }

    private void AddAuditTrail(AuditEntry auditEntry)
    {
        var entry = AuditTrails.Add(auditEntry.ToAuditTrail());
        entry.Property(entity => entity.CreatedOn).CurrentValue = _timeProvider.GetUtcNow();
        entry.Property(entity => entity.CreatedBy).CurrentValue = _currentUserContext?.UserId?.ToString();
        entry.Property(entity => entity.LastModifiedOn).CurrentValue = entry.Entity.CreatedOn;
        entry.Property(entity => entity.LastModifiedBy).CurrentValue = entry.Entity.CreatedBy;
    }

    private List<AuditEntry> OnBeforeSaveChanges()
    {
        ChangeTracker.DetectChanges();
        SetAuditProperties();
        var auditEntries = new List<AuditEntry>();

        foreach (var entry in ChangeTracker.Entries().ToArray())
        {
            if (entry.Entity is StockMovement && entry.State is EntityState.Modified or EntityState.Deleted)
                throw new InvalidOperationException("گردش موجودی تاریخی قابل ویرایش یا حذف نیست.");
            if (entry.Entity is AuditTrail ||
                entry.State is EntityState.Detached or EntityState.Unchanged)
            {
                continue;
            }

            var auditEntry = new AuditEntry(entry)
            {
                UserId = _currentUserContext?.UserId,
                UserName = _currentUserContext?.UserName ?? "System",
                TableName = entry.Metadata.GetTableName() ?? entry.Metadata.ClrType.Name,
                Action = entry.State switch
                {
                    EntityState.Added => AuditAction.Create,
                    EntityState.Modified => AuditAction.Update,
                    EntityState.Deleted => AuditAction.Delete,
                    _ => throw new InvalidOperationException(
                        $"Entity state '{entry.State}' cannot be audited.")
                },
                OccurredAtUtc = _timeProvider.GetUtcNow()
            };

            foreach (var property in entry.Properties)
            {
                var propertyName = property.Metadata.Name;
                if (propertyName is "ConcurrencyStamp" or nameof(AuditableEntity.CreatedOn) or
                    nameof(AuditableEntity.CreatedBy) or nameof(AuditableEntity.LastModifiedOn) or
                    nameof(AuditableEntity.LastModifiedBy)) continue;

                if (property.IsTemporary)
                {
                    auditEntry.TemporaryProperties.Add(property);
                    continue;
                }

                if (property.Metadata.IsPrimaryKey())
                {
                    auditEntry.KeyValues[propertyName] = property.CurrentValue;
                    continue;
                }

                switch (entry.State)
                {
                    case EntityState.Added:
                        auditEntry.NewValues[propertyName] =
                            auditEntry.Sanitize(propertyName, property.CurrentValue);
                        break;

                    case EntityState.Deleted:
                        auditEntry.OldValues[propertyName] =
                            auditEntry.Sanitize(propertyName, property.OriginalValue);
                        break;

                    case EntityState.Modified
                        when property.IsModified &&
                             !Equals(property.OriginalValue, property.CurrentValue):
                        auditEntry.ChangedColumns.Add(propertyName);
                        auditEntry.OldValues[propertyName] =
                            auditEntry.Sanitize(propertyName, property.OriginalValue);
                        auditEntry.NewValues[propertyName] =
                            auditEntry.Sanitize(propertyName, property.CurrentValue);
                        break;
                }
            }

            if (entry.State != EntityState.Modified ||
                auditEntry.ChangedColumns.Count > 0)
            {
                auditEntries.Add(auditEntry);
            }
        }

        foreach (var auditEntry in auditEntries.Where(entry => !entry.HasTemporaryProperties))
        {
            AddAuditTrail(auditEntry);
        }

        return auditEntries.Where(entry => entry.HasTemporaryProperties).ToList();
    }

    private void OnAfterSaveChanges(IEnumerable<AuditEntry> auditEntries)
    {
        foreach (var auditEntry in auditEntries)
        {
            foreach (var property in auditEntry.TemporaryProperties)
            {
                var propertyName = property.Metadata.Name;
                if (property.Metadata.IsPrimaryKey())
                {
                    auditEntry.KeyValues[propertyName] = property.CurrentValue;
                }
                else
                {
                    auditEntry.NewValues[propertyName] =
                        auditEntry.Sanitize(propertyName, property.CurrentValue);
                }
            }
            AddAuditTrail(auditEntry);
        }
    }
}
