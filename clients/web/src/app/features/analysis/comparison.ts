/** Difference against a reference. The ratio is null when the reference is zero or negative: it would mean nothing. */
export interface Difference {
  amount: number;
  ratio: number | null;
}

export function difference(current: number, reference: number): Difference {
  const amount = Math.round((current - reference) * 100) / 100;
  return { amount: amount === 0 ? 0 : amount, ratio: reference > 0 ? amount / reference : null };
}

/** (income − expenses) / income. Buying investments counts as saving. Null without income. */
export function savingsRate(income: number, expenses: number): number | null {
  return income > 0 ? (income - expenses) / income : null;
}

/** yyyy-MM of a local date. */
export function monthKey(date: Date): string {
  return `${date.getFullYear()}-${String(date.getMonth() + 1).padStart(2, '0')}`;
}

/** First day of a yyyy-MM month, in local time. */
export function monthStart(month: string): Date {
  const [year, number] = month.split('-').map(Number);
  return new Date(year, number - 1, 1);
}

export function shiftMonth(month: string, step: number): string {
  const start = monthStart(month);
  return monthKey(new Date(start.getFullYear(), start.getMonth() + step, 1));
}

/** First and last day of the month, as yyyy-MM-dd. */
export function monthDays(month: string): { from: string; to: string } {
  const start = monthStart(month);
  const last = new Date(start.getFullYear(), start.getMonth() + 1, 0).getDate();
  return { from: `${month}-01`, to: `${month}-${String(last).padStart(2, '0')}` };
}
