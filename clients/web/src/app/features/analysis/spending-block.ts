import { ChangeDetectionStrategy, Component, LOCALE_ID, computed, inject, input } from '@angular/core';
import { RouterLink } from '@angular/router';
import { Analysis } from '../../core/api/models';
import { accountLabel } from '../../core/i18n/labels';
import { Card, ChartConfigFactory, ChartView, EmptyState, MoneyPipe, Stat, Table } from '../../ui';
import { amountClass } from '../shared/amount';
import { chartLegend, labelAxis, moneyAxis, moneyFormat, moneyLabel } from '../shared/chart-options';
import { difference, monthDays } from './comparison';
import { RatioPipe } from './ratio.pipe';

/** Am I doing well this month, and where am I overspending? */
@Component({
  selector: 'app-spending-block',
  imports: [RouterLink, Card, Stat, Table, ChartView, EmptyState, MoneyPipe, RatioPipe],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @let data = analysis();
    <ui-card i18n-heading="@@analysis.spending" heading="Spending">
      <div class="grid gap-4 sm:grid-cols-3">
        <ui-stat i18n-label="@@analysis.spentInMonth" label="Spent in the month" [value]="data.current.expenses | money: data.currency" [emphasis]="true" />
        @if (data.averageMonths) {
          @let previous = vsPrevious();
          <div class="flex flex-col gap-1">
            <span class="text-xs font-medium uppercase tracking-wide text-muted" i18n="@@analysis.vsPrevious">Against the previous month</span>
            <span class="text-lg font-medium tabular-nums" [class]="amountClass(-previous.amount)">
              {{ previous.amount | money: data.currency: true }}
              @if (previous.ratio !== null) { <span class="text-sm">({{ previous.ratio | ratio: true }})</span> }
            </span>
            <span class="text-xs tabular-nums text-muted">{{ data.previous.expenses | money: data.currency }}</span>
          </div>
        }
        @if (vsAverage(); as average) {
          <div class="flex flex-col gap-1">
            <span class="text-xs font-medium uppercase tracking-wide text-muted" i18n="@@analysis.vsAverage">Against the average</span>
            <span class="text-lg font-medium tabular-nums" [class]="amountClass(-average.amount)">
              {{ average.amount | money: data.currency: true }}
              @if (average.ratio !== null) { <span class="text-sm">({{ average.ratio | ratio: true }})</span> }
            </span>
            <span class="text-xs tabular-nums text-muted">
              {{ data.average!.expenses | money: data.currency }} ·
              <ng-container i18n="@@analysis.averageOf">{data.averageMonths, plural, =1 {average of 1 month} other {average of {{ data.averageMonths }} months}}</ng-container>
            </span>
          </div>
        }
      </div>

      @if (!data.averageMonths) {
        <p class="mt-3 text-sm text-muted" i18n="@@analysis.noHistory">There is no history to compare with yet.</p>
      } @else if (data.isPartial) {
        <p class="mt-3 text-sm text-muted" i18n="@@analysis.partial">The month is not over: the others count only up to day {{ data.comparedDays }}.</p>
      }

      @if (paceChart(); as chart) {
        <h3 class="mt-6 mb-2 text-sm font-medium" i18n="@@analysis.pace">Accumulated spending, day by day</h3>
        <ui-chart class="h-64" [config]="chart" i18n-label="@@analysis.pace" label="Accumulated spending, day by day" />
      } @else {
        <ui-empty-state i18n-message="@@analysis.noSpending" message="No spending in this month." />
      }

      @if (categories().length) {
        <h3 class="mt-6 mb-2 text-sm font-medium" i18n="@@analysis.byCategory">By category</h3>
        <ui-table class="-mx-4">
          <thead>
            <tr>
              <th i18n="@@analysis.category">Category</th>
              <th class="text-right" i18n="@@analysis.thisMonth">Month</th>
              @if (data.averageMonths) {
                <th class="hidden text-right sm:table-cell" i18n="@@analysis.average">Average</th>
                <th class="text-right" i18n="@@analysis.difference">Difference</th>
              }
            </tr>
          </thead>
          <tbody>
            @for (category of categories(); track category.accountId) {
              <tr>
                <td>
                  @if (category.current) {
                    <a class="font-medium text-primary hover:underline" routerLink="/transactions"
                       [queryParams]="{ category: category.accountId, from: days().from, to: days().to }">{{ category.label }}</a>
                  } @else {
                    {{ category.label }}
                  }
                </td>
                <td class="text-right tabular-nums">{{ category.current | money: data.currency }}</td>
                @if (category.difference; as diff) {
                  <td class="hidden text-right tabular-nums text-muted sm:table-cell">{{ category.average | money: data.currency }}</td>
                  <td class="text-right tabular-nums" [class]="amountClass(-diff.amount)">
                    {{ diff.amount | money: data.currency: true }}
                    @if (diff.ratio !== null) { <span class="block text-xs">{{ diff.ratio | ratio: true }}</span> }
                  </td>
                }
              </tr>
            }
          </tbody>
        </ui-table>
      }
    </ui-card>
  `,
})
export class SpendingBlock {
  private readonly locale = inject(LOCALE_ID);

  readonly analysis = input.required<Analysis>();

  protected readonly amountClass = amountClass;
  protected readonly days = computed(() => monthDays(this.analysis().month));
  protected readonly vsPrevious = computed(() => difference(this.analysis().current.expenses, this.analysis().previous.expenses));
  protected readonly vsAverage = computed(() => {
    const { current, average } = this.analysis();
    return average && difference(current.expenses, average.expenses);
  });

  protected readonly categories = computed(() =>
    this.analysis()
      .categories // Without complete months there is nothing to compare: only what was spent.
      .filter((c) => c.average !== null || c.current !== 0)
      .map((c) => ({
        ...c,
        label: accountLabel({ accountName: c.name, accountPurpose: c.purpose }),
        difference: c.average === null ? null : difference(c.current, c.average),
      })),
  );

  protected readonly paceChart = computed<ChartConfigFactory | null>(() => {
    const { pace, currency, averageMonths, current, average } = this.analysis();
    if (!current.expenses && !average?.expenses && !pace.some((p) => p.average)) return null;
    const money = moneyFormat(this.locale, currency);

    return (colors) => ({
      type: 'line',
      data: {
        labels: pace.map((p) => String(p.day)),
        datasets: [
          {
            label: $localize`:@@analysis.thisMonth:Month`,
            data: pace.map((p) => p.current),
            borderColor: colors.line,
            backgroundColor: colors.line,
            borderWidth: 3,
            pointRadius: 0,
          },
          // Dashed: the lines are not told apart by color alone.
          ...(averageMonths
            ? [
                {
                  label: $localize`:@@analysis.average:Average`,
                  data: pace.map((p) => p.average),
                  borderColor: colors.text,
                  backgroundColor: colors.text,
                  borderDash: [6, 4],
                  borderWidth: 2,
                  pointRadius: 0,
                },
              ]
            : []),
        ],
      },
      options: {
        maintainAspectRatio: false,
        interaction: { mode: 'index', intersect: false },
        scales: { x: labelAxis(), y: { ...moneyAxis(colors, money), beginAtZero: true } },
        plugins: { legend: chartLegend(), tooltip: { callbacks: { label: moneyLabel(money) } } },
      },
    });
  });
}
