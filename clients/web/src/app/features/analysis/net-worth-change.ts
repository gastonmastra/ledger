import { InvestmentsReport, Report } from '../../core/api/models';

/** Net worth (money + investments at market value) at both ends of a period, and what changed it. */
export interface NetWorthChange {
  start: number;
  end: number;
  total: number;
  /** Income − expenses. */
  savings: number;
  /** What the investments gained or lost, sold or not: Δ value − Δ cost + realized gains. */
  investments: number;
  /** The rest: opening balances, existing debts, adjustments, currency exchange, assets already owned. */
  other: number;
}

/** Both reports must be of the same period and currency. */
export function netWorthChange(report: Report, investments: InvestmentsReport): NetWorthChange {
  const money = report.buckets.at(-1)?.netWorth ?? report.openingNetWorth;
  const last = investments.buckets.at(-1);
  const value = last?.value ?? investments.openingValue;
  const cost = last?.cost ?? investments.openingCost;

  const start = round(report.openingNetWorth + investments.openingValue);
  const end = round(money + value);
  const total = round(end - start);
  const savings = round(report.totalIncome - report.totalExpenses);
  const gains = round(value - investments.openingValue - (cost - investments.openingCost) + investments.realizedGain);

  // From the rounded parts, so that the three always add up to the total.
  return { start, end, total, savings, investments: gains, other: round(total - savings - gains) };
}

function round(amount: number): number {
  const rounded = Math.round(amount * 100) / 100;
  return rounded === 0 ? 0 : rounded; // never −0
}
