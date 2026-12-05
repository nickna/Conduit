using ConduitLLM.Configuration.Entities;

using Microsoft.EntityFrameworkCore;

namespace ConduitLLM.Configuration.EntityConfigurations;

internal static class BatchEntityConfiguration
{
    public static void ApplyBatchConfigurations(this ModelBuilder model, bool postgres)
    {
        // IDs are opaque and case-sensitive. Cursor ordering must be independent of
        // the database locale. SQLite's default BINARY collation already does this.
        var ordinal = postgres ? "C" : null;

        model.Entity<BatchBillingOwner>(owner =>
        {
            owner.ToTable("BatchBillingOwners");
            owner.HasKey(o => o.JobId);
            owner.Property(o => o.JobId).UseCollation(ordinal);
            owner.HasOne<BatchJob>().WithOne().HasForeignKey<BatchBillingOwner>(o => o.JobId).OnDelete(DeleteBehavior.Cascade);
            owner.HasOne<VirtualKey>().WithMany().HasForeignKey(o => o.VirtualKeyId)
                .HasConstraintName("FK_BatchBillingOwners_Key").OnDelete(DeleteBehavior.Restrict);
            owner.HasOne<VirtualKeyGroup>().WithMany().HasForeignKey(o => o.VirtualKeyGroupId)
                .HasConstraintName("FK_BatchBillingOwners_Group").OnDelete(DeleteBehavior.Restrict);
        });

        model.Entity<BatchProviderThrottle>(throttle =>
        {
            throttle.ToTable("BatchProviderThrottles");
            throttle.HasKey(t => t.ProviderId);
            throttle.Property(t => t.ProviderId).ValueGeneratedNever();
        });

        model.Entity<BatchFile>(file =>
        {
            file.ToTable("BatchFiles", table =>
            {
                table.HasCheckConstraint("CK_BatchFiles_Purpose", "\"Purpose\" BETWEEN 0 AND 2");
                table.HasCheckConstraint("CK_BatchFiles_SizeBytes", "\"SizeBytes\" >= 0");
            });
            file.HasKey(f => f.Id);
            file.Property(f => f.Id).UseCollation(ordinal);
            file.HasAlternateKey(f => new { f.VirtualKeyId, f.Id });
            file.HasIndex(f => f.ObjectKey).IsUnique();
            file.HasIndex(f => new { f.VirtualKeyId, f.CreatedAt, f.Id }).HasFilter("\"DeletedAt\" IS NULL");
            file.HasIndex(f => new { f.ExpiresAt, f.Id }).HasFilter("\"DeletedAt\" IS NULL");
        });

        model.Entity<BatchJob>(job =>
        {
            job.ToTable("BatchJobs", table =>
            {
                table.HasCheckConstraint("CK_BatchJobs_State", "\"State\" BETWEEN 0 AND 8");
                table.HasCheckConstraint("CK_BatchJobs_Settlement", "\"Settlement\" BETWEEN 0 AND 3");
                table.HasCheckConstraint("CK_BatchJobs_AccountGroup", "\"ProviderAccountGroup\" BETWEEN 0 AND 32");
                table.HasCheckConstraint("CK_BatchJobs_Idempotency", "\"IdempotencyKeyHash\" IS NULL OR \"PayloadHash\" IS NOT NULL");
                var fingerprint = postgres
                    ? "\"AccountFingerprint\" ~ '^[0-9A-Fa-f]{64}$'"
                    : "length(\"AccountFingerprint\") = 64 AND \"AccountFingerprint\" NOT GLOB '*[^0-9A-Fa-f]*'";
                table.HasCheckConstraint("CK_BatchJobs_RouteSnapshot",
                    "(\"AccountFingerprint\" IS NULL AND \"MaximumOutputTokens\" IS NULL AND \"DefaultOutputTokens\" IS NULL) OR " +
                    $"(\"AccountFingerprint\" IS NOT NULL AND {fingerprint} AND " +
                    "\"MaximumOutputTokens\" IS NOT NULL AND \"DefaultOutputTokens\" IS NOT NULL AND " +
                    "\"DefaultOutputTokens\" BETWEEN 1 AND \"MaximumOutputTokens\")");
                if (postgres)
                    table.HasCheckConstraint("CK_BatchJobs_Pricing", "jsonb_typeof(\"PricingJson\") = 'object'");
                table.HasCheckConstraint("CK_BatchJobs_Amounts", "\"ReservedAmount\" >= 0 AND \"SettledAmount\" >= 0");
                table.HasCheckConstraint("CK_BatchJobs_Counts",
                    "\"CompletedCount\" >= 0 AND \"FailedCount\" >= 0 AND \"CompletedCount\" + \"FailedCount\" <= \"TotalCount\"");
                table.HasCheckConstraint("CK_BatchJobs_Lease",
                    "(\"LeaseOwner\" IS NULL AND \"LeaseToken\" IS NULL AND \"LeaseExpiresAt\" IS NULL) OR " +
                    "(\"LeaseOwner\" IS NOT NULL AND \"LeaseToken\" IS NOT NULL AND \"LeaseExpiresAt\" IS NOT NULL)");
            });
            job.HasKey(j => j.Id);
            job.Property(j => j.Id).UseCollation(ordinal);
            job.Property(j => j.InputFileId).UseCollation(ordinal);
            job.Property(j => j.OutputFileId).UseCollation(ordinal);
            job.Property(j => j.ErrorFileId).UseCollation(ordinal);
            job.Property(j => j.PricingJson).HasColumnType("jsonb");
            job.Property(j => j.AccountFingerprint).HasMaxLength(64);
            job.Property(j => j.IdempotencyKeyHash).HasMaxLength(64).UseCollation(ordinal);
            job.Property(j => j.PayloadHash).HasMaxLength(64);
            job.Property(j => j.MetadataJson).HasColumnType("jsonb");
            job.Property(j => j.ProgressJson).HasColumnType("jsonb");
            // Reservation replay compares the original decimal bound exactly.
            job.Property(j => j.SettledAmount).HasPrecision(20, 8);
            job.HasIndex(j => j.BillingRequestId).IsUnique();
            job.HasIndex(j => new { j.VirtualKeyId, j.IdempotencyKeyHash })
                .IsUnique().HasFilter("\"IdempotencyKeyHash\" IS NOT NULL");
            job.HasIndex(j => new { j.ProviderId, j.State }).HasFilter("\"State\" IN (1, 2, 8)");
            job.HasIndex(j => new { j.ProviderId, j.ProviderKeyCredentialId, j.ProviderJobId })
                .IsUnique().HasFilter("\"ProviderJobId\" IS NOT NULL");
            job.HasIndex(j => new { j.VirtualKeyId, j.CreatedAt, j.Id });
            job.HasIndex(j => new { j.NextActionAt, j.Id }).HasFilter("\"NextActionAt\" IS NOT NULL");
            job.HasIndex(j => new { j.UpdatedAt, j.Id }).HasFilter("\"State\" = 8 OR \"Settlement\" = 3");

            // Keep file tombstones and historical owner, route and billing snapshots.
            // Only files owned by the submitting key may be attached to the job.
            job.HasOne<BatchFile>().WithMany()
                .HasForeignKey(j => new { j.VirtualKeyId, j.InputFileId })
                .HasPrincipalKey(f => new { f.VirtualKeyId, f.Id }).OnDelete(DeleteBehavior.Restrict);
            job.HasOne<BatchFile>().WithMany()
                .HasForeignKey(j => new { j.VirtualKeyId, j.OutputFileId })
                .HasPrincipalKey(f => new { f.VirtualKeyId, f.Id }).OnDelete(DeleteBehavior.Restrict);
            job.HasOne<BatchFile>().WithMany()
                .HasForeignKey(j => new { j.VirtualKeyId, j.ErrorFileId })
                .HasPrincipalKey(f => new { f.VirtualKeyId, f.Id }).OnDelete(DeleteBehavior.Restrict);
        });

        model.Entity<BatchItem>(item =>
        {
            item.ToTable("BatchItems", table =>
            {
                table.HasCheckConstraint("CK_BatchItems_LineNumber", "\"LineNumber\" > 0");
                table.HasCheckConstraint("CK_BatchItems_Outcome", "\"Outcome\" BETWEEN 0 AND 4");
                table.HasCheckConstraint("CK_BatchItems_Cost", "\"Cost\" >= 0");
                if (postgres)
                    table.HasCheckConstraint("CK_BatchItems_Usage", "jsonb_typeof(\"UsageJson\") = 'object'");
            });
            item.HasKey(i => new { i.JobId, i.CustomId });
            item.Property(i => i.JobId).UseCollation(ordinal);
            item.Property(i => i.CustomId).UseCollation(ordinal);
            item.Property(i => i.UsageJson).HasColumnType("jsonb");
            item.Property(i => i.ResultDigest).HasMaxLength(64);
            item.Property(i => i.Cost).HasPrecision(20, 8);
            item.HasOne<BatchJob>().WithMany().HasForeignKey(i => i.JobId).OnDelete(DeleteBehavior.Cascade);
            item.HasIndex(i => new { i.JobId, i.LineNumber }).IsUnique();
            item.HasIndex(i => i.RequestLogId).IsUnique().HasFilter("\"RequestLogId\" IS NOT NULL");
        });
    }
}
