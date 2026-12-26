import { formatDate } from '@angular/common';
import { ChangeDetectionStrategy, Component, LOCALE_ID, computed, inject, linkedSignal, signal } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { forkJoin } from 'rxjs';
import { LedgerApi } from '../../core/api/ledger-api';
import { Analysis, Currency } from '../../core/api/models';
import { DataChanges } from '../../core/data-changes';
import { currentTimeZone } from '../../core/dates';
import { Button, Card, EmptyState, Input, PageHeader, Spinner } from '../../ui';
import { monthKey, monthStart, shiftMonth } from './comparison';
import { NetWorthBlock } from './net-worth-block';
import { SavingsBlock } from './savings-block';
import { SpendingBlock } from './spending-block';

/** One month in one currency: spending, savings and what changed the net worth. */
@Component({
  selector: 'app-analysis-page',
  imports: [FormsModule, PageHeader, Button, Card, Input, EmptyState, Spinner, SpendingBlock, SavingsBlock, NetWorthBlock],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <ui-page-header i18n-heading="@@analysis.title" heading="Analysis"
                    i18n-subtitle="@@analysis.subtitle" subtitle="How the month is going: what you spend, what you save and what changes your net worth." />

    <div class="mb-4 flex flex-wrap items-center justify-between gap-3">
      <div class="flex items-center gap-2">
        <button uiButton variant="ghost" size="sm" type="button" (click)="shift(-1)" i18n-aria-label="@@analysis.previousMonth" aria-label="Previous month">‹</button>
        <h2 class="text-lg font-semibold capitalize" aria-live="polite">{{ title() }}</h2>
        <button uiButton variant="ghost" size="sm" type="button" [disabled]="isCurrentMonth()" (click)="shift(1)" i18n-aria-label="@@analysis.nextMonth" aria-label="Next month">›</button>
      </div>
      @if (data()?.currencies?.length) {
        <label class="flex items-center gap-2 text-sm text-muted">
          <span i18n="@@report.currency">Currency</span>
          <select uiInput class="w-24 py-1" [ngModel]="data()!.currency" (ngModelChange)="currency.set($event)">
            @for (item of data()!.currencies; track item) {
              <option [value]="item">{{ item }}</option>
            }
          </select>
        </label>
      }
    </div>

    @if (analysis.error()) {
      <ui-card>
        <ui-empty-state i18n-message="@@analysis.loadError" message="The analysis could not be loaded.">
          <button uiButton variant="secondary" type="button" (click)="analysis.reload()" i18n="@@analysis.retry">Try again</button>
        </ui-empty-state>
      </ui-card>
    } @else if (data(); as month) {
      <div class="grid items-start gap-4 lg:grid-cols-2" [class.opacity-60]="analysis.isLoading()">
        <app-spending-block class="lg:row-span-2" [analysis]="month" />
        <app-savings-block [analysis]="month" />
        @if (netWorth(); as reports) {
          <app-net-worth-block [report]="reports.report" [investments]="reports.investments" [isRunning]="month.isPartial" />
        } @else if (reports.error()) {
          <ui-card i18n-heading="@@analysis.netWorth" heading="Net worth">
            <ui-empty-state i18n-message="@@analysis.loadError" message="The analysis could not be loaded." />
          </ui-card>
        }
      </div>
    } @else {
      <div class="flex justify-center py-16"><ui-spinner /></div>
    }
  `,
})
export class AnalysisPage {
  private readonly api = inject(LedgerApi);
  private readonly changes = inject(DataChanges);
  private readonly locale = inject(LOCALE_ID);

  protected readonly month = signal(monthKey(new Date()));
  protected readonly currency = signal<Currency | null>(null);

  protected readonly title = computed(() => formatDate(monthStart(this.month()), 'MMMM y', this.locale));
  protected readonly isCurrentMonth = computed(() => this.month() >= monthKey(new Date()));

  protected readonly analysis = rxResource({
    params: () => ({ month: this.month(), currency: this.currency(), version: this.changes.version() }),
    stream: ({ params }) => this.api.analysis(params.month, params.currency, currentTimeZone()),
  });

  /** Keeps the last month on screen while the next one loads (and what was typed in the calculator). */
  protected readonly data = linkedSignal<Analysis | undefined, Analysis | undefined>({
    source: () => this.loadedAnalysis(),
    computation: (loaded, last) => loaded ?? last?.value,
  });

  /** Money and investments of the same month and currency; together, so they never mix two months. */
  protected readonly reports = rxResource({
    params: () => {
      const loaded = this.loadedAnalysis();
      return loaded ? { month: loaded.month, currency: loaded.currency, version: this.changes.version() } : undefined;
    },
    stream: ({ params }) => {
      const from = monthStart(params.month).toISOString();
      const to = new Date(monthStart(shiftMonth(params.month, 1)).getTime() - 1).toISOString();
      const zone = currentTimeZone();

      return forkJoin({
        report: this.api.report(from, to, params.currency, zone),
        investments: this.api.investmentsReport(from, to, params.currency, zone),
      });
    },
  });

  protected readonly netWorth = computed(() => (this.reports.hasValue() ? this.reports.value() : undefined));

  protected shift(step: -1 | 1): void {
    this.month.update((month) => shiftMonth(month, step));
  }

  private loadedAnalysis(): Analysis | undefined {
    return this.analysis.hasValue() ? this.analysis.value() : undefined;
  }
}
