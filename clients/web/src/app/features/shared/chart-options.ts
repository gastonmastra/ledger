import { ChartColors } from '../../ui';

/** Pieces shared by the charts of the dashboard and the analysis page. */

export type MoneyFormat = (value: number) => string;

export function moneyFormat(locale: string, currency: string): MoneyFormat {
  const format = new Intl.NumberFormat(locale, { style: 'currency', currency });
  return (value) => format.format(value);
}

// Functions, not constants: "hide amounts" changes the configuration it receives (see ui/chart.ts).
export function chartLegend() {
  return { position: 'bottom' as const, labels: { boxWidth: 12, usePointStyle: true } };
}

/** Axis with the labels (days, months, names): no grid. */
export function labelAxis() {
  return { grid: { display: false } };
}

/** Axis with the amounts. */
export function moneyAxis(colors: ChartColors, money: MoneyFormat) {
  return { grid: { color: colors.grid }, ticks: { callback: (value: string | number) => money(Number(value)) } };
}

/** Tooltip line "Series: amount" of the bar and line charts. */
export function moneyLabel(money: MoneyFormat) {
  return (ctx: { dataset: { label?: string }; parsed: { y: number | null } }) =>
    ` ${ctx.dataset.label}: ${money(ctx.parsed.y ?? 0)}`;
}
