import { readFile } from 'node:fs/promises';
import { expect, test } from '@playwright/test';
import { login, unique } from './helpers';

test.describe('Ledger web: reports', () => {
  test('requests the ledger audit of a wallet, downloads it and deletes it', async ({ page }) => {
    await login(page);
    const dialog = page.getByRole('dialog');
    const walletName = unique('E2E audit');

    await page.goto('wallets');
    await page.getByRole('button', { name: 'New wallet' }).click();
    await dialog.getByLabel('Name').fill(walletName);
    await dialog.getByLabel('Opening balance').fill('150');
    await dialog.getByRole('button', { name: 'Create' }).click();
    await expect(page.getByRole('row', { name: new RegExp(walletName) })).toContainText('Active');

    await page.getByRole('link', { name: 'Reports' }).first().click();
    await expect(page.getByRole('heading', { name: 'Ledger audit (Excel)' })).toBeVisible();

    // The period can't end before it starts.
    const from = await page.getByLabel('From').inputValue();
    await page.getByLabel('From').fill('2999-01-01');
    await expect(page.getByRole('button', { name: 'Request report' })).toBeDisabled();
    await page.getByLabel('From').fill(from);

    await page.getByRole('button', { name: 'This year' }).click();
    await page.getByLabel(walletName).check();
    await page.getByRole('button', { name: 'Request report' }).click();

    // It is prepared in the background: the list follows it without reloading the page.
    const report = page.getByRole('listitem').filter({ hasText: walletName });
    await expect(report).toContainText('Ready', { timeout: 30_000 });
    await expect(report).toContainText('Available until');
    await expect(page.getByText('Your report is ready to download.')).toBeVisible();

    const downloading = page.waitForEvent('download');
    await report.getByRole('button', { name: 'Download' }).click();
    const download = await downloading;
    expect(download.suggestedFilename()).toMatch(/^ledger-audit-\d{4}-01-01_\d{4}-\d{2}-\d{2}\.xlsx$/);
    const content = await readFile(await download.path());
    expect(content.subarray(0, 2).toString()).toBe('PK'); // an .xlsx is a zip

    await report.getByRole('button', { name: 'More actions' }).click();
    await page.getByRole('menuitem', { name: 'Delete', exact: true }).click();
    await dialog.getByRole('button', { name: 'Delete' }).click();
    await expect(report).toHaveCount(0);
  });
});
