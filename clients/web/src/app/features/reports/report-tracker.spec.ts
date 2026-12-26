import { HttpErrorResponse } from '@angular/common/http';
import { TestBed } from '@angular/core/testing';
import { Observable, of, throwError } from 'rxjs';
import { LedgerApi } from '../../core/api/ledger-api';
import { ReportFile } from '../../core/api/models';
import { DataChanges } from '../../core/data-changes';
import { ToastService } from '../../core/notifications/toast.service';
import { ReportTracker } from './report-tracker';

const pending: ReportFile = {
  id: 'r1',
  type: 'LedgerAudit',
  from: '2026-09-01T00:00:00Z',
  to: '2026-09-30T23:59:59Z',
  timeZone: 'UTC',
  language: 'en',
  walletIds: [],
  status: 'Pending',
  failureReason: null,
  fileName: 'ledger-audit-2026-09-01_2026-09-30.xlsx',
  sizeBytes: null,
  createdAt: '2026-10-01T10:00:00Z',
  completedAt: null,
  expiresAt: null,
};

describe('ReportTracker', () => {
  let answers: Observable<ReportFile>[];
  let calls: number;
  let tracker: ReportTracker;
  let toasts: ToastService;
  let changes: DataChanges;

  beforeEach(() => {
    vi.useFakeTimers();
    answers = [];
    calls = 0;
    TestBed.configureTestingModule({
      providers: [
        {
          provide: LedgerApi,
          useValue: {
            reportFile: () => {
              calls++;
              return answers.shift() ?? of(pending);
            },
          },
        },
      ],
    });
    tracker = TestBed.inject(ReportTracker);
    toasts = TestBed.inject(ToastService);
    changes = TestBed.inject(DataChanges);
  });

  afterEach(() => vi.useRealTimers());

  it('tells when the report is ready and stops asking', async () => {
    answers = [of(pending), throwError(() => new HttpErrorResponse({ status: 0 })), of({ ...pending, status: 'Completed' })];

    tracker.track(pending);
    tracker.track(pending); // the page tracks it again on every reload
    await vi.advanceTimersByTimeAsync(3_000);

    expect(toasts.toasts().map((t) => t.tone)).toEqual(['success']);
    expect(changes.version()).toBeGreaterThan(0);

    await vi.advanceTimersByTimeAsync(3_000);
    expect(calls).toBe(3);
  });

  it('explains why a report failed', async () => {
    answers = [of({ ...pending, status: 'Failed', failureReason: 'report.wallet_not_found' })];

    tracker.track(pending);
    await vi.advanceTimersByTimeAsync(1_000);

    expect(toasts.toasts()[0].tone).toBe('error');
    expect(toasts.toasts()[0].message).toContain('One of the wallets no longer exists');
  });

  it('says nothing about reports that were deleted', async () => {
    answers = [throwError(() => new HttpErrorResponse({ status: 404 }))];
    tracker.track(pending);
    await vi.advanceTimersByTimeAsync(5_000);
    expect(calls).toBe(1);

    tracker.track({ ...pending, id: 'r2' });
    tracker.forget('r2');
    await vi.advanceTimersByTimeAsync(5_000);

    expect(calls).toBe(1);
    expect(toasts.toasts()).toEqual([]);
  });

  it('ignores finished reports and asks less often after a minute', async () => {
    tracker.track({ ...pending, status: 'Expired' });
    await vi.advanceTimersByTimeAsync(5_000);
    expect(calls).toBe(0);

    tracker.track(pending);
    await vi.advanceTimersByTimeAsync(70_000);
    const first = calls;
    await vi.advanceTimersByTimeAsync(20_000);
    expect(calls - first).toBeLessThanOrEqual(4);

    await vi.advanceTimersByTimeAsync(15 * 60_000);
    const last = calls;
    await vi.advanceTimersByTimeAsync(60_000);
    expect(calls).toBe(last); // it gave up
  });
});
