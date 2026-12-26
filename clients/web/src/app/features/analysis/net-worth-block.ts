import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import { InvestmentsReport, Report } from '../../core/api/models';
import { Card, EmptyState, MoneyPipe, Stat } from '../../ui';
import { amountClass, amountTone } from '../shared/amount';
import { netWorthChange } from './net-worth-change';

/** Does it grow because I save or because of the market? */
@Component({
  selector: 'app-net-worth-block',
  imports: [Card, Stat, EmptyState, MoneyPipe],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @let data = change();
    @let currency = report().currency;
    <ui-card i18n-heading="@@analysis.netWorth" heading="Net worth">
      @if (isEmpty()) {
        <ui-empty-state i18n-message="@@analysis.noNetWorth" message="Nothing in this currency in this month." />
      } @else {
        <div class="grid grid-cols-2 gap-4 sm:grid-cols-3">
          <ui-stat i18n-label="@@analysis.monthStart" label="At the start" [value]="data.start | money: currency" />
          <ui-stat [label]="isRunning() ? nowLabel : endLabel" [value]="data.end | money: currency" />
          <ui-stat i18n-label="@@analysis.change" label="Change" [value]="data.total | money: currency: true" [tone]="amountTone(data.total)" [emphasis]="true" />
        </div>

        <h3 class="mt-6 mb-2 text-sm font-medium" i18n="@@analysis.whatChanged">What changed it</h3>
        <dl class="grid gap-2 text-sm">
          <div class="flex justify-between gap-4">
            <dt i18n="@@analysis.savings">Savings</dt>
            <dd class="tabular-nums" [class]="amountClass(data.savings)">{{ data.savings | money: currency: true }}</dd>
          </div>
          <div class="flex justify-between gap-4">
            <dt i18n="@@analysis.investments">Investments</dt>
            <dd class="tabular-nums" [class]="amountClass(data.investments)">{{ data.investments | money: currency: true }}</dd>
          </div>
          @if (data.other) {
            <div class="flex justify-between gap-4">
              <dt>
                <ng-container i18n="@@analysis.other">Other</ng-container>
                <span class="block text-xs text-muted" i18n="@@analysis.otherHint">Opening balances, debts from before, adjustments, currency exchange and assets you already had.</span>
              </dt>
              <dd class="tabular-nums" [class]="amountClass(data.other)">{{ data.other | money: currency: true }}</dd>
            </div>
          }
        </dl>
      }
    </ui-card>
  `,
})
export class NetWorthBlock {
  readonly report = input.required<Report>();
  readonly investments = input.required<InvestmentsReport>();
  /** The month is not over: its last figure is today's. */
  readonly isRunning = input.required<boolean>();

  protected readonly amountTone = amountTone;
  protected readonly amountClass = amountClass;
  protected readonly nowLabel = $localize`:@@analysis.now:Now`;
  protected readonly endLabel = $localize`:@@analysis.monthEnd:At the end`;

  protected readonly change = computed(() => netWorthChange(this.report(), this.investments()));
  protected readonly isEmpty = computed(() => Object.values(this.change()).every((amount) => amount === 0));
}
