import { fileSize, reportPeriod } from './report-format';

describe('report format', () => {
  it('shows the days of the report in its own time zone', () => {
    // September in Madrid (UTC+2).
    const madrid = { from: '2026-08-31T22:00:00Z', to: '2026-09-30T21:59:59.999Z', timeZone: 'Europe/Madrid' };

    expect(reportPeriod(madrid, 'en')).toBe('Sep 1, 2026 – Sep 30, 2026');
  });

  it('shows the size in kB or MB', () => {
    expect(fileSize(120, 'en')).toBe('1 kB');
    expect(fileSize(45_300, 'en')).toBe('45 kB');
    expect(fileSize(3_340_000, 'en')).toBe('3.3 MB');
  });
});
