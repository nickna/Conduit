using Microsoft.EntityFrameworkCore;

using Npgsql;

namespace ConduitLLM.Configuration.Utilities
{
    /// <summary>
    /// Helpers for interrogating <see cref="DbUpdateException"/> chains for PostgreSQL
    /// error conditions, so callers don't each hand-roll the inner-exception walk.
    /// </summary>
    public static class DbUpdateExceptions
    {
        // A row count mismatch has no underlying error. Npgsql 11 also uses this
        // exception for transaction aborts (40001 and 40P01), with a provider
        // cause. Let those propagate instead of reporting a stale or missing row.
        internal static bool IsOptimisticConflict(DbUpdateConcurrencyException exception) =>
            exception.InnerException is null;

        /// <summary>
        /// True when the exception chain carries a PostgreSQL unique violation (23505)
        /// whose constraint name contains <paramref name="constraintFragment"/>
        /// (ordinal, case-insensitive).
        /// </summary>
        public static bool IsUniqueViolation(DbUpdateException exception, string constraintFragment) =>
            IsUniqueViolation((Exception)exception, constraintFragment);

        /// <summary>Set-based updates can surface the PostgreSQL exception directly.</summary>
        public static bool IsUniqueViolation(Exception exception, string constraintFragment)
        {
            for (Exception? inner = exception; inner != null; inner = inner.InnerException)
            {
                if (inner is PostgresException pg &&
                    pg.SqlState == PostgresErrorCodes.UniqueViolation &&
                    pg.ConstraintName?.Contains(constraintFragment, StringComparison.OrdinalIgnoreCase) == true)
                {
                    return true;
                }
            }

            return false;
        }
    }
}
