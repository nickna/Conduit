// Media models and types for Admin SDK

// Reconciled to wire shape — issue #1038 (dropped client-only virtualKeyGroupId/Name; added virtualKey)
export interface MediaRecord {
  id: string;
  storageKey: string;
  virtualKeyId: number;
  /** Wire references the VirtualKey schema; typed loosely on the client. */
  virtualKey?: unknown;
  mediaType: 'image' | 'video';
  contentType?: string;
  sizeBytes?: number;
  contentHash?: string;
  provider?: string;
  model?: string;
  prompt?: string;
  storageUrl?: string;
  publicUrl?: string;
  expiresAt?: string;
  createdAt: string;
  deletedAt?: string | null;
  lastAccessedAt?: string;
  accessCount: number;
}

export interface MediaTypeStats {
  fileCount: number;
  sizeBytes: number;
}

export interface MediaStorageStats {
  virtualKeyId: number;
  totalSizeBytes: number;
  totalFiles: number;
  byMediaType: Record<string, MediaTypeStats>;
}

export interface OverallMediaStorageStats {
  totalSizeBytes: number;
  totalFiles: number;
  orphanedFiles: number;
  byProvider: Record<string, number>;
  byMediaType: Record<string, MediaTypeStats>;
  storageByVirtualKey: Record<string, number>;
  groupQuotaUsage: MediaGroupQuotaUsage[];
}

export type MediaQuotaExceededBehavior = 'reject' | 'allowAndEvict';

export interface MediaGroupQuotaUsage {
  virtualKeyGroupId: number;
  virtualKeyGroupName: string;
  mediaRetentionPolicyId?: number | null;
  mediaRetentionPolicyName?: string | null;
  totalSizeBytes: number;
  totalFiles: number;
  maxStorageSizeBytes?: number | null;
  maxFileCount?: number | null;
  quotaExceededBehavior: MediaQuotaExceededBehavior;
  respectRecentAccess: boolean;
  recentAccessWindowDays: number;
  isOverQuota: boolean;
  storageUsagePercent?: number | null;
  fileUsagePercent?: number | null;
}

export interface MediaFilters {
  mediaType?: 'image' | 'video' | 'all';
  deletionState?: 'active' | 'deleted' | 'all';
  provider?: string;
  virtualKeyId?: number;
  fromDate?: Date | string;
  toDate?: Date | string;
  searchQuery?: string;
  sortBy?: 'createdAt' | 'sizeBytes' | 'accessCount';
  sortOrder?: 'asc' | 'desc';
}

// Cleanup types
export interface MediaCleanupRequest {
  type: 'expired' | 'reconciliation' | 'prune';
  daysToKeep?: number;
  force?: boolean;
}

export interface MediaCleanupResponse {
  message: string;
  deletedCount: number;
  tombstonedCount: number;
  failedCount: number;
  isDryRun: boolean;
  wouldDeleteCount: number;
  wouldTombstoneCount: number;
  bytesWouldFree: number;
  triggeredBy: string;
}

export interface MediaCleanupPreview {
  fileCount: number;
  sizeBytes: number;
  confirmationPhrase: string;
}

// Search types
export interface MediaSearchParams {
  pattern: string;
}

// Delete types
export interface MediaDeleteRequest {
  mediaId: string;
}

export interface MediaDeleteResponse {
  message: string;
  isSoftDeleted: boolean;
  deletedAt?: string | null;
}

export interface MediaRestoreResponse {
  message: string;
  mediaId: string;
}

// Media Cleanup Service Status types
export interface MediaCleanupStatus {
  isEnabled: boolean;
  isDryRunMode: boolean;
  isSoftDeleteEnabled: boolean;
  softDeleteGracePeriodDays: number;
  storageBackend: string;
  isPublicMediaBaseUrlConfigured: boolean;
  testScopeActive: boolean;
  testVirtualKeyGroups: number[];
  untrackedObjectCount: number;
  untrackedBytes: number;
  lastRunTimeUtc: string | null;
  lastRunStatus: string | null;
  lastRunTriggeredBy: string | null;
  lastRunFilesDeleted: number;
  lastRunBytesFreed: number;
  lastRunDurationSeconds: number | null;
  monthlyDeleteCount: number;
  monthlyDeleteBudget: number;
  monthlyDeleteBudgetRemaining: number;
  monthlyBudgetUsedPercent: number;
  budgetAlertThresholdPercent: number;
  budgetBackend: string;
  isBudgetBackendPersistent: boolean;
  budgetFailureMode: string;
  budgetLastFailureAtUtc: string | null;
  scheduleIntervalMinutes: number;
  maxBatchSize: number;
  maxRecordsPerRun: number;
  defaultRetentionPolicy: RetentionPolicySummary | null;
  activeRetentionPoliciesCount: number;
  /** Simple retention override in days. When set, all media is deleted after this many days regardless of account balance. */
  simpleRetentionOverrideDays: number | null;
  simpleRetentionMinimumDays: number;
  simpleRetentionMaximumDays: number;
  /** Whether simple retention override is active (convenience boolean, true when simpleRetentionOverrideDays is set) */
  isSimpleRetentionOverrideActive: boolean;
  nextScheduledRunUtc: string | null;
  currentLeaderInstanceId: string | null;
  /** Last known result for each scheduler-owned cleanup phase. */
  operationStatuses: MediaCleanupOperationStatus[];
  /** Large scheduler cleanup scopes awaiting administrator approval. */
  pendingApprovals: MediaCleanupApproval[];
  pendingApprovalCount: number;
}

