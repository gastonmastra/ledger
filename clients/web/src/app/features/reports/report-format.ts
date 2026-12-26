import { ReportFile } from '../../core/api/models';

/** Days of the report, in its own time zone (it can differ from the one of this device). */
export function reportPeriod(report: Pick<ReportFile, 'from' | 'to' | 'timeZone'>, locale: string): string {
  const format = new Intl.DateTimeFormat(locale, { dateStyle: 'medium', timeZone: report.timeZone });
  return `${format.format(new Date(report.from))} – ${format.format(new Date(report.to))}`;
}

export function fileSize(bytes: number, locale: string): string {
  const [value, unit] = bytes < 1_000_000 ? [Math.max(1, Math.round(bytes / 1000)), 'kilobyte'] : [bytes / 1_000_000, 'megabyte'];
  return new Intl.NumberFormat(locale, { style: 'unit', unit, maximumFractionDigits: 1 }).format(value);
}
