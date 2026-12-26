import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { LedgerApi } from './ledger-api';

describe('LedgerApi', () => {
  let api: LedgerApi;
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    api = TestBed.inject(LedgerApi);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  it('sends only the filters that are set', () => {
    api.transactions({ page: 2, pageSize: 15, walletId: 'w1', categoryId: null, contactId: '' }).subscribe();

    const request = http.expectOne((r) => r.url === '/api/transactions');
    expect(request.request.params.keys().sort()).toEqual(['page', 'pageSize', 'walletId']);
    expect(request.request.params.get('page')).toBe('2');
    request.flush({ items: [], page: 2, pageSize: 15, totalCount: 0, totalPages: 0 });
  });

  it('posts payments, previews them and reads the payments of a debt', () => {
    const payment = {
      contactId: 'c1', currency: 'EUR' as const, direction: 'TheyPaidMe' as const, amount: 170, walletId: 'w1',
    };
    api.recordPayment(payment).subscribe();
    const post = http.expectOne('/api/debts/payments');
    expect(post.request.method).toBe('POST');
    expect(post.request.body).toEqual(payment);
    post.flush({ id: 'op', kind: 'Settlement', status: 'Pending' });

    api.previewPayment({ amount: 130, operationId: 'op' }).subscribe();
    const preview = http.expectOne('/api/debts/payments/preview');
    expect(preview.request.body).toEqual({ amount: 130, operationId: 'op' });
    preview.flush({ lines: [], extra: 0, extraDirection: null, balanceBefore: 0, balanceAfter: 0 });

    api.cancelDebt('d1', { categoryId: null, description: 'Never mind' }).subscribe();
    const cancel = http.expectOne('/api/debts/d1/cancel');
    expect(cancel.request.method).toBe('POST');
    expect(cancel.request.body).toEqual({ categoryId: null, description: 'Never mind' });
    cancel.flush({ id: 'op2', kind: 'DebtCancellation', status: 'Pending' });

    api.debtPayments('d1').subscribe();
    expect(http.expectOne('/api/debts/d1/payments').request.method).toBe('GET');
  });

  it('manages tags, tags a transaction and filters by tag', () => {
    api.createTag('Rome').subscribe();
    expect(http.expectOne('/api/tags').request.body).toEqual({ name: 'Rome' });

    api.renameTag('t1', 'Rome 2026').subscribe();
    expect(http.expectOne('/api/tags/t1').request.method).toBe('PUT');

    api.deleteTag('t1').subscribe();
    expect(http.expectOne('/api/tags/t1').request.method).toBe('DELETE');

    api.setTransactionTags('x1', ['t1', 't2']).subscribe();
    const put = http.expectOne('/api/transactions/x1/tags');
    expect(put.request.method).toBe('PUT');
    expect(put.request.body).toEqual({ tagIds: ['t1', 't2'] });

    api.transactions({ page: 1, pageSize: 10, tagId: 't1' }).subscribe();
    const list = http.expectOne((r) => r.url === '/api/transactions');
    expect(list.request.params.get('tagId')).toBe('t1');
  });

  it('answers and cancels link requests, and asks Debts for the preview', () => {
    api.linkRequests(true).subscribe();
    const list = http.expectOne((r) => r.url === '/api/contacts/link-requests');
    expect(list.request.params.get('includeClosed')).toBe('true');
    list.flush([]);

    api.acceptLinkRequest('r1').subscribe();
    expect(http.expectOne('/api/contacts/link-requests/r1/accept').request.method).toBe('POST');

    api.cancelLinkRequest('r1').subscribe();
    expect(http.expectOne('/api/contacts/link-requests/r1').request.method).toBe('DELETE');

    api.linkPreview('r1').subscribe();
    expect(http.expectOne('/api/debts/link-requests/r1/preview').request.method).toBe('GET');
  });

  it('requests, lists, downloads and deletes report files', () => {
    const request = {
      type: 'LedgerAudit' as const, from: '2026-09-01T00:00:00Z', to: '2026-09-30T23:59:59Z', timeZone: 'UTC', language: 'en',
      walletIds: ['w1'],
    };
    api.requestReportFile(request).subscribe();
    const post = http.expectOne('/api/report-files');
    expect(post.request.method).toBe('POST');
    expect(post.request.body).toEqual(request);

    api.reportFiles(2, 10).subscribe();
    const list = http.expectOne((r) => r.url === '/api/report-files' && r.method === 'GET');
    expect(list.request.params.get('page')).toBe('2');

    api.reportFileContent('r1').subscribe();
    expect(http.expectOne('/api/report-files/r1/content').request.responseType).toBe('blob');

    api.deleteReportFile('r1').subscribe();
    expect(http.expectOne('/api/report-files/r1').request.method).toBe('DELETE');
  });
});
