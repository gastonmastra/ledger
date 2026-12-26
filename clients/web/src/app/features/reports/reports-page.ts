import { DatePipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, LOCALE_ID, computed, effect, inject, linkedSignal, signal } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { firstValueFrom } from 'rxjs';
import { codeMessage } from '../../core/api/error-messages';
import { LedgerApi } from '../../core/api/ledger-api';
import { PagedResult, ReportFile, ReportFileStatus, Wallet } from '../../core/api/models';
import { DataChanges } from '../../core/data-changes';
import { currentTimeZone, toLocalInputValue } from '../../core/dates';
import { LocaleService } from '../../core/i18n/locale.service';
import { ToastService } from '../../core/notifications/toast.service';
import { saveFile } from '../../core/save-file';
import {
  ActionsMenu,
  Badge,
  BadgeTone,
  Button,
  Card,
  ConfirmService,
  EmptyState,
  FormField,
  Icon,
  Input,
  MenuAction,
  PageHeader,
  Pagination,
  Spinner,
} from '../../ui';
import { currentPeriod, periodRange, shiftPeriod } from '../dashboard/report-period';
import { fileSize, reportPeriod } from './report-format';
import { ReportTracker } from './report-tracker';

const PAGE_SIZE = 10;

/** Reports generated as files: request the ledger audit (Excel), follow it and download it. */
@Component({
  selector: 'app-reports-page',
  imports: [
    DatePipe, FormsModule, PageHeader, Card, FormField, Input, Button, Badge, Icon, EmptyState, Spinner, ActionsMenu,
    Pagination,
  ],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './reports-page.html',
})
export class ReportsPage {
  private readonly api = inject(LedgerApi);
  private readonly changes = inject(DataChanges);
  private readonly confirm = inject(ConfirmService);
  private readonly toasts = inject(ToastService);
  private readonly tracker = inject(ReportTracker);
  private readonly language = inject(LocaleService).current;
  private readonly locale = inject(LOCALE_ID);

  protected readonly from = signal(currentPeriod().customFrom);
  protected readonly to = signal(currentPeriod().customTo);
  /** None: everything. */
  protected readonly selectedWallets = signal<ReadonlySet<string>>(new Set());
  protected readonly requesting = signal(false);
  protected readonly downloading = signal<string | null>(null);
  protected readonly page = signal(1);

  protected readonly presets = [
    { label: $localize`:@@reportFiles.thisMonth:This month`, apply: () => this.setPeriod('month', 0) },
    { label: $localize`:@@reportFiles.lastMonth:Last month`, apply: () => this.setPeriod('month', -1) },
    { label: $localize`:@@reportFiles.thisYear:This year`, apply: () => this.setPeriod('year', 0) },
    { label: $localize`:@@reportFiles.lastYear:Last year`, apply: () => this.setPeriod('year', -1) },
  ];

  /** Archived wallets too: their movements are part of the books. */
  protected readonly wallets = rxResource({
    params: () => this.changes.version(),
    stream: () => this.api.wallets(true),
  });

  protected readonly reports = rxResource({
    params: () => ({ page: this.page(), version: this.changes.version() }),
    stream: ({ params }) => this.api.reportFiles(params.page, PAGE_SIZE),
  });

  // What is shown stays while it reloads: a report that finishes must not make the page jump.
  protected readonly walletList = linkedSignal<Wallet[] | undefined, Wallet[]>({
    source: () => (this.wallets.hasValue() ? this.wallets.value() : undefined),
    computation: (loaded, previous) => loaded ?? previous?.value ?? [],
  });
  protected readonly reportList = linkedSignal<PagedResult<ReportFile> | undefined, PagedResult<ReportFile> | undefined>({
    source: () => (this.reports.hasValue() ? this.reports.value() : undefined),
    computation: (loaded, previous) => loaded ?? previous?.value,
  });

  protected readonly periodError = computed(() =>
    this.from() && this.to() && this.from() > this.to()
      ? $localize`:@@error.reportInvalidPeriod:The end of the period must be after its start.`
      : null,
  );
  protected readonly canRequest = computed(() => !!this.from() && !!this.to() && !this.periodError());

  constructor() {
    // Also the ones requested earlier or from another device.
    effect(() => {
      for (const report of this.reportList()?.items ?? []) this.tracker.track(report);
    });
  }

