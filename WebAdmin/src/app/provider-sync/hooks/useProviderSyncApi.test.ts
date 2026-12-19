import { notify } from '@/lib/notifications';
import { reportReview } from './useProviderSyncApi';

jest.mock('@/lib/notifications', () => ({
  notify: { success: jest.fn(), warning: jest.fn(), error: jest.fn() },
}));

const stale = { id: 1, success: false, stale: true, error: null };
const accepted = { id: 2, success: true, stale: false, error: null };
beforeEach(() => jest.clearAllMocks());

it('does not claim success for a stale decision or partial batch', () => {
  reportReview('Dismissed', stale);
  reportReview('Applied', { succeededCount: 1, failedCount: 1, results: [stale, accepted] });
  expect(notify.success).not.toHaveBeenCalled();
  expect(notify.warning).toHaveBeenCalledWith(expect.stringContaining('Run sync again.'));
  expect(notify.warning).toHaveBeenCalledWith(expect.stringContaining('Applied 1. 1 skipped'));
});

it('reports failed and accepted reviews separately even when both returned 200', () => {
  reportReview('Dismissed', { ...stale, stale: false, error: 'Already reviewed' });
  expect(notify.error).toHaveBeenCalledTimes(1);
  reportReview('Applied', accepted);
  expect(notify.success).toHaveBeenCalledTimes(1);
});
