import { HttpErrorResponse } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { appSettings } from '../../app.settings';
import { codeMessage } from '../../core/api/error-messages';
import { LedgerApi } from '../../core/api/ledger-api';
import { ReportFile } from '../../core/api/models';
import { DataChanges } from '../../core/data-changes';
import { ToastService } from '../../core/notifications/toast.service';

/** After the usual time, ask less often. */
const SLOW_POLL_MS = 5_000;
/** The API gives up on a report after 10 minutes and marks it as failed: wait a bit longer than that. */
const GIVE_UP_MS = 12 * 60_000;

/**
 * Asks for the pending reports until they finish and tells the result with a toast, even if the user
 * went to another page meanwhile (like OperationTracker, but a report ends as `Failed`, not `Rejected`).
 */
@Injectable({ providedIn: 'root' })
export class ReportTracker {
  private readonly api = inject(LedgerApi);
  private readonly toasts = inject(ToastService);
  private readonly changes = inject(DataChanges);
  private readonly tracked = new Set<string>();

  /** Tracks a pending report. Calling it again for the same report does nothing. */
  track(report: ReportFile): void {
    if (report.status !== 'Pending' || this.tracked.has(report.id)) return;

    this.tracked.add(report.id);
    void this.poll(report.id).finally(() => this.tracked.delete(report.id));
  }

  /** The user deleted it: nothing to tell any more. */
  forget(id: string): void {
    this.tracked.delete(id);
  }

  private async poll(id: string): Promise<void> {
    const start = Date.now();

    while (Date.now() - start < GIVE_UP_MS) {
      const slow = Date.now() - start > appSettings.operationTimeoutMs;
      await delay(slow ? SLOW_POLL_MS : appSettings.operationPollMs);

      if (!this.tracked.has(id)) return;

      let report: ReportFile;

      try {
        report = await firstValueFrom(this.api.reportFile(id));
      } catch (error) {
        // Deleted (maybe from another device). Anything else is transient: keep trying.
        if (error instanceof HttpErrorResponse && error.status === 404) return;
        continue;
      }

      if (report.status === 'Pending') continue;
      if (!this.tracked.has(id)) return;

      if (report.status === 'Failed') {
        const reason = codeMessage(report.failureReason);
        this.toasts.error($localize`:@@reportFiles.failedToast:The report could not be generated. ${reason}:reason:`);
      } else {
        this.toasts.success($localize`:@@reportFiles.ready:Your report is ready to download.`);
      }

      this.changes.notify();
      return;
    }
  }
}

function delay(ms: number): Promise<void> {
  return new Promise((resolve) => setTimeout(resolve, ms));
}