export interface MediaCleanupApproval {
  id: string;
  cleanupType: string;
  virtualKeyGroupId: number | null;
  candidateCount: number;
  candidateBytes: number;
  cutoffUtc: string;
  status: string;
  createdAtUtc: string;
  updatedAtUtc: string;
  expiresAtUtc: string;
  executionStatus: string | null;
}

export interface MediaCleanupApprovalAction {
  approval: MediaCleanupApproval;
  message: string;
}

export interface MediaCleanupOperationStatus {
  cleanupType: 'purge' | 'expiration' | 'reconciliation' | 'retention';
  isEnabled: boolean;
  lastRunTimeUtc: string | null;
  lastRunStatus: string | null;
  triggeredBy: string | null;
  lastRunFilesDeleted: number;
  lastRunBytesFreed: number;
  lastRunDurationSeconds: number | null;
}

export interface RetentionPolicySummary {
  name: string;
  positiveBalanceRetentionDays: number;
  zeroBalanceRetentionDays: number;
  negativeBalanceRetentionDays: number;
}

export interface MediaCleanupEnabledResponse {
  enabled: boolean;
  message?: string;
}

// Simple Retention Override types
export interface SimpleRetentionResponse {
  /** Current retention days setting (null if using policy-based retention) */
  retentionDays: number | null;
  /** Whether the simple override is currently active */
  isOverrideActive: boolean;
  /** Informational message about the change */
  message?: string;
}

export interface UpdateSimpleRetentionRequest {
  /** Retention days within the cleanup status limits, or null to return to group policies. */
  retentionDays: number | null;
}

// Full Media Retention Policy types
// Reconciled to wire shape — issue #1038 (added virtualKeyGroups)
export interface MediaRetentionPolicy {
  id: number;
  name: string;
  description?: string;
  /** Days to retain media for accounts with positive balance */
  positiveBalanceRetentionDays: number;
  /** Days to retain media for accounts with zero balance */
  zeroBalanceRetentionDays: number;
  /** Days to retain media for accounts with negative balance */
  negativeBalanceRetentionDays: number;
  /** Grace period in days before permanently deleting soft-deleted media */
  softDeleteGracePeriodDays: number;
  /** Whether to respect recent access when determining cleanup eligibility */
  respectRecentAccess: boolean;
  /** Days to consider as "recent" for access tracking */
  recentAccessWindowDays: number;
  /** Whether this is the default policy for new virtual key groups */
  isDefault: boolean;
  /** Maximum storage size in bytes (null means no limit) */
  maxStorageSizeBytes?: number | null;
  /** Maximum number of media files (null means no limit) */
  maxFileCount?: number | null;
  quotaExceededBehavior: MediaQuotaExceededBehavior;
  /** Whether this policy is active and can be assigned */
  isActive: boolean;
  createdAt: string;
  updatedAt: string;
  /** Wire references the VirtualKeyGroup schema; typed loosely on the client. */
  virtualKeyGroups?: unknown[];
}

// Reconciled to wire shape — issue #1038 (dropped client-only isActive)
export interface CreateMediaRetentionPolicyRequest {
  name: string;
  description?: string;
  positiveBalanceRetentionDays: number;
  zeroBalanceRetentionDays: number;
  negativeBalanceRetentionDays: number;
  softDeleteGracePeriodDays?: number;
  respectRecentAccess?: boolean;
  recentAccessWindowDays?: number;
  isDefault?: boolean;
  maxStorageSizeBytes?: number | null;
  maxFileCount?: number | null;
  quotaExceededBehavior?: MediaQuotaExceededBehavior;
}

export interface UpdateMediaRetentionPolicyRequest {
  name?: string;
  description?: string;
  positiveBalanceRetentionDays?: number;
  zeroBalanceRetentionDays?: number;
  negativeBalanceRetentionDays?: number;
  softDeleteGracePeriodDays?: number;
  respectRecentAccess?: boolean;
  recentAccessWindowDays?: number;
  isDefault?: boolean;
  maxStorageSizeBytes?: number | null;
  maxFileCount?: number | null;
  quotaExceededBehavior?: MediaQuotaExceededBehavior;
  isActive?: boolean;
}
