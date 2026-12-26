import { formatDate } from '@angular/common';
import { ChangeDetectionStrategy, Component, LOCALE_ID, computed, inject, input } from '@angular/core';
import { Analysis } from '../../core/api/models';
import { Card, ChartConfigFactory, ChartView, EmptyState, MoneyPipe, Stat } from '../../ui';
import { amountTone } from '../shared/amount';
import { labelAxis, moneyAxis, moneyFormat, moneyLabel } from '../shared/chart-options';
import { monthStart, savingsRate } from './comparison';
import { GoalCalculator } from './goal-calculator';
import { RatioPipe } from './ratio.pipe';

/** How much do I really save, and when will I have the money for something? */
@Component({
  selector: 'app-savings-block',
  imports: [Card, Stat, ChartView, EmptyState, GoalCalculator, MoneyPipe, RatioPipe],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @let data = analysis();
    <ui-card i18n-heading="@@analysis.savings" heading="Savings">
      <div class="grid grid-cols-2 gap-4 sm:grid-cols-3">
        <ui-stat i18n-label="@@analysis.savedInMonth" label="Saved in the month" [value]="savings() | money: data.currency: true" [tone]="amountTone(savings())" [emphasis]="true" />
        <ui-stat i18n-label="@@analysis.savingsRate" label="Savings rate" [value]="rate() | ratio" />
        @if (data.averageMonthlySavings !== null) {
          <ui-stat i18n-label="@@analysis.averageSavings" label="Average per month" [value]="data.averageMonthlySavings | money: data.currency: true" />
        }
      </div>
      <p class="mt-3 text-sm text-muted" i18n="@@analysis.savingsHint">Income minus expenses. Buying investments counts as saving.</p>

      <h3 class="mt-6 mb-2 text-sm font-medium" i18n="@@analysis.savingsByMonth">Savings in the last 12 months</h3>
      @if (monthsChart(); as chart) {
        <ui-chart class="h-64" [config]="chart" i18n-label="@@analysis.savingsByMonth" label="Savings in the last 12 months" />
      } @else {
        <ui-empty-state i18n-message="@@analysis.noMovements" message="No income or expenses in these 12 months." />
      }

      <app-goal-calculator class="mt-6 block border-t border-border pt-4" [currency]="data.currency" [average]="data.averageMonthlySavings" />
    </ui-card>
  `,
})
export class SavingsBlock {
  private readonly locale = inject(LOCALE_ID);

  readonly analysis = input.required<Analysis>();

  protected readonly amountTone = amountTone;
  protected readonly savings = computed(() => this.analysis().current.income - this.analysis().current.expenses);
  protected readonly rate = computed(() => savingsRate(this.analysis().current.income, this.analysis().current.expenses));

  protected readonly monthsChart = computed<ChartConfigFactory | null>(() => {
    const { months, currency } = this.analysis();
    if (months.every((m) => !m.income && !m.expenses)) return null;
    const money = moneyFormat(this.locale, currency);
    const savings = months.map((m) => m.income - m.expenses);

    return (colors) => ({
      type: 'bar',
      data: {
        labels: months.map((m) => formatDate(monthStart(m.month), 'MMM yy', this.locale)),
        datasets: [
          {
            label: $localize`:@@analysis.savings:Savings`,
            data: savings,
            backgroundColor: savings.map((s) => (s < 0 ? colors.expenses : colors.income)),
            borderRadius: 4,
          },
        ],
      },
      options: {
        maintainAspectRatio: false,
        scales: { x: labelAxis(), y: moneyAxis(colors, money) },
        plugins: { legend: { display: false }, tooltip: { callbacks: { label: moneyLabel(money) } } },
      },
    });
  });
}