  protected toggleWallet(id: string): void {
    this.selectedWallets.update((current) => {
      const next = new Set(current);
      if (!next.delete(id)) next.add(id);
      return next;
    });
  }

  protected async request(): Promise<void> {
    if (!this.canRequest() || this.requesting()) return;

    const range = periodRange({ mode: 'custom', anchor: new Date(), customFrom: this.from(), customTo: this.to() });
    this.requesting.set(true);

    try {
      const report = await firstValueFrom(
        this.api.requestReportFile({
          type: 'LedgerAudit',
          from: range.from.toISOString(),
          to: range.to.toISOString(),
          timeZone: currentTimeZone(),
          language: this.language,
          walletIds: [...this.selectedWallets()],
        }),
      );

      this.toasts.info($localize`:@@reportFiles.requested:Preparing your report… we'll let you know when it's ready.`);
      this.tracker.track(report);
      this.page.set(1);
      this.changes.notify();
    } catch {
      // The interceptor already showed why.
    } finally {
      this.requesting.set(false);
    }
  }

  protected async download(report: ReportFile): Promise<void> {
    if (this.downloading()) return;
    this.downloading.set(report.id);

    try {
      saveFile(await firstValueFrom(this.api.reportFileContent(report.id)), report.fileName);
    } catch {
      this.changes.notify(); // the interceptor showed why; it may have just expired
    } finally {
      this.downloading.set(null);
    }
  }

  protected menu(report: ReportFile): MenuAction[] {
    return [{ label: $localize`:@@ui.delete:Delete`, icon: 'trash', run: () => this.remove(report), danger: true }];
  }

  protected async remove(report: ReportFile): Promise<void> {
    const confirmed = await this.confirm.confirm({
      title: $localize`:@@reportFiles.deleteTitle:Delete report`,
      message: $localize`:@@reportFiles.deleteMessage:The report and its file are deleted. Your transactions stay as they are.`,
      confirmLabel: $localize`:@@ui.delete:Delete`,
      danger: true,
    });
    if (!confirmed) return;

    try {
      await firstValueFrom(this.api.deleteReportFile(report.id));
    } catch {
      return; // shown by the interceptor
    }

    this.tracker.forget(report.id);
    this.toasts.success($localize`:@@reportFiles.deleted:Report deleted.`);
    if (this.page() > 1 && this.reportList()?.items.length === 1) this.page.update((p) => p - 1);
    this.changes.notify();
  }

  protected period(report: ReportFile): string {
    return reportPeriod(report, this.locale);
  }

  protected size(bytes: number): string {
    return fileSize(bytes, this.locale);
  }

  protected walletNames(report: ReportFile): string {
    if (!report.walletIds.length) return $localize`:@@reportFiles.allWallets:All wallets`;

    const wallets = this.walletList();
    return report.walletIds
      .map((id) => wallets.find((w) => w.id === id)?.name ?? $localize`:@@reportFiles.deletedWallet:Deleted wallet`)
      .join(', ');
  }

  protected failure(report: ReportFile): string {
    return codeMessage(report.failureReason);
  }

  protected statusLabel(status: ReportFileStatus): string {
    switch (status) {
      case 'Pending':
        return $localize`:@@reportFiles.statusPending:Preparing`;
      case 'Completed':
        return $localize`:@@reportFiles.statusCompleted:Ready`;
      case 'Failed':
        return $localize`:@@reportFiles.statusFailed:Failed`;
      case 'Expired':
        return $localize`:@@reportFiles.statusExpired:Expired`;
    }
  }

  protected statusTone(status: ReportFileStatus): BadgeTone {
    return ({ Pending: 'warning', Completed: 'success', Failed: 'danger', Expired: 'neutral' } as const)[status];
  }

  /** The period up to today: a report can't show what has not happened yet. */
  private setPeriod(mode: 'month' | 'year', step: 0 | -1): void {
    const today = new Date();
    const period = currentPeriod(mode, today);
    const range = periodRange(step ? shiftPeriod(period, step) : period);

    this.from.set(toDay(range.from));
    this.to.set(toDay(range.to < today ? range.to : today));
  }
}

/** yyyy-MM-dd in local time, as an <input type="date"> uses it. */
function toDay(date: Date): string {
  return toLocalInputValue(date).slice(0, 10);
}
